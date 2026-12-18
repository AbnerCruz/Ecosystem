using Ecosystem.Identity.Client;

namespace Urbe.Client;

// Compiled by the private composition host. No dependency on another product or its keystore.
public sealed class NumaAccount(AccountSession account) : IDisposable
{
    private readonly CancellationTokenSource _logout = new();

    private readonly SemaphoreSlim _exchange = new(1, 1);
    private Func<Uri, CancellationToken, Task<Uri>>? _verifiedBrowser;
    private Uri? _redirect;
    private int _opening;

    // Only the trusted native host supplies the Numa registration, isolated store,
    // non-redirecting transport and browser backed by verified HTTPS App Links.
    public static NumaAccount ForBrowser(HttpClient http, IssuerEndpoints profile,
        IRefreshTokenStore store, Func<Uri, CancellationToken, Task<Uri>> verifiedBrowser)
    {
        ArgumentNullException.ThrowIfNull(verifiedBrowser);
        if (string.IsNullOrWhiteSpace(profile.ClientId) ||
            new[] { profile.Authorization, profile.Token, profile.Revocation, profile.RedirectUri }
                .Any(u => u is not { IsAbsoluteUri: true } || u.Scheme != Uri.UriSchemeHttps ||
                    u.UserInfo.Length != 0 || u.Fragment.Length != 0 || u.Query.Length != 0))
            throw new ArgumentException("Invalid private account profile", nameof(profile));

        return new NumaAccount(new AccountSession(http, profile, store))
        {
            _verifiedBrowser = verifiedBrowser,
            _redirect = profile.RedirectUri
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

    // A successful refresh establishes account availability, never a service grant.
    public async Task<bool> ResumeAsync(CancellationToken ct)
    {
        using var pending = CancellationTokenSource.CreateLinkedTokenSource(ct, _logout.Token);
        var token = pending.Token;
        token.ThrowIfCancellationRequested();
        if (account.State != SessionState.SignedIn) return false;
        var access = await account.GetAccessTokenAsync(token);
        token.ThrowIfCancellationRequested();
        return account.State == SessionState.SignedIn && !string.IsNullOrWhiteSpace(access);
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
