#if HUB_IDENTITY_PILOT
using System.Reflection;
using System.Security.Cryptography;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Content.PM.Verify.Domain;
using Ecosystem.Identity.Client;

namespace HubApp;

// Private profile only. The build and verified App Link remain gated.
internal static class PilotAccountSession
{
    internal const string Package = "io.ecosystem.hub.pilot";
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        { Timeout = TimeSpan.FromSeconds(12) };

    // PilotIdentityUi serializes all transitions, including Activity recreation and return.
    private static readonly PilotSessionLifetime Lifetime = new();
    internal static bool Waiting => Browser.Waiting;

    internal static bool HasSavedSession(Context context) =>
        OpenStore(context, VerifyLocalInstallation(context)).Load() is not null;

    internal static bool CanEnter(Context context)
    {
        try { VerifyInstallation(context); return true; }
        catch (Exception) { return false; }
    }

    internal static async Task<bool> ResumeAsync(Context context, CancellationToken ct)
    {
        var profile = VerifyInstallation(context);
        return await Lifetime.ResumeAsync(profile, OpenStore(context, profile),
            token => OpenAsync(context, token), () => VerifyInstallation(context), ct);
    }

    internal static async Task<bool> SignOutAsync(Context context, CancellationToken ct)
    {
        // A disabled link may prevent *network* operations, never a local wipe.
        await Browser.CancelPendingAsync();
        var profile = VerifyLocalInstallation(context);
        return await Lifetime.SignOutAsync(profile, OpenStore(context, profile),
            (pending, token) => OpenAsync(context, token, pending), ct);
    }

    private static AndroidKeystoreRefreshTokenStore OpenStore(Context context, PilotIdentityConfiguration profile) =>
        new(context.ApplicationContext ?? throw new SessionException("pilot_context_missing"),
            profile.Issuer, profile.ClientId);

    private static readonly PilotBrowserLogin Browser = new(TimeProvider.System);

    internal static Task BeginAsync(Activity activity, CancellationToken ct) =>
        Browser.BeginAsync(token => OpenAsync(activity, token), url =>
        {
            if (activity.IsFinishing || activity.IsDestroyed) throw new SessionException("pilot_activity_closed");
            activity.StartActivity(new Intent(Intent.ActionView, global::Android.Net.Uri.Parse(url.AbsoluteUri)));
        }, ct);

    internal static async Task<bool> ReturnAsync(Context context, Intent? intent, CancellationToken ct)
    {
        if (intent?.Action != Intent.ActionView) return false;
        PilotIdentityConfiguration? verified = null;
        AndroidKeystoreRefreshTokenStore? store = null;
        var session = await Browser.CompleteAsync(intent.DataString, () =>
        {
            verified = VerifyInstallation(context);
            store = OpenStore(context, verified);
            return verified;
        }, ct);
        if (session is null || verified is null || store is null) return false;
        Lifetime.AcceptReturn(new(session, verified), store, () => VerifyInstallation(context));
        return true;
    }

    internal static Task<PilotBrowserLogin.CancelResult> CancelPendingAsync() => Browser.CancelPendingAsync();

    private static PilotIdentityConfiguration VerifyInstallation(Context context)
    {
        var profile = VerifyLocalInstallation(context);
        var owner = context.ApplicationContext ?? throw new SessionException("pilot_context_missing");
        if (!OperatingSystem.IsAndroidVersionAtLeast(31)) throw new SessionException("pilot_installation_not_trusted");
        // Neither manually chosen links nor a configured .ts.net URL alone establish app ownership.
        var domain = owner.GetSystemService(Java.Lang.Class.FromType(typeof(DomainVerificationManager))) as DomainVerificationManager;
        var state = domain?.GetDomainVerificationUserState(Package);
        if (state is not { IsLinkHandlingAllowed: true } ||
            !state.HostToStateMap.TryGetValue(profile.Callback.IdnHost, out var hostState) ||
            hostState?.IntValue() != 2) // Android DOMAIN_STATE_VERIFIED; not DOMAIN_STATE_SELECTED
            throw new SessionException("pilot_app_link_not_verified");

        return profile;
    }

    private static PilotIdentityConfiguration VerifyLocalInstallation(Context context)
    {
        var owner = context.ApplicationContext ?? throw new SessionException("pilot_context_missing");
        if (!OperatingSystem.IsAndroidVersionAtLeast(31) || owner.PackageName != Package ||
            owner.ApplicationInfo is not { } info || (info.Flags & ApplicationInfoFlags.Debuggable) != 0)
            throw new SessionException("pilot_installation_not_trusted");

        var attributes = typeof(PilotAccountSession).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .ToDictionary(a => a.Key, a => a.Value);
        var profile = PilotIdentityConfiguration.Parse(attributes.GetValueOrDefault("EcoPilotIssuer"),
            attributes.GetValueOrDefault("EcoPilotClient"), attributes.GetValueOrDefault("EcoPilotSigningSha256"));

        if (attributes.GetValueOrDefault("EcoPilotAppLinkHost") != profile.Callback.IdnHost)
            throw new SessionException("pilot_app_link_host_mismatch");

        using var packageInfo = owner.PackageManager?.GetPackageInfo(Package, PackageInfoFlags.SigningCertificates);
        var signers = packageInfo?.SigningInfo?.GetApkContentsSigners();
        if (signers is not { Length: 1 } ||
            Convert.ToHexString(SHA256.HashData(signers[0].ToByteArray()!)) != profile.CertificateSha256)
            throw new SessionException("pilot_signing_not_verified");

        return profile;
    }

    private static async Task<PilotBrowserLogin.Binding> OpenAsync(Context context, CancellationToken ct,
        IRefreshTokenStore? revocationStore = null)
    {
        var owner = context.ApplicationContext ?? throw new SessionException("pilot_context_missing");
        var profile = VerifyInstallation(owner);
        var discovery = await OidcDiscovery.FetchAsync(Http, profile.Issuer, ct);
        var endpoints = discovery.ToEndpoints(profile.ClientId, profile.Callback, "openid");
        if (new[] { endpoints.Authorization, endpoints.Token, endpoints.Revocation, discovery.JwksUri }
            .Any(endpoint => !profile.IsSameOrigin(endpoint)))
            throw new SessionException("pilot_issuer_endpoint_not_trusted");
        if (VerifyInstallation(owner) != profile) throw new SessionException("pilot_installation_changed");
        return new(new AccountSession(Http, endpoints,
            revocationStore ?? OpenStore(owner, profile)), profile);
    }
}
#endif
