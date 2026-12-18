#if HUB_IDENTITY_PILOT
using System.Reflection;
using System.Security.Cryptography;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Content.PM.Verify.Domain;
using Ecosystem.Identity.Client;

namespace HubApp;

// Dormant until a verified Android App Link entry point is explicitly connected.
internal static class PilotAccountSession
{
    internal const string Package = "io.ecosystem.hub.pilot";
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(12) };

    private static readonly PilotBrowserLogin Browser = new(TimeProvider.System);

    internal static Task BeginAsync(Activity activity, CancellationToken ct) =>
        Browser.BeginAsync(token => OpenAsync(activity, token), url =>
        {
            if (activity.IsFinishing || activity.IsDestroyed) throw new SessionException("pilot_activity_closed");
            activity.StartActivity(new Intent(Intent.ActionView, global::Android.Net.Uri.Parse(url.AbsoluteUri)));
        }, ct);

    internal static Task<AccountSession?> ReturnAsync(Context context, Intent? intent, CancellationToken ct) =>
        intent is not null && intent.Action == Intent.ActionView
            ? Browser.CompleteAsync(intent.DataString, () => VerifyInstallation(context), ct)
            : Task.FromResult<AccountSession?>(null);

    internal static Task CancelPendingAsync() => Browser.CancelPendingAsync();

    private static PilotIdentityConfiguration VerifyInstallation(Context context)
    {
        var owner = context.ApplicationContext ?? throw new SessionException("pilot_context_missing");
        if (!OperatingSystem.IsAndroidVersionAtLeast(31) || owner.PackageName != Package ||
            owner.ApplicationInfo is not { } info || (info.Flags & ApplicationInfoFlags.Debuggable) != 0)
            throw new SessionException("pilot_installation_not_trusted");

        var attributes = typeof(PilotAccountSession).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .ToDictionary(a => a.Key, a => a.Value);
        var profile = PilotIdentityConfiguration.Parse(attributes.GetValueOrDefault("EcoPilotIssuer"),
            attributes.GetValueOrDefault("EcoPilotClient"), attributes.GetValueOrDefault("EcoPilotSigningSha256"));

        // Neither manually chosen links nor a configured .ts.net URL alone establish app ownership.
        var domain = owner.GetSystemService(Java.Lang.Class.FromType(typeof(DomainVerificationManager))) as DomainVerificationManager;
        var state = domain?.GetDomainVerificationUserState(Package);
        if (state is not { IsLinkHandlingAllowed: true } ||
            !state.HostToStateMap.TryGetValue(profile.Callback.IdnHost, out var hostState) ||
            hostState?.IntValue() != 2) // Android DOMAIN_STATE_VERIFIED; not DOMAIN_STATE_SELECTED
            throw new SessionException("pilot_app_link_not_verified");

        using var packageInfo = owner.PackageManager?.GetPackageInfo(Package, PackageInfoFlags.SigningCertificates);
        var signers = packageInfo?.SigningInfo?.GetApkContentsSigners();
        if (signers is not { Length: 1 } ||
            Convert.ToHexString(SHA256.HashData(signers[0].ToByteArray()!)) != profile.CertificateSha256)
            throw new SessionException("pilot_signing_not_verified");

        return profile;
    }

    private static async Task<PilotBrowserLogin.Binding> OpenAsync(Context context, CancellationToken ct)
    {
        var owner = context.ApplicationContext ?? throw new SessionException("pilot_context_missing");
        var profile = VerifyInstallation(owner);
        var discovery = await OidcDiscovery.FetchAsync(Http, profile.Issuer, ct);
        var endpoints = discovery.ToEndpoints(profile.ClientId, profile.Callback, "openid");
        if (new[] { endpoints.Authorization, endpoints.Token, endpoints.Revocation, discovery.JwksUri }
            .Any(endpoint => !profile.IsSameOrigin(endpoint)))
            throw new SessionException("pilot_issuer_endpoint_not_trusted");
        return new(new AccountSession(Http, endpoints,
            new AndroidKeystoreRefreshTokenStore(owner, profile.Issuer, profile.ClientId)), profile);
    }
}
#endif
