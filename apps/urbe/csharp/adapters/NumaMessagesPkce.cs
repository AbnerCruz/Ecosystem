using Ecosystem.Identity.Client;

namespace Urbe.Client;

// Supplied only by the reviewed host. Neither a note nor a redirect can set these values.
public sealed record NumaMessagesProfile(string Instance, IRefreshTokenStore Refresh)
{
    // Optional, independent grant from the host for the exact revision and destination.
    public NoteCopyPermission? MayCopyToNotes { get; init; }
    public const string Client = "eco-numa-mensagens";
    public const string Audience = "abi-mensagens-numa-v1";
}

// A trusted host may admit one already authorized delivery for this session.
// It must not construct this grant from a preview or an incoming intent. The
// matching approval in the UI is still required, including on a second read.
public sealed class NumaNoteCopyGrant(NoteCopyRequest approved, DateTimeOffset expires, CancellationToken revoked)
{
    public ValueTask<bool> AllowsAsync(NoteCopyRequest request, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        return ValueTask.FromResult(revoked.CanBeCanceled && !revoked.IsCancellationRequested &&
            expires > DateTimeOffset.UtcNow && approved == request &&
            request.Recipient.ClientId == NumaMessagesProfile.Client &&
            request.Recipient.Audience == NumaMessagesProfile.Audience &&
            request.Classification == "org" && !string.IsNullOrWhiteSpace(request.DestinationVault));
    }
}

// One per device login, not per view. Only this client may acquire a Messages bearer.
// The system browser shares the issuer cookie, never either app's refresh token.
internal sealed class NumaMessagesPkce
{
    private readonly HttpClient _http;
    private readonly Uri _issuer;
    private readonly string _syncClient, _syncAudience;
    private readonly IssuerEndpoints _endpoints;
    private readonly IRefreshTokenStore _store;
    private readonly Func<Uri, CancellationToken, Task<Uri>> _browser;
    private readonly Action _verify;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private AccountSession? _messages;
    internal NumaMessagesRegistration Registration { get; }

    internal NumaMessagesPkce(NumaMessagesProfile profile, HttpClient http, Uri issuer, Uri callback,
        string syncClient, string syncAudience, IRefreshTokenStore syncStore,
        Func<Uri, CancellationToken, Task<Uri>> browser, Action verify)
    {
        var origin = new Uri(issuer, "/");
        if (issuer.AbsoluteUri != origin.AbsoluteUri + "realms/eco" || !issuer.IsDefaultPort ||
            callback.AbsoluteUri != origin.AbsoluteUri + "numa/account/callback" ||
            syncClient == NumaMessagesProfile.Client || syncAudience == NumaMessagesProfile.Audience ||
            profile.Refresh == null || ReferenceEquals(syncStore, profile.Refresh) ||
            string.IsNullOrWhiteSpace(profile.Instance))
            throw new ArgumentException("Invalid dedicated Messages profile");
        (_http, _issuer, _syncClient, _syncAudience, _store, _browser, _verify) =
            (http, issuer, syncClient, syncAudience, profile.Refresh, browser, verify);
        // The fixed Conta Abi realm exposes only these issuer paths to this flow.
        var oidc = issuer.AbsoluteUri + "/protocol/openid-connect/";
        _endpoints = new(new Uri(oidc + "auth"), new Uri(oidc + "token"), new Uri(oidc + "revoke"),
            NumaMessagesProfile.Client, callback, "openid");
        Registration = NumaMessagesRegistration.FromAuthority(origin, profile.Instance,
            NumaMessagesProfile.Audience, issuer, NumaMessagesProfile.Client, AcquireAsync, profile.MayCopyToNotes);
    }

    private Task<string?> SubjectAsync(NumaAccount owner, CancellationToken ct) =>
        owner.VerifiedSubjectAsync(_http, _issuer, _syncClient, _syncAudience, ct);

    private async Task<NumaMessagesCredential?> AcquireAsync(NumaAccount owner, CancellationToken ct)
    {
        var subject = await SubjectAsync(owner, ct);
        if (subject == null) return null;
        await _gate.WaitAsync(ct);
        try
        {
            ct.ThrowIfCancellationRequested();
            if (!owner.SignedIn) return null;
            _verify();
            if (_messages == null || _messages.State == SessionState.Ended)
                _messages = new AccountSession(_http, _endpoints, _store);
            var session = _messages;
            if (session.State == SessionState.SignedOut)
            {
                var request = session.BeginLogin();
                var callback = await _browser(new Uri(request.Url.AbsoluteUri + "&prompt=none"), ct).WaitAsync(ct);
                ct.ThrowIfCancellationRequested();
                _verify();
                if (!owner.SignedIn || !ValidReturn(callback, request.State))
                    throw new SessionException("unexpected_messages_return");
                await session.CompleteLoginAsync(request, callback, ct);
            }

            async Task<string?> Access(CancellationToken token)
            {
                // A refusal during a later renewal also closes the inbox. Do not
                // expose an issuer error to a conversation command or to its UI.
                try { return await ReadAsync(token); }
                catch (SessionException) { return null; }
            }

            async Task<string?> ReadAsync(CancellationToken token)
            {
                using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(owner.SignedOut, token);
                var current = lifetime.Token;
                current.ThrowIfCancellationRequested();
                if (!owner.SignedIn || _messages != session || await SubjectAsync(owner, current) != subject) return null;
                var access = await session.GetAccessTokenAsync(current);
                current.ThrowIfCancellationRequested();
                if (access == null || _messages != session || !owner.SignedIn) return null;
                // A restored Messages store or another browser account must never
                // switch the current owner. Erase a mismatched refresh on refusal.
                if (NumaMessagesRegistration.Subject(access, _issuer, NumaMessagesProfile.Client,
                    NumaMessagesProfile.Audience) == subject) return access;
                await session.SignOutAsync(current);
                return null;
            }
            return new(subject, Access);
        }
        finally { _gate.Release(); }
    }

    private bool ValidReturn(Uri uri, string state)
    {
        if (!uri.IsAbsoluteUri || uri.Fragment.Length != 0 ||
            !uri.OriginalString.StartsWith(_endpoints.RedirectUri.AbsoluteUri + "?", StringComparison.Ordinal)) return false;
        var query = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in uri.Query[1..].Split('&'))
        {
            var parts = item.Split('=', 2);
            if (parts.Length != 2 || !query.TryAdd(Uri.UnescapeDataString(parts[0]), Uri.UnescapeDataString(parts[1])))
                return false;
        }
        return query.GetValueOrDefault("state") == state && query.GetValueOrDefault("iss") == _issuer.AbsoluteUri &&
            !string.IsNullOrEmpty(query.GetValueOrDefault("code")) && !query.ContainsKey("error");
    }

    internal IssuerEndpoints PrimaryEndpoints => _endpoints with { ClientId = _syncClient };

    internal async Task SignOutAsync()
    {
        await _gate.WaitAsync();
        try
        {
            var session = _messages ?? new AccountSession(_http, _endpoints, _store);
            _messages = null;
            await session.SignOutAsync(CancellationToken.None);
        }
        catch (SessionException)
        {
            _store.Save(null);
            throw;
        }
        finally { _gate.Release(); }
    }
}
