#if HUB_IDENTITY_PILOT
using Ecosystem.Identity.Client;

namespace HubApp;

// One process-local browser round trip. Never persist the PKCE verifier or the callback URI.
internal sealed class PilotBrowserLogin(TimeProvider clock)
{
    internal sealed class Binding(AccountSession session, PilotIdentityConfiguration profile)
    {
        internal AccountSession Session { get; } = session;
        internal PilotIdentityConfiguration Profile { get; } = profile;
        private LoginStore? Login { get; init; }
        internal bool IsBrowserLogin => Login is not null;

        internal static Binding ForLogin(HttpClient client, IssuerEndpoints endpoints,
            IRefreshTokenStore vault, PilotIdentityConfiguration profile)
        {
            if (vault.Load() is not null) throw new SessionException("pilot_session_already_present");
            var login = new LoginStore(vault);
            return new(new AccountSession(client, endpoints, login), profile) { Login = login };
        }

        internal void PersistLogin() =>
            (Login ?? throw new SessionException("pilot_session_not_pending")).Persist();

        internal void DiscardLogin() => Login?.Discard();
    }

    // AccountSession writes during the exchange. Keep that first write volatile
    // until the final installation check. Later rotations go directly to the vault.
    private sealed class LoginStore(IRefreshTokenStore vault) : IRefreshTokenStore
    {
        private readonly MemoryRefreshTokenStore _pending = new();
        private bool _accepted;

        public string? Load() => (_accepted ? vault : _pending).Load();
        public void Save(string? value) => (_accepted ? vault : _pending).Save(value);
        internal void Discard() => _pending.Save(null);

        internal void Persist()
        {
            var value = _pending.Load();
            if (string.IsNullOrWhiteSpace(value)) throw new SessionException("pilot_session_not_persisted");
            if (vault.Load() is not null) throw new SessionException("pilot_session_already_present");
            try
            {
                vault.Save(value);
                if (vault.Load() != value) throw new SessionException("pilot_session_not_persisted");
                _accepted = true;
            }
            catch
            {
                vault.Save(null);
                throw;
            }
            finally { Discard(); }
        }
    }

    private sealed record Pending(Binding Owner, AuthorizationRequest Request, long Started);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile Pending? _pending;
    internal bool Waiting => _pending is { } attempt &&
        clock.GetElapsedTime(attempt.Started) < TimeSpan.FromMinutes(3);

    internal async Task BeginAsync(Func<CancellationToken, Task<Binding>> open, Action<Uri> launch,
        CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            _pending = null;
            var owner = await open(ct);
            ct.ThrowIfCancellationRequested();
            if (!owner.IsBrowserLogin) throw new SessionException("pilot_login_store_required");
            if (owner.Session.State != SessionState.SignedOut)
                throw new SessionException("pilot_session_already_present");
            var request = owner.Session.BeginLogin();
            if (!owner.Profile.IsSameOrigin(request.Url)) throw new SessionException("pilot_origin_invalid");
            _pending = new(owner, request, clock.GetTimestamp());
            try { launch(request.Url); }
            catch { _pending = null; throw; }
        }
        finally { _gate.Release(); }
    }

    internal async Task<Binding?> CompleteAsync(string? address,
        Func<PilotIdentityConfiguration> verifyInstallation, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (_pending is not { } attempt) return null;
            if (clock.GetElapsedTime(attempt.Started) >= TimeSpan.FromMinutes(3))
            {
                _pending = null;
                return null;
            }
            var profile = attempt.Owner.Profile;
            if (address is not { Length: > 0 and <= 8192 } ||
                !address.StartsWith(profile.Callback.AbsoluteUri + "?", StringComparison.Ordinal) ||
                !Uri.TryCreate(address, UriKind.Absolute, out var callback) || !profile.IsCallback(callback))
                return null;

            // Discard unrelated intents without consuming a legitimate pending login.
            var fields = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var part in callback.Query[1..].Split('&'))
            {
                var pair = part.Split('=', 2);
                if (pair.Length != 2 || !fields.TryAdd(Uri.UnescapeDataString(pair[0]),
                    Uri.UnescapeDataString(pair[1].Replace('+', ' ')))) return null;
            }
            if (fields.GetValueOrDefault("state") != attempt.Request.State ||
                (fields.TryGetValue("iss", out var issuer) && issuer != profile.Issuer.AbsoluteUri))
                return null;

            // Consume before any exchange, including cancellation, trust loss and ambiguous failures.
            _pending = null;
            if (fields.ContainsKey("error") || string.IsNullOrWhiteSpace(fields.GetValueOrDefault("code")) ||
                verifyInstallation() != profile) return null;
            var session = attempt.Owner.Session;
            await session.CompleteLoginAsync(attempt.Request, callback, ct);
            return attempt.Owner;
        }
        finally { _gate.Release(); }
    }

    internal enum CancelResult { None, Cancelled, Expired }

    // A stale cancel tap must never turn into sign-out after a callback or timeout.
    internal async Task<CancelResult> CancelPendingAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (_pending is null) return CancelResult.None;
            var result = Waiting ? CancelResult.Cancelled : CancelResult.Expired;
            _pending = null;
            return result;
        }
        finally { _gate.Release(); }
    }
}
#endif
