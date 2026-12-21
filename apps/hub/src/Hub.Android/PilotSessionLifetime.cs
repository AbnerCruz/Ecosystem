#if HUB_IDENTITY_PILOT
using Ecosystem.Identity.Client;

namespace HubApp;

// Called only inside the process-wide UI gate. No Activity, callback URL or raw token is retained.
internal sealed class PilotSessionLifetime
{
    private PilotBrowserLogin.Binding? _active;

    internal void AcceptReturn(PilotBrowserLogin.Binding binding,
        Func<PilotIdentityConfiguration> verify)
    {
        try
        {
            if (verify() != binding.Profile) throw new SessionException("pilot_installation_changed");
            if (binding.Session.State != SessionState.SignedIn)
                throw new SessionException("pilot_session_not_persisted");
            binding.PersistLogin();
            _active = binding;
        }
        catch
        {
            // Only a just-consumed login may be rolled back. Unrelated intents never get here.
            _active = null;
            binding.Session.Invalidate();
            binding.DiscardLogin();
            throw;
        }
    }

    private void Accept(PilotBrowserLogin.Binding binding, IRefreshTokenStore store)
    {
        if (binding.Session.State != SessionState.SignedIn || string.IsNullOrWhiteSpace(store.Load()))
        {
            binding.Session.Invalidate();
            throw new SessionException("pilot_session_not_persisted");
        }
        _active = binding;
    }

    internal async Task<bool> ResumeAsync(PilotIdentityConfiguration profile, IRefreshTokenStore store,
        Func<CancellationToken, Task<PilotBrowserLogin.Binding>> open,
        Func<PilotIdentityConfiguration> verify, CancellationToken ct)
    {
        var saved = _active;
        _active = null;
        if (string.IsNullOrWhiteSpace(store.Load())) return false;
        var binding = saved is not null && saved.Profile == profile ? saved : await open(ct);
        if (binding.Profile != profile || verify() != profile)
            throw new SessionException("pilot_installation_changed");
        if (string.IsNullOrWhiteSpace(await binding.Session.GetAccessTokenAsync(ct))) return false;
        if (verify() != profile) throw new SessionException("pilot_installation_changed");
        Accept(binding, store);
        return true;
    }

    internal async Task<bool> SignOutAsync(PilotIdentityConfiguration profile, IRefreshTokenStore store,
        Func<IRefreshTokenStore, CancellationToken, Task<PilotBrowserLogin.Binding>> open, CancellationToken ct)
    {
        _active?.Session.Invalidate();
        _active = null;
        // A process killed during discovery must not leave a resumable session.
        // Keep only a temporary copy for the existing issuer revocation flow.
        var pending = new MemoryRefreshTokenStore();
        try
        {
            try { pending.Save(store.Load()); }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                store.Save(null); // an unreadable envelope still needs removal
                return false;
            }
            if (pending.Load() is null) return true;
            store.Save(null); // propagate wipe failure, never report success or start discovery
            try
            {
                var binding = await open(pending, ct);
                if (binding.Profile != profile) return false;
                await binding.Session.SignOutAsync(ct);
                return true;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                return false; // local sign-out succeeded, remote revocation unconfirmed
            }
        }
        finally { pending.Save(null); }
    }
}
#endif
