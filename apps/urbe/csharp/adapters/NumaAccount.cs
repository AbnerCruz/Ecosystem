using Ecosystem.Identity.Client;

namespace Urbe.Client;

// Compiled by the private composition host. No dependency on another product or its keystore.
public sealed class NumaAccount(AccountSession account) : IDisposable
{
    private readonly CancellationTokenSource _logout = new();

    public NativeMessagesSession Connect(MessagesBinding provisioned,
        Func<string, CancellationToken, Task<MessagesBinding?>> verify)
    {
        ArgumentNullException.ThrowIfNull(verify);
        if (account.State != SessionState.SignedIn)
        {
            Dispose();
            throw new InvalidOperationException("Account unavailable");
        }
        return NativeMessagesSession.Attach(provisioned, async ct =>
        {
            try { return await account.GetAccessTokenAsync(ct); }
            catch (SessionException) { return null; }
        }, async (credential, ct) =>
        {
            var binding = await verify(credential, ct);
            return account.State == SessionState.SignedIn ? binding : null;
        }, _logout.Token);
    }

    public Task SignOutAsync(CancellationToken ct)
    {
        Dispose(); // Local access ends before the first await, including offline sign-out.
        return account.SignOutAsync(ct);
    }

    public void Dispose() => _logout.Cancel();
}
