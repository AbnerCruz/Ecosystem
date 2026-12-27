using System.Reflection;
using System.Security.Cryptography;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Content.PM.Verify.Domain;
using Android.OS;
using Ecosystem.Identity.Client;
using Urbe.Client;

namespace Urbe.AndroidHost;

// Private Release only. Never use data from an incoming intent to choose an issuer, app or session.
internal sealed class AndroidNumaLogin
{
    private static AndroidNumaLogin? _active;
    // Pin only the reviewed instance in the approved account-edition source.
    // No intent, configuration from the network or arbitrary build flag can opt in.
    private static string? ReviewedMessagesInstance => null;
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        { Timeout = TimeSpan.FromSeconds(12) };
    private readonly Context _app;
    private readonly Func<Activity?> _foreground;
    private readonly string _package, _fingerprint;
    private readonly Uri _issuer, _callback;
    private readonly AndroidRefreshStore _store;
    private sealed record BrowserVisit(string State, bool Messages, TaskCompletionSource<Uri> Completion);
    private BrowserVisit? _pending;

    internal static void Register(Context context, Func<Activity?> foreground,
        Func<string, NumaTableGrant?>? grant = null,
        Func<string, string, CancellationToken, ValueTask<NumaTableBinding?>>? confirm = null,
        NumaMessagesRegistration? messages = null)
    {
        if (_active != null || !OperatingSystem.IsAndroidVersionAtLeast(31)) return;
        try { _active = new(context.ApplicationContext!, foreground, grant, confirm, messages); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Incomplete or untrusted private profile. The device's local files remain available.
        }
    }

    private AndroidNumaLogin(Context context, Func<Activity?> foreground,
        Func<string, NumaTableGrant?>? grant,
        Func<string, string, CancellationToken, ValueTask<NumaTableBinding?>>? confirm, NumaMessagesRegistration? messages)
    {
        var profile = typeof(AndroidNumaLogin).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .ToDictionary(item => item.Key, item => item.Value);
        string Field(string key) => profile.GetValueOrDefault("Numa" + key) is { Length: > 0 } value
            ? value : throw new SessionException("missing_numa_profile");
        _app = context;
        _foreground = foreground;
        _package = Field("Package");
        _fingerprint = Field("SigningSha256");
        _issuer = new Uri(Field("Issuer"), UriKind.Absolute);
        _callback = new Uri("https://" + Field("AppLinkHost") + Field("CallbackPath"), UriKind.Absolute);
        if (_callback.IdnHost != Field("AppLinkHost") || _callback.AbsolutePath != Field("CallbackPath") ||
            !_callback.IsDefaultPort || _package != context.PackageName ||
            _package is "app.urbe.nativepreview" or "app.urbe.csharp" ||
            profile.ContainsKey("NumaIdentityRelease") &&
            _issuer.GetLeftPart(UriPartial.Authority) != _callback.GetLeftPart(UriPartial.Authority))
            throw new SessionException("invalid_numa_registration");
        VerifyPackage();
        var client = Field("Client");
        _store = new AndroidRefreshStore(context, _issuer, client);
        // Discovery is pinned independently of login and cannot be supplied by the return intent.
        NumaSyncDiscovery? discovery = null;
        if (profile.ContainsKey("NumaSyncOrigin") || profile.ContainsKey("NumaSyncInstance"))
            discovery = new(new Uri(Field("SyncOrigin"), UriKind.Absolute), Field("SyncInstance"),
                context.NoBackupFilesDir?.AbsolutePath ?? throw new SessionException("numa_storage_unavailable"));
        NumaMessagesProfile? dedicated = null;
        if (profile.ContainsKey("NumaIdentityRelease") && ReviewedMessagesInstance is { } instance)
        {
            if (discovery == null || _issuer.AbsoluteUri != "https://conta.abicruz.com.br/realms/eco")
                throw new SessionException("invalid_messages_host");
            dedicated = new(instance, new AndroidRefreshStore(context, _issuer, NumaMessagesProfile.Client));
        }
        MainView.DeviceLogin = new NumaDeviceLogin(Http, _issuer, client, Field("Audience"), _callback,
            _store, OpenBrowserAsync, () => _store.MayStartBrowser, VerifyPackage, grant, confirm, discovery, messages, dedicated);
    }

    // A stored, app-bound refresh uses the signed package and the pinned issuer only.
    // Domain verification guards each actual browser launch and return, including after a restart.
    private void VerifyPackage()
    {
        try { VerifyLocalPackage(); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        { throw new SessionException("numa_untrusted_installation"); }
    }

    private void VerifyLocalPackage()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(31) || _app.ApplicationInfo is not { } info ||
            (info.Flags & ApplicationInfoFlags.Debuggable) != 0)
            throw new SessionException("numa_untrusted_installation");
        using var package = _app.PackageManager?.GetPackageInfo(_package, PackageInfoFlags.SigningCertificates);
        var signers = package?.SigningInfo?.GetApkContentsSigners();
        if (signers is not { Length: 1 } || signers[0].ToByteArray() is not { Length: > 0 } bytes ||
            Convert.ToHexString(SHA256.HashData(bytes)) != _fingerprint)
            throw new SessionException("numa_signer_mismatch");
    }

    private void VerifyBrowserLink()
    {
        try
        {
            VerifyPackage();
            if (OperatingSystem.IsAndroidVersionAtLeast(31) &&
                _app.GetSystemService(Java.Lang.Class.FromType(typeof(DomainVerificationManager))) is DomainVerificationManager links &&
                links.GetDomainVerificationUserState(_package) is { IsLinkHandlingAllowed: true } state &&
                state.HostToStateMap.TryGetValue(_callback.IdnHost, out var domain) &&
                domain?.IntValue() == 2) return; // DOMAIN_STATE_VERIFIED. A manual selection is insufficient.
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { }
        throw new SessionException("numa_link_not_verified");
    }

    private async Task<Uri> OpenBrowserAsync(Uri target, CancellationToken ct)
    {
        VerifyBrowserLink();
        if (_foreground() is not { IsFinishing: false, IsDestroyed: false } activity ||
            target.GetLeftPart(UriPartial.Authority) != _issuer.GetLeftPart(UriPartial.Authority))
            throw new SessionException("numa_browser_unavailable");
        var uri = Android.Net.Uri.Parse(target.AbsoluteUri);
        if (uri?.GetQueryParameter("state") is not { Length: > 0 } state)
            throw new SessionException("invalid_browser_request");
        var pending = new BrowserVisit(state, uri.GetQueryParameter("client_id") == NumaMessagesProfile.Client,
            new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously));
        if (Interlocked.CompareExchange(ref _pending, pending, null) != null)
            throw new SessionException("numa_login_in_progress");
        try
        {
            ct.ThrowIfCancellationRequested();
            _store.RememberBrowserVisit();
            try { activity.StartActivity(new Intent(Intent.ActionView, Android.Net.Uri.Parse(target.AbsoluteUri))); }
            catch (Java.Lang.RuntimeException) { throw new SessionException("numa_browser_unavailable"); }
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(3));
            var callback = await pending.Completion.Task.WaitAsync(timeout.Token);
            VerifyBrowserLink();
            return callback;
        }
        finally { Interlocked.CompareExchange(ref _pending, null, pending); }
    }

    internal static bool Receive(Intent? intent)
    {
        if (_active is not { } owner || Volatile.Read(ref owner._pending) is not { } pending ||
            intent?.Action != Intent.ActionView || intent.DataString is not { } address ||
            !address.StartsWith(owner._callback.AbsoluteUri + "?", StringComparison.Ordinal) ||
            !Uri.TryCreate(address, UriKind.Absolute, out var result) || result.Fragment.Length != 0 ||
            intent.Data is not { IsHierarchical: true } data ||
            data.GetQueryParameters("state")?.Count != 1 || data.GetQueryParameter("state") != pending.State ||
            data.GetQueryParameters("iss")?.Count > 1 ||
            data.GetQueryParameter("iss") is { } issuer && issuer != owner._issuer.AbsoluteUri)
            return false;
        owner.VerifyBrowserLink();
        // A silent SSO refusal returns to the menu, never a second password prompt.
        if (pending.Messages && data.GetQueryParameters("code")?.Count == 0 &&
            data.GetQueryParameters("error")?.Count == 1 && data.GetQueryParameter("iss") == owner._issuer.AbsoluteUri)
            return pending.Completion.TrySetException(new SessionException("messages_sso_unavailable"));
        // The SDK also checks state and exchanges the code using the original verifier.
        return data.GetQueryParameters("code")?.Count == 1 && data.GetQueryParameters("error")?.Count == 0 &&
            pending.Completion.TrySetResult(result);
    }
}

[Activity(Name = "urbe.androidhost.NumaReturnActivity", Exported = true, NoHistory = true, ExcludeFromRecents = true)]
public sealed class NumaReturnActivity : Activity
{
    protected override void OnCreate(Bundle? state)
    {
        base.OnCreate(state);
        try
        {
            if (AndroidNumaLogin.Receive(Intent) && PackageManager?.GetLaunchIntentForPackage(PackageName!) is { } launch)
                StartActivity(launch.AddFlags(ActivityFlags.ClearTop | ActivityFlags.SingleTop));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { }
        finally { Finish(); }
    }
}
