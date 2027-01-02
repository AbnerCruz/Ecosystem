using System.Text.Json;
using Ecosystem.Identity.Client;

namespace Urbe.Client;

// Compiled by the private composition host. No dependency on another product or its keystore.
public sealed class NumaAccount(AccountSession account) : IDisposable
{
    private readonly CancellationTokenSource _logout = new();

    private readonly SemaphoreSlim _exchange = new(1, 1);
    private Func<Uri, CancellationToken, Task<Uri>>? _verifiedBrowser;
    private Uri? _redirect;
    private string? _clientId;
    private Func<string, string, CancellationToken, ValueTask<NumaTableBinding?>>? _confirm;
    private Func<string, CancellationToken, ValueTask<NumaTableBinding?>>? _activate;
    internal CancellationToken SignedOut => _logout.Token;
    internal bool SignedIn => !_logout.IsCancellationRequested && account.State == SessionState.SignedIn;
    private int _opening;

    // Only the trusted native host supplies the Numa registration, isolated store,
    // non-redirecting transport and browser backed by verified HTTPS App Links.
    public static NumaAccount ForBrowser(HttpClient http, IssuerEndpoints profile,
        IRefreshTokenStore store, Func<Uri, CancellationToken, Task<Uri>> verifiedBrowser,
        Func<string, string, CancellationToken, ValueTask<NumaTableBinding?>>? confirm = null,
        Func<string, CancellationToken, ValueTask<NumaTableBinding?>>? activate = null)
    {
        ArgumentNullException.ThrowIfNull(verifiedBrowser);
        if (string.IsNullOrWhiteSpace(profile.ClientId) ||
            new[] { profile.Authorization, profile.Token, profile.Revocation, profile.RedirectUri }
                .Any(u => u is not { IsAbsoluteUri: true } || u.Scheme != Uri.UriSchemeHttps ||
                    u.UserInfo.Length != 0 || u.Fragment.Length != 0 || u.Query.Length != 0))
            throw new ArgumentException("Invalid private account profile", nameof(profile));

        return new NumaAccount(new AccountSession(http, profile with { Scope = "openid" }, store))
        {
            _verifiedBrowser = verifiedBrowser,
            _redirect = profile.RedirectUri,
            _clientId = profile.ClientId,
            _confirm = confirm,
            _activate = activate
        };
    }

    public async Task SignInAsync(CancellationToken ct)
    {
        using var pending = CancellationTokenSource.CreateLinkedTokenSource(ct, _logout.Token);
        var token = pending.Token;
        token.ThrowIfCancellationRequested();
        if (_verifiedBrowser is null || _redirect is null ||
            Interlocked.CompareExchange(ref _opening, 1, 0) != 0)
            throw new InvalidOperationException("Browser login unavailable");
        try
        {
            if (account.State == SessionState.SignedIn)
                throw new InvalidOperationException("Already signed in");
            var request = account.BeginLogin();
            var result = await _verifiedBrowser(request.Url, token).WaitAsync(token);
            token.ThrowIfCancellationRequested();
            if (result is not { IsAbsoluteUri: true } || result.Fragment.Length != 0 ||
                !result.OriginalString.StartsWith(_redirect.AbsoluteUri + "?", StringComparison.Ordinal))
                throw new SessionException("unexpected_redirect");

            // The SDK handles state and PKCE. Its code exchange is outside its refresh lock.
            await _exchange.WaitAsync(token);
            try
            {
                token.ThrowIfCancellationRequested();
                await account.CompleteLoginAsync(request, result, token);
                if (token.IsCancellationRequested)
                {
                    await account.SignOutAsync(token);
                    token.ThrowIfCancellationRequested();
                }
            }
            finally { _exchange.Release(); }
        }
        finally { Volatile.Write(ref _opening, 0); }
    }

    // Only a new session goes to the system browser. A refused refresh never starts another login.
    internal async Task<bool> ConnectAsync(CancellationToken ct)
    {
        if (_verifiedBrowser is null) return false;
        if (account.State == SessionState.SignedOut) await SignInAsync(ct);
        return await ResumeAsync(ct);
    }

    // The primary bearer never leaves this account for a messaging operation.
    // Ask only its own issuer, returning just the verified subject to the caller.
    internal async Task<string?> VerifiedSubjectAsync(HttpClient http, Uri issuer, string client,
        string audience, CancellationToken ct)
    {
        if (!SignedIn || _clientId != client) return null;
        using var pending = CancellationTokenSource.CreateLinkedTokenSource(ct, _logout.Token);
        var token = pending.Token;
        string? rejected = null, expected = null;
        while (await AccessAsync(rejected, token).ConfigureAwait(false) is { } access)
        {
            if (NumaMessagesRegistration.Subject(access, issuer, client, audience) is not { } subject ||
                expected != null && expected != subject) return null;
            using var request = new HttpRequestMessage(HttpMethod.Get, issuer.AbsoluteUri + "/protocol/openid-connect/userinfo");
            request.Headers.Authorization = new("Bearer", access);
            using var response = await http.SendAsync(request, token).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized && rejected == null)
            {
                rejected = access;
                expected = subject;
                continue;
            }
            if (response.StatusCode != System.Net.HttpStatusCode.OK) return null;
            var body = JsonElement.Parse(await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false),
                new JsonDocumentOptions { AllowDuplicateProperties = false });
            token.ThrowIfCancellationRequested();
            return SignedIn && body.ValueKind == JsonValueKind.Object && body.TryGetProperty("sub", out var sub) &&
                sub.ValueKind == JsonValueKind.String && sub.GetString() == subject ? subject : null;
        }
        return null;
    }

    private async Task<string?> AccessAsync(string? rejected, CancellationToken token)
    {
        try
        {
            var access = rejected == null
                ? await account.GetAccessTokenAsync(token).ConfigureAwait(false)
                : await account.RenewAfterUnauthorizedAsync(rejected, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return string.IsNullOrWhiteSpace(access) || !SignedIn ? null : access;
        }
        finally
        {
            // Notify dependent operations even if the screen closed during a definitive
            // refusal. Neither a cancelled caller nor a network failure ends a valid session.
            if (account.State == SessionState.Ended) Dispose();
        }
    }

    // Called only for the registered service after native sign-in or restoration.
    internal async Task<NumaTableBinding?> DiscoverAsync(CancellationToken ct, bool activate = false)
    {
        if (_confirm is null || !SignedIn || (activate && _activate is null)) return null;
        return (await CheckVaultAsync(string.Empty, activate, ct).ConfigureAwait(false)).Binding;
    }

    // Retry only the read-only confirmation, once. A second 401 still blocks access but
    // cannot establish that the owner lost the binding. Never replay an activation POST.
    private async Task<(NumaTableBinding? Binding, string? Access)> CheckVaultAsync(
        string vaultId, bool activate, CancellationToken ct)
    {
        using var pending = CancellationTokenSource.CreateLinkedTokenSource(ct, _logout.Token);
        var token = pending.Token;
        string? rejected = null;
        while (await AccessAsync(rejected, token).ConfigureAwait(false) is { } access)
        {
            try
            {
                var binding = activate
                    ? await _activate!(access, token).ConfigureAwait(false)
                    : await _confirm!(access, vaultId, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                return (binding, access);
            }
            catch (NumaBearerRejectedException) when (!activate && rejected == null)
            {
                rejected = access;
            }
        }
        return default;
    }

    // The trusted host supplies the existing read-only confirmation at construction. No caller
    // selects a token recipient later. Check the exact binding again before every push and pull.
    internal async Task<string?> VerifiedAccessAsync(NumaTableBinding expected, CancellationToken ct,
        Action? historyChanged = null)
    {
        ct.ThrowIfCancellationRequested();
        if (_confirm is null || _logout.IsCancellationRequested || expected.Client != _clientId ||
            string.IsNullOrWhiteSpace(expected.Audience) || expected.VaultId is not { Length: > 0 and <= 64 } ||
            !expected.VaultId.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' or ':') ||
            expected.Scope is not { } scope || string.IsNullOrWhiteSpace(scope.Subject) ||
            string.IsNullOrWhiteSpace(scope.Issuer) || string.IsNullOrWhiteSpace(scope.ServiceInstance) ||
            string.IsNullOrWhiteSpace(scope.Space) || expected.Origin is not { IsAbsoluteUri: true } origin ||
            origin.Scheme != Uri.UriSchemeHttps || origin.Host.Length == 0 || origin.UserInfo.Length != 0 ||
            origin.PathAndQuery != "/" || origin.Fragment.Length != 0) return null;
        var (current, access) = await CheckVaultAsync(expected.VaultId, false, ct).ConfigureAwait(false);
        if (current is { HistoryGeneration: not null } && current.HistoryGeneration != expected.HistoryGeneration &&
            current.Origin.AbsoluteUri == origin.AbsoluteUri && current == (expected with { HistoryGeneration = current.HistoryGeneration }))
            historyChanged?.Invoke();
        return !_logout.IsCancellationRequested && current == expected &&
            current.Origin.AbsoluteUri == origin.AbsoluteUri ? access : null;
    }

    // A successful refresh establishes account availability, never a service grant.
    public async Task<bool> ResumeAsync(CancellationToken ct)
    {
        using var pending = CancellationTokenSource.CreateLinkedTokenSource(ct, _logout.Token);
        var token = pending.Token;
        token.ThrowIfCancellationRequested();
        if (account.State != SessionState.SignedIn) return false;
        return await AccessAsync(null, token).ConfigureAwait(false) is not null;
    }

    public async Task SignOutAsync(CancellationToken ct)
    {
        Dispose(); // Local access ends before the first await, including offline sign-out.
        await _exchange.WaitAsync();
        try { await account.SignOutAsync(ct); }
        finally { _exchange.Release(); }
    }

    public void Dispose() => _logout.Cancel();
}
