using Ecosystem.Identity.Client;
using Urbe.Client;

// Composition root for P11. Provisioning, resource discovery and verification are trusted host inputs.
// AccountSession refreshes a credential, but it does not validate JWTs or assert a subject.
internal static class SessionHost
{
    internal static MessagesInbox Connect(AccountSession account, MessagesBinding expected,
        Func<string, CancellationToken, Task<MessagesBinding?>> verifyAccess)
    {
        return new MessagesInbox(expected, async ct =>
        {
            try
            {
                var access = await account.GetAccessTokenAsync(ct);
                if (string.IsNullOrWhiteSpace(access)) return null;
                var verified = await verifyAccess(access, ct);
                return verified == expected && account.State == SessionState.SignedIn
                    ? new MessagesAccess(verified, access) : null;
            }
            catch (SessionException) { return null; }
        });
    }
}
