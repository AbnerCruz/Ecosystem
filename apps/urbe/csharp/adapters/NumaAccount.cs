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

#if NUMA_MESSAGES_LAB
#if NUMA_IDENTITY_PILOT
    // The native host supplies a Numa-only session, provisioned profile and trusted verifier.
    // A saved refresh token alone does not establish access to the inbox.
    public async Task<NativeMessagesSession?> ResumeMessagesAsync(MessagesBinding provisioned,
        Func<string, CancellationToken, Task<MessagesBinding?>> verify, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(provisioned);
        ArgumentNullException.ThrowIfNull(verify);
        using var pending = CancellationTokenSource.CreateLinkedTokenSource(ct, _logout.Token);
        var token = pending.Token;
        token.ThrowIfCancellationRequested();
        var ticket = NativeMessagesSession.BeginTransition();
        if (account.State != SessionState.SignedIn) return null;
        var access = await account.GetAccessTokenAsync(token);
        token.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(access) || await verify(access, token) != provisioned) return null;
        token.ThrowIfCancellationRequested();
        if (account.State != SessionState.SignedIn) return null;
        var session = NativeMessagesSession.Publish(ticket, provisioned, GetAccess, VerifyWith(verify), _logout.Token);
        return session.IsActive ? session : null;
    }
#endif

    public NativeMessagesSession Connect(MessagesBinding provisioned,
        Func<string, CancellationToken, Task<MessagesBinding?>> verify)
    {
        ArgumentNullException.ThrowIfNull(verify);
        if (account.State != SessionState.SignedIn)
        {
            Dispose();
            throw new InvalidOperationException("Account unavailable");
        }
        return NativeMessagesSession.Attach(provisioned, GetAccess, VerifyWith(verify), _logout.Token);
    }

    private async Task<string?> GetAccess(CancellationToken ct)
    {
        try { return await account.GetAccessTokenAsync(ct); }
        catch (SessionException) { return null; }
    }

    private Func<string, CancellationToken, Task<MessagesBinding?>> VerifyWith(
        Func<string, CancellationToken, Task<MessagesBinding?>> verify) => async (credential, ct) =>
    {
        var binding = await verify(credential, ct);
        return account.State == SessionState.SignedIn ? binding : null;
    };

#endif

    public Task SignOutAsync(CancellationToken ct)
    {
        Dispose(); // Local access ends before the first await, including offline sign-out.
        return account.SignOutAsync(ct);
    }

    public void Dispose() => _logout.Cancel();
}
