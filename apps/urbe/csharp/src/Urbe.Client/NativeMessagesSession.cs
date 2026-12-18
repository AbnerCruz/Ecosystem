#if NUMA_MESSAGES_LAB
namespace Urbe.Client;

// Process scope, independent of Activity recreation. Only the native account owner supplies
// provisioning and the verifier. Neither the UI nor a service response can select an origin.
public sealed class NativeMessagesSession : IDisposable
{
    private static readonly object Transition = new();
    private static long _generation;
    private static NativeMessagesSession? _current;
    private readonly MessagesInbox _inbox;
    private int _ended;
    private CancellationTokenRegistration _logout;

    internal static MessagesInbox? Current => Volatile.Read(ref _current) is { IsActive: true } active ? active._inbox : null;
    public bool IsActive => Volatile.Read(ref _current) == this && Volatile.Read(ref _ended) == 0;

    private NativeMessagesSession(MessagesBinding expected,
        Func<CancellationToken, Task<string?>> getAccess,
        Func<string, CancellationToken, Task<MessagesBinding?>> verify)
    {
        _inbox = new MessagesInbox(expected, async ct =>
        {
            var credential = await getAccess(ct);
            ct.ThrowIfCancellationRequested();
            if (!string.IsNullOrWhiteSpace(credential))
            {
                var verified = await verify(credential, ct);
                ct.ThrowIfCancellationRequested();
                if (verified == expected && IsActive) return new MessagesAccess(expected, credential);
            }
            Dispose();
            return null;
        });
    }

    // Call on the account transition itself, before publishing the new account to the UI.
    // Cancellation belongs to that login, not to an Activity or an individual request.
    public static NativeMessagesSession Attach(MessagesBinding provisioned,
        Func<CancellationToken, Task<string?>> getAccess,
        Func<string, CancellationToken, Task<MessagesBinding?>> verify, CancellationToken logout) =>
        Publish(BeginTransition(), provisioned, getAccess, verify, logout);

    internal static long BeginTransition()
    {
        long ticket;
        NativeMessagesSession? previous;
        lock (Transition)
        {
            ticket = ++_generation;
            previous = Interlocked.Exchange(ref _current, null);
        }
        previous?.Dispose();
        return ticket;
    }

    internal static NativeMessagesSession Publish(long ticket, MessagesBinding provisioned,
        Func<CancellationToken, Task<string?>> getAccess,
        Func<string, CancellationToken, Task<MessagesBinding?>> verify, CancellationToken logout)
    {
        logout.ThrowIfCancellationRequested();
        if (!logout.CanBeCanceled || provisioned.Origin.Scheme != Uri.UriSchemeHttps ||
            !Uri.TryCreate(provisioned.Issuer, UriKind.Absolute, out var issuer) ||
            issuer.Scheme != Uri.UriSchemeHttps || issuer.UserInfo.Length != 0 ||
            issuer.Query.Length != 0 || issuer.Fragment.Length != 0)
            throw new ArgumentException("Invalid native account profile");
        ArgumentNullException.ThrowIfNull(getAccess);
        ArgumentNullException.ThrowIfNull(verify);
        var session = new NativeMessagesSession(provisioned, getAccess, verify);

        session._logout = logout.Register(session.Dispose);
        lock (Transition)
        {
            if (_generation == ticket && !logout.IsCancellationRequested && session._ended == 0)
                Volatile.Write(ref _current, session);
        }
        if (!session.IsActive)
        {
            session.Dispose();
            session._logout.Unregister();
        }
        return session;
    }

    public void Dispose()
    {
        lock (Transition)
        {
            if (Interlocked.Exchange(ref _ended, 1) != 0) return;
            Interlocked.CompareExchange(ref _current, null, this);
        }
        // Never invoke cancellation callbacks under the publication lock.
        _logout.Unregister();
        _inbox.Dispose();
    }
}
#endif
