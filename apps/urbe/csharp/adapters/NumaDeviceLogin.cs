using Ecosystem.Identity.Client;

namespace Urbe.Client;

// One instance per app/profile. The public client owns its browser exchange and its own refresh store.
// Only a separately provisioned Sync grant can turn identity into access to any vault.
public sealed class NumaDeviceLogin
{
    private readonly HttpClient _http;
    private readonly Uri _issuer, _return;
    private readonly string _client, _audience;
    private readonly IRefreshTokenStore _store;
    private readonly Func<Uri, CancellationToken, Task<Uri>> _browser;
    private readonly Func<bool> _canStart;
    private readonly Action _verify;
    private readonly Func<string, NumaTableGrant?>? _grant;
    private readonly Func<string, string, CancellationToken, ValueTask<NumaTableBinding?>>? _confirm;
    private readonly Func<string, CancellationToken, ValueTask<NumaTableBinding?>>? _activate;
    internal NumaSyncDiscovery? Discovery { get; }
    private readonly SemaphoreSlim _gate = new(1, 1);
    private CancellationTokenSource? _opening;
    private NumaAccount? _session;
    private NativeMessagesSession? _messages;
    private readonly NumaMessagesRegistration? _registration;
    internal bool HasMessagesRegistration => _registration != null;
    private bool _signingOut;

    public NumaDeviceLogin(HttpClient http, Uri issuer, string client, string audience, Uri callback,
        IRefreshTokenStore store, Func<Uri, CancellationToken, Task<Uri>> browser,
        Func<bool> mayStart, Action verifyInstallation, Func<string, NumaTableGrant?>? grant = null,
        Func<string, string, CancellationToken, ValueTask<NumaTableBinding?>>? confirm = null, NumaSyncDiscovery? discovery = null,
        NumaMessagesRegistration? messages = null)
    {
        if (!Https(issuer) || !Https(callback) || callback.AbsolutePath == "/" ||
            string.IsNullOrWhiteSpace(client) || string.IsNullOrWhiteSpace(audience) ||
            (grant is null) != (confirm is null) || (grant != null && discovery != null))
            throw new ArgumentException("Invalid Numa registration");
        (_http, _issuer, _client, _audience, _return) = (http, issuer, client, audience, callback);
        (_store, _browser, _canStart, _verify) = (store, browser, mayStart, verifyInstallation);
        if (messages != null && (!Https(messages.Origin) || !messages.Origin.IsDefaultPort ||
            messages.Origin.AbsolutePath != "/" || string.IsNullOrWhiteSpace(messages.Audience) ||
            messages.Audience == audience || string.IsNullOrWhiteSpace(messages.InstanceId) || messages.Resolve == null))
            throw new ArgumentException("Invalid messaging registration", nameof(messages));
        _registration = messages;
        Discovery = discovery;
        _grant = grant;
        _confirm = discovery is null ? confirm : (token, _, ct) => discovery.ReadAsync(token, _issuer, _audience, _client, ct);
        _activate = discovery is null ? null : (token, ct) => discovery.ActivateAsync(token, _issuer, _audience, _client, ct);
    }

    private static bool Https(Uri u) => u is { IsAbsoluteUri: true } && u.Scheme == Uri.UriSchemeHttps &&
        u.UserInfo.Length == 0 && u.Query.Length == 0 && u.Fragment.Length == 0;
    internal bool Busy => _opening != null || _signingOut;
    internal bool CanCancel => _opening != null && !_signingOut;
    private bool _resumed;
    internal bool HasSession => _resumed && _session?.SignedIn == true;
    // In-memory identity only; a sign-out or account replacement cannot resume the intent.
    internal NumaAccount? AuthenticatedAccount => !_signingOut && _session is { SignedIn: true } account ? account : null;
    internal MessagesInbox? CurrentMessages => HasSession && !_signingOut && _messages is { IsActive: true } session
        ? session.Inbox : null;

    // Resolve only for the login that opened the menu. Never exchange a vault
    // credential or infer membership from the existence of a local selection.
    internal async Task<MessagesInbox?> OpenRegisteredMessagesAsync(NumaAccount expected, CancellationToken ct)
    {
        if (_registration == null || AuthenticatedAccount != expected || !HasSession) return null;
        _verify();
        if (CurrentMessages is { } current) return current;
        if (!await AttachMessagesAsync((account, token) => account == expected
            ? _registration.Resolve(account, token) : Task.FromResult<NumaMessagesGrant?>(null), ct)) return null;
        return AuthenticatedAccount == expected ? CurrentMessages : null;
    }

    // The trusted host resolves a separate Messages grant for the current native account's verified subject.
    // This path never passes the native account bearer or the vault grant to the source.
    public async Task<bool> AttachMessagesAsync(
        Func<NumaAccount, CancellationToken, Task<NumaMessagesGrant?>> authorizeMessages, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(authorizeMessages);
        if (_signingOut || !HasSession || _session is not { } account) return false;
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(account.SignedOut, ct);
        var token = lifetime.Token;
        token.ThrowIfCancellationRequested();
        var grant = await authorizeMessages(account, token);
        await _gate.WaitAsync(token);
        try
        {
            token.ThrowIfCancellationRequested();
            if (_signingOut || !HasSession || _session != account) return false;
            if (grant is null || !ReferenceEquals(grant.Account, account) ||
                string.IsNullOrWhiteSpace(grant.AuthenticatedSubject) || grant.AuthenticatedSubject != grant.Binding.Subject ||
                grant.Binding.Issuer != _issuer.AbsoluteUri || grant.Binding.ClientId != _client ||
                grant.Binding.Audience == _audience ||
                (_registration != null && (grant.Binding.Origin.AbsoluteUri != _registration.Origin.AbsoluteUri ||
                    grant.Binding.InstanceId != _registration.InstanceId || grant.Binding.Audience != _registration.Audience)))
            {
                _messages?.Dispose();
                _messages = null;
                return false;
            }

            _messages = NativeMessagesSession.Attach(grant.Binding, grant.GetCredential, grant.Verify, account.SignedOut, grant.MayCopyToNotes);
            return _messages.IsActive;
        }
        finally { _gate.Release(); }
    }

    internal bool MayHaveStoredSession
    {
        get
        {
            try { return _store.Load() != null; }
            catch (SessionException) { return true; }
        }
    }

    internal NumaTableBinding? LastSelection()
    {
        if (_signingOut || Discovery is null || _store is not INumaLocalSelection local) return null;
        _verify();
        return local.LoadSelection() is { } value ? Discovery.Decode(value, _issuer, _audience, _client) : null;
    }

    internal void RememberSelection(NumaVaultSession? confirmed)
    {
        if (_signingOut || Discovery == null || _store is not INumaLocalSelection local) return;
        if (confirmed is null) local.SaveSelection(null);
        else if (confirmed.Account == _session && HasSession && !confirmed.OfflineGrantEnd.IsCancellationRequested)
            local.SaveSelection(NumaSyncDiscovery.Encode(confirmed.Binding));
    }

    // A cold offline open has no access token. Never launch a browser from the queue, and
    // check the complete live binding again even when an encrypted selection exists.
    internal async Task<string?> RecheckStoredAsync(NumaTableBinding expected, CancellationToken ct, Action? historyChanged = null)
    {
        if (LastSelection() != expected) return null;
        if (!HasSession && !await ConnectAsync(false, ct, restoreOnly: true).ConfigureAwait(false)) return null;
        if (_signingOut || _session is not { SignedIn: true } account) return null;
        return await account.VerifiedAccessAsync(expected, ct, historyChanged).ConfigureAwait(false);
    }

    // UI lifecycle calls are serialized. Closing a vault never signs out the whole device.
    internal async Task<bool> ConnectAsync(bool requested, CancellationToken ct = default, bool restoreOnly = false)
    {
        if (_signingOut) return false;
        await _gate.WaitAsync(ct);
        using var opening = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _opening = opening;
        try
        {
            if (_signingOut) return false;
            _verify();
            if (_session is { SignedIn: true }) return _resumed = await _session.ResumeAsync(opening.Token);
            if (!requested && _store.Load() is null && (restoreOnly || !_canStart())) return false;
            var info = await OidcDiscovery.FetchAsync(_http, _issuer, opening.Token);
            var endpoints = info.ToEndpoints(_client, _return, "openid");
            if (new[] { endpoints.Authorization, endpoints.Token, endpoints.Revocation, info.JwksUri }
                .Any(u => !Https(u) || u.GetLeftPart(UriPartial.Authority) != _issuer.GetLeftPart(UriPartial.Authority)))
                throw new SessionException("issuer_origin_mismatch");
            _verify();
            opening.Token.ThrowIfCancellationRequested();
            _session?.Dispose();
            _session = NumaAccount.ForBrowser(_http, endpoints, _store, _browser, _confirm, _activate);
            return _resumed = restoreOnly ? await _session.ResumeAsync(opening.Token)
                : await _session.ConnectAsync(opening.Token);
        }
        finally
        {
            _opening = null;
            _gate.Release();
        }
    }

    internal async Task<NumaVaultSession?> DiscoverAsync(CancellationToken ct, bool activate = false)
    {
        if (Discovery is null || _signingOut || !_resumed || _session is not { SignedIn: true } account) return null;
        var binding = await account.DiscoverAsync(ct, activate);
        if (binding == null || _signingOut || _session != account || !account.SignedIn) return null;
        return new(account, binding, account.SignedOut);
    }

    internal NumaVaultSession? ForVault(string localKey)
    {
        if (_signingOut || !_resumed || _session is not { SignedIn: true } account || _grant is null) return null;
        var permit = _grant(localKey);
        if (permit?.Binding is not { Scope: { } scope } binding || !permit.OfflineGrantEnd.CanBeCanceled ||
            permit.OfflineGrantEnd.IsCancellationRequested || binding.Client != _client ||
            binding.Audience != _audience || scope.Issuer != _issuer.AbsoluteUri) return null;
        return new(account, binding, permit.OfflineGrantEnd);
    }

    internal void CancelOpening() => _opening?.Cancel();

    internal async Task SignOutAsync()
    {
        if (_signingOut) return;
        _signingOut = true;
        CancelOpening();
        _session?.Dispose();
        await _gate.WaitAsync();
        try
        {
            var account = _session;
            _session = null;
            _resumed = false;
            if (account != null) await account.SignOutAsync(CancellationToken.None);
            else if (MayHaveStoredSession)
            {
                // Even without discovery or a working link, local sign-out must still be possible.
                _store.Save(null);
                throw new SessionException("remote_revocation_unconfirmed");
            }
        }
        finally
        {
            _signingOut = false;
            _gate.Release();
        }
    }
}

public sealed record NumaTableGrant(NumaTableBinding Binding, CancellationToken OfflineGrantEnd);

/// <summary>Optional native registration. Resolve must independently confirm the subject of
/// this login and obtain a participant grant for this exact resource, or return null.
/// No service response, note, intent or local preference can register an origin.</summary>
public sealed record NumaMessagesRegistration(Uri Origin, string Audience, string InstanceId,
    Func<NumaAccount, CancellationToken, Task<NumaMessagesGrant?>> Resolve);

/// <summary>Trusted host input for a confirmed participant binding, with its own credential and verifier.</summary>
public sealed record NumaMessagesGrant(NumaAccount Account, string AuthenticatedSubject,
    MessagesBinding Binding, Func<CancellationToken, Task<string?>> GetCredential,
    Func<string, CancellationToken, Task<MessagesBinding?>> Verify)
{
    public NoteCopyPermission? MayCopyToNotes { get; init; }
}
