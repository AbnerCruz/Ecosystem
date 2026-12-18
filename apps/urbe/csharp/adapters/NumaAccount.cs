using Ecosystem.Identity.Client;

namespace Urbe.Client;

// Compiled by the private composition host. No dependency on another product or its keystore.
public sealed class NumaAccount(AccountSession account) : IDisposable
{
    private readonly CancellationTokenSource _logout = new();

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

    public Task SignOutAsync(CancellationToken ct)
    {
        Dispose(); // Local access ends before the first await, including offline sign-out.
        return account.SignOutAsync(ct);
    }

    public void Dispose() => _logout.Cancel();
}
