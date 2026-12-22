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
    internal NumaSyncDiscovery? Discovery { get; }
    private readonly SemaphoreSlim _gate = new(1, 1);
    private CancellationTokenSource? _opening;
    private NumaAccount? _session;
    private bool _signingOut;

    public NumaDeviceLogin(HttpClient http, Uri issuer, string client, string audience, Uri callback,
        IRefreshTokenStore store, Func<Uri, CancellationToken, Task<Uri>> browser,
        Func<bool> mayStart, Action verifyInstallation, Func<string, NumaTableGrant?>? grant = null,
        Func<string, string, CancellationToken, ValueTask<NumaTableBinding?>>? confirm = null, NumaSyncDiscovery? discovery = null)
    {
        if (!Https(issuer) || !Https(callback) || callback.AbsolutePath == "/" ||
            string.IsNullOrWhiteSpace(client) || string.IsNullOrWhiteSpace(audience) ||
            (grant is null) != (confirm is null) || (grant != null && discovery != null))
            throw new ArgumentException("Invalid Numa registration");
        (_http, _issuer, _client, _audience, _return) = (http, issuer, client, audience, callback);
        (_store, _browser, _canStart, _verify) = (store, browser, mayStart, verifyInstallation);
        Discovery = discovery;
        _grant = grant;
        _confirm = discovery is null ? confirm : (token, _, ct) => discovery.ReadAsync(token, _issuer, _audience, _client, ct);
    }

    private static bool Https(Uri u) => u is { IsAbsoluteUri: true } && u.Scheme == Uri.UriSchemeHttps &&
        u.UserInfo.Length == 0 && u.Query.Length == 0 && u.Fragment.Length == 0;
    internal bool Busy => _opening != null || _signingOut;
    internal bool CanCancel => _opening != null && !_signingOut;
    private bool _resumed;
    internal bool HasSession => _resumed && _session?.SignedIn == true;
    internal bool MayHaveStoredSession
    {
        get
        {
            try { return _store.Load() != null; }
            catch (SessionException) { return true; }
        }
    }

    // UI lifecycle calls are serialized. Closing a vault never signs out the whole device.
    internal async Task<bool> ConnectAsync(bool requested)
    {
        if (_signingOut) return false;
        await _gate.WaitAsync();
        using var opening = new CancellationTokenSource();
        _opening = opening;
        try
        {
            if (_signingOut) return false;
            _verify();
            if (_session is { SignedIn: true }) return _resumed = await _session.ResumeAsync(opening.Token);
            if (!requested && _store.Load() is null && !_canStart()) return false;
            var info = await OidcDiscovery.FetchAsync(_http, _issuer, opening.Token);
            var endpoints = info.ToEndpoints(_client, _return, "openid");
            if (new[] { endpoints.Authorization, endpoints.Token, endpoints.Revocation, info.JwksUri }
                .Any(u => !Https(u) || u.GetLeftPart(UriPartial.Authority) != _issuer.GetLeftPart(UriPartial.Authority)))
                throw new SessionException("issuer_origin_mismatch");
            _verify();
            opening.Token.ThrowIfCancellationRequested();
            _session?.Dispose();
            _session = NumaAccount.ForBrowser(_http, endpoints, _store, _browser, _confirm);
            return _resumed = await _session.ConnectAsync(opening.Token);
        }
        finally
        {
            _opening = null;
            _gate.Release();
        }
    }

    internal async Task<NumaVaultSession?> DiscoverAsync(CancellationToken ct)
    {
        if (Discovery is null || _signingOut || !_resumed || _session is not { SignedIn: true } account) return null;
        var binding = await account.DiscoverAsync(ct);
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
