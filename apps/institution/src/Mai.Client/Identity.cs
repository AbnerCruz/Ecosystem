using System.Buffers.Text;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Ecosystem.Identity.Client;

namespace Mai.Client;

// Only the reviewed app host provides the instance, secure store and system browser.
// The issuer cookie can provide SSO. No token or participant comes from another app.
internal sealed class Identity : IDisposable
{
    private static readonly Uri Origin = new("https://" + MaiProfile.Host + "/");
    private static readonly Uri Who = new(Origin, "api/v1/whoami");
    private const string Oidc = MaiProfile.Issuer + "/protocol/openid-connect/";
    private static readonly IssuerEndpoints Endpoints = new(new(Oidc + "auth"), new(Oidc + "token"),
        new(Oidc + "revoke"), MaiProfile.Client, new(MaiProfile.Callback), "openid");
    private static readonly JsonDocumentOptions Strict = new() { AllowDuplicateProperties = false };
    private readonly Func<Uri, CancellationToken, Task<Uri>> _browser;
    private readonly HttpMessageHandler _transport;
    private readonly HttpClient _http;
    private readonly Refresh _refresh;
    private readonly AccountSession _session;
    private readonly string _instance;
    private readonly SemaphoreSlim _gate = new(1, 1);
    // Two views of this process can restore the same Android record. Keep
    // single-use rotation and logout serialized even across Identity objects.
    private static readonly SemaphoreSlim Rotation = new(1, 1);
    private CancellationTokenSource _lifetime = new();
    private MessagesInbox? _inbox;
    internal bool CurrentSession => !_disposed && _refresh.Current;
    internal bool BoundSession => _refresh.Binding!=null;
    internal bool HasLocalWork()
    {
        if (_refresh.Binding is not {} binding) return false;
        return new DraftBook(_refresh,binding,_refresh.Session).ExitWarning(false)!=null;
    }
    internal bool HasSession => !_disposed && _session.State==SessionState.SignedIn;
    private bool _disposed;
    internal string? Participant { get; private set; }

    internal Identity(string instance, IRefreshTokenStore store, Func<Uri, CancellationToken, Task<Uri>> browser,
        HttpMessageHandler? transport = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(instance);
        _instance = instance;
        _browser = browser;
        _transport = transport ?? new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, UseProxy = false };
        _http = new HttpClient(_transport, disposeHandler: transport == null)
            { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 16384 };
        if(store is not IPrivateDraftStore) throw new InvalidOperationException();
        _refresh = new Refresh(store, instance);
        _session = new AccountSession(_http, Endpoints, _refresh);
    }

    internal async Task<MessagesInbox> ConnectAsync(bool interactive, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _lifetime.Token);
        ct = linked.Token;
        await _gate.WaitAsync(ct);
        try
        {
            if (_session.State != SessionState.SignedIn)
            {
                if (!interactive) throw new UnauthorizedAccessException();
                var request = _session.BeginLogin();
                var callback = await _browser(request.Url, ct).WaitAsync(ct);
                if (!ValidCallback(callback, request.State)) throw new UnauthorizedAccessException();
                await _session.CompleteLoginAsync(request, callback, ct);
            }
            var (binding, _) = await ConfirmAsync(_refresh.Binding, ct);
            ct.ThrowIfCancellationRequested();
            if(!_refresh.Current) throw new UnauthorizedAccessException();
            _refresh.Bind(binding);
            _inbox?.Dispose();
            var life = _lifetime.Token;
            _inbox = new MessagesInbox(binding, Acquire, _transport) { Drafts = new DraftBook(_refresh, binding, _refresh.Session) };
            Participant = binding.PrincipalId;
            return _inbox;

            async Task<AuthenticationHeaderValue?> Acquire(CancellationToken token)
            {
                if (life.IsCancellationRequested) return null;
                await _gate.WaitAsync(token);
                try
                {
                    if (life.IsCancellationRequested || _refresh.Binding != binding || !_refresh.Current) return null;
                    var (_, access) = await ConfirmAsync(binding, token);
                    life.ThrowIfCancellationRequested();
                    return _refresh.Current ? access : null;
                }
                catch (UnauthorizedAccessException)
                {
                    Participant = null;
                    if (_session.State == SessionState.SignedIn && _refresh.Current)
                    {
                        try { await RevokeAsync(); }
                        catch (SessionException ex) when (ex.Code == "remote_revocation_unconfirmed") { }
                    }
                    return null;
                }
                finally { _gate.Release(); }
            }
        }
        catch (UnauthorizedAccessException)
        {
            Participant = null;
            _inbox?.Dispose();
            if (_session.State == SessionState.SignedIn && _refresh.Current) await RevokeAsync();
            throw;
        }
        finally { _gate.Release(); }
    }

    // Only the read-only proof can be retried. Never replay a message or a
    // command, and never release a credential until the full binding matches.
    private async Task<(MessagesBinding, AuthenticationHeaderValue)> ConfirmAsync(
        MessagesBinding? expected, CancellationToken ct)
    {
        string? subject = expected?.Subject, rejected = null;
        while (true)
        {
            string? bearer;
            await Rotation.WaitAsync(ct);
            try
            {
                if (!_refresh.Current) throw new UnauthorizedAccessException();
                bearer = rejected == null
                    ? await _session.GetAccessTokenAsync(ct)
                    : await _session.RenewAfterUnauthorizedAsync(rejected, ct);
            }
            finally { Rotation.Release(); }
            ct.ThrowIfCancellationRequested();
            if (bearer == null) throw new UnauthorizedAccessException();
            var (current, issuedAt) = Inspect(bearer);
            subject ??= current;
            if (current != subject) throw new UnauthorizedAccessException();
            var access = new AuthenticationHeaderValue("Bearer", bearer);
            using var query = new HttpRequestMessage(HttpMethod.Get, Who);
            query.Headers.Authorization = access;
            using var result = await _http.SendAsync(query, ct);
            ct.ThrowIfCancellationRequested();
            if (result.StatusCode == HttpStatusCode.Unauthorized && rejected == null)
            {
                rejected = bearer;
                // MessagesSessions only admits a replacement with a strictly
                // newer iat (whole seconds). An immediate retry can tie it.
                if (issuedAt >= DateTimeOffset.UtcNow.ToUnixTimeSeconds())
                    await Task.Delay(TimeSpan.FromSeconds(1), ct);
                continue;
            }
            var binding = await Identify(result, subject, _instance, ct);
            ct.ThrowIfCancellationRequested();
            if (expected != null && binding != expected) throw new UnauthorizedAccessException();
            return (binding, access);
        }
    }

    private async Task RevokeAsync()
    {
        await Rotation.WaitAsync();
        try
        {
            if (!_refresh.Current) throw new UnauthorizedAccessException();
            await _session.SignOutAsync(CancellationToken.None);
        }
        finally { Rotation.Release(); }
    }

    private static bool ValidCallback(Uri uri, string state)
    {
        if (!uri.IsAbsoluteUri || uri.Fragment.Length != 0 ||
            !uri.OriginalString.StartsWith(MaiProfile.Callback + "?", StringComparison.Ordinal)) return false;
        var args = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in uri.Query[1..].Split('&'))
        {
            var parts = pair.Split('=', 2);
            if (parts.Length != 2 || !args.TryAdd(Uri.UnescapeDataString(parts[0]), Uri.UnescapeDataString(parts[1])))
                return false;
        }
        return args.GetValueOrDefault("state") == state && args.GetValueOrDefault("iss") == MaiProfile.Issuer &&
            !string.IsNullOrWhiteSpace(args.GetValueOrDefault("code")) && !args.ContainsKey("error");
    }

    private static string? Text(JsonElement value, string field) => value.ValueKind == JsonValueKind.Object &&
        value.TryGetProperty(field, out var item) && item.ValueKind == JsonValueKind.String ? item.GetString() : null;

    // Filter a wrong resource before transmission. Only the TLS service validates
    // the JWT signature, live IdP session and current participant authorization.
    private static (string Subject, long? IssuedAt) Inspect(string bearer)
    {
        if (bearer.Length > 16384 || bearer.StartsWith("inst_", StringComparison.Ordinal) ||
            bearer.Split('.') is not [{ Length: > 0 }, var payload, { Length: > 0 }]) throw new UnauthorizedAccessException();
        try
        {
            var jwt = JsonElement.Parse(Base64Url.DecodeFromChars(payload), Strict);
            var subject = Text(jwt, "sub");
            if (Text(jwt, "iss") == MaiProfile.Issuer && Text(jwt, "client_id") == MaiProfile.Client &&
                Text(jwt, "azp") == MaiProfile.Client && !string.IsNullOrWhiteSpace(subject) &&
                jwt.TryGetProperty("aud", out var aud) && (Text(jwt, "aud") == MaiProfile.Audience ||
                    aud.ValueKind == JsonValueKind.Array && aud.GetArrayLength() == 1 &&
                    aud[0].ValueKind == JsonValueKind.String && aud[0].GetString() == MaiProfile.Audience))
                return (subject, jwt.TryGetProperty("iat", out var issued) && issued.ValueKind == JsonValueKind.Number &&
                    issued.TryGetInt64(out var seconds) ? seconds : null);
        }
        catch (Exception ex) when (ex is FormatException or JsonException) { }
        throw new UnauthorizedAccessException();
    }

    private static async Task<MessagesBinding> Identify(HttpResponseMessage response, string subject, string instance, CancellationToken ct)
    {
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) throw new UnauthorizedAccessException();
        response.EnsureSuccessStatusCode();
        try
        {
            await response.Content.LoadIntoBufferAsync(16384, ct);
            var root = JsonElement.Parse(await response.Content.ReadAsByteArrayAsync(ct), Strict);
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("data", out var data) &&
                Text(data, "origin") == Origin.AbsoluteUri && Text(data, "iss") == MaiProfile.Issuer &&
                Text(data, "client_id") == MaiProfile.Client && Text(data, "aud") == MaiProfile.Audience &&
                Text(data, "instance_id") == instance && Text(data, "sub") == subject &&
                data.TryGetProperty("is_owner", out var role) && role.ValueKind == JsonValueKind.False &&
                Text(data, "you") is { } participant && !string.IsNullOrWhiteSpace(participant))
                return new(Origin, MaiProfile.Issuer, MaiProfile.Client, MaiProfile.Audience, subject, instance, participant);
        }
        catch (JsonException) { }
        throw new UnauthorizedAccessException();
    }

    // The secure host store contains one atomic, account-bound refresh record.
    // Never persist an unverified first login or an access token.
    private sealed class Refresh : IRefreshTokenStore, IPrivateDraftStore
    {
        private readonly IRefreshTokenStore _store;
        private string? _token;
        internal MessagesBinding? Binding { get; private set; }
        internal Guid Session { get; private set; }
        private sealed record Saved(MessagesBinding Binding, string RefreshToken, Guid Session);

        internal Refresh(IRefreshTokenStore store, string instance)
        {
            _store = store;
            if (store.Load() is not { } raw) return;
            Saved? saved;
            try { saved = JsonSerializer.Deserialize<Saved>(raw, new JsonSerializerOptions { AllowDuplicateProperties = false }); }
            catch (JsonException) { throw new SessionException("mai_store_invalid"); }
            if (saved?.Binding is not { } b || b.Origin != Origin || b.Issuer != MaiProfile.Issuer ||
                b.ClientId != MaiProfile.Client || b.Audience != MaiProfile.Audience || b.InstanceId != instance ||
                string.IsNullOrWhiteSpace(b.Subject) || string.IsNullOrWhiteSpace(b.PrincipalId) ||
                string.IsNullOrWhiteSpace(saved.RefreshToken)) throw new UnauthorizedAccessException();
            if (saved.Session == Guid.Empty) throw new UnauthorizedAccessException();
            Session = saved.Session;
            Binding = b;
            _token = saved.RefreshToken;
        }

        // Another activity can install a different account while a confirmation is open.
        // Serialize comparison and storage changes across views in this process.
        private static readonly object Gate=new();
        private bool ReadCurrent(out string? token)
        {
            token = _token;
            if (_store.Load() is not { } raw) return Binding == null;
            var saved = JsonSerializer.Deserialize<Saved>(raw, new JsonSerializerOptions { AllowDuplicateProperties=false });
            if (Binding == null || saved?.Binding != Binding || saved.Session != Session ||
                string.IsNullOrWhiteSpace(saved.RefreshToken)) return false;
            token = saved.RefreshToken;
            return true;
        }
        internal bool Current { get { lock (Gate) return ReadCurrent(out _); } }

        public string? ReadDrafts()
        {
            lock(Gate)
            {
                if(Binding==null || !Current) throw new UnauthorizedAccessException();
                return ((IPrivateDraftStore)_store).ReadDrafts();
            }
        }

        public void WriteDrafts(string? json)
        {
            lock(Gate)
            {
                if(Binding==null || !Current) throw new UnauthorizedAccessException();
                ((IPrivateDraftStore)_store).WriteDrafts(json);
            }
        }

        public string? Load()
        {
            // A sibling view may already have exchanged the original token.
            lock (Gate) return ReadCurrent(out var token) ? token : throw new UnauthorizedAccessException();
        }
        public void Save(string? value)
        {
            lock(Gate)
            {
                if(!Current) throw new UnauthorizedAccessException();
                _token = value;
                if (value == null) { _store.Save(null); Binding = null; }
                else if (Binding != null) _store.Save(JsonSerializer.Serialize(new Saved(Binding, value, Session)));
            }
        }

        internal void Bind(MessagesBinding binding)
        {
            if (Binding != null && Binding != binding) throw new UnauthorizedAccessException();
            if (Binding != null) return;
            if (_token == null) throw new UnauthorizedAccessException();
            lock(Gate)
            {
                if(!Current) throw new UnauthorizedAccessException();
                Session = Guid.NewGuid();
                _store.Save(JsonSerializer.Serialize(new Saved(binding, _token, Session)));
                Binding = binding;
            }
        }
    }

    internal async Task SignOutAsync()
    {
        _lifetime.Cancel();
        _inbox?.Dispose();
        await _gate.WaitAsync();
        try
        {
            Participant = null;
            _inbox = null;
            await RevokeAsync();
        }
        finally { _lifetime = new(); _gate.Release(); }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _lifetime.Cancel();
        Participant = null;
        _inbox?.Dispose();
        _ = CloseTransportAsync();
    }

    private async Task CloseTransportAsync()
    {
        // HttpClient.Dispose would cancel a rotation after the issuer had
        // consumed the old token. Let the SDK finish saving its successor.
        await _gate.WaitAsync();
        try { _http.Dispose(); }
        finally { _gate.Release(); }
    }
}
