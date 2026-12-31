using System.Security.Cryptography;
using Android.Content;
using Android.Content.PM;
using Android.Content.PM.Verify.Domain;
using Avalonia.Threading;
using Ecosystem.Identity.Client;
using Mai.Client;

namespace Mai.AndroidHost;

internal sealed record Installation(string Package, string CertificateSha256, string Instance,
    ManagementHost? Management = null, FinalReplyFactory? FinalReplies = null, bool MaiReplies = false);

internal static class DeviceAccount
{
    // Source review only. No intent, environment variable or network response can enroll this app.
#if MAI_ACCOUNT_EDITION
    private const string? AccountPackage = "com.abicruz.mai";
#else
    private static string? AccountPackage => null;
#endif
    internal const bool LinkEnabled = false;
    private static Installation? Reviewed => null;
    private sealed record Visit(string State, TaskCompletionSource<Uri> Result);
    private static Visit? _pending;

    internal static Installation? VerifiedProfile(global::Android.Content.Context context)
    {
        try
        {
            if (Reviewed is not { } profile || !LinkEnabled || profile.Package != AccountPackage || profile.Package != context.PackageName ||
                context.ApplicationInfo is not { } info || (info.Flags & ApplicationInfoFlags.Debuggable) != 0)
                return null;
            using var apk = context.PackageManager?.GetPackageInfo(profile.Package, PackageInfoFlags.SigningCertificates);
            var signers = apk?.SigningInfo?.GetApkContentsSigners();
            return signers is { Length: 1 } && signers[0].ToByteArray() is { Length: > 0 } bytes &&
                Convert.ToHexString(SHA256.HashData(bytes)) == profile.CertificateSha256 ? profile : null;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return null; }
    }

    private static void RequireLink(global::Android.Content.Context context)
    {
        if (VerifiedProfile(context) is { } profile &&
            context.GetSystemService(Java.Lang.Class.FromType(typeof(DomainVerificationManager))) is DomainVerificationManager links &&
            links.GetDomainVerificationUserState(profile.Package) is { IsLinkHandlingAllowed: true } state &&
            state.HostToStateMap.TryGetValue(MaiProfile.Host, out var value) && value?.IntValue() == 2)
            return; // DOMAIN_STATE_VERIFIED, not a user selection.
        throw new SessionException("mai_link_not_verified");
    }

    // Parse the original string, before URI normalization. Reject duplicate or encoded names,
    // alternate ports, fragments, path traversal and responses for another browser visit.
    private static Dictionary<string, string>? Query(string? address, string endpoint)
    {
        if (address is not { Length: <= 8192 } || !address.StartsWith(endpoint + "?", StringComparison.Ordinal) ||
            address.Contains('#') || address.Any(char.IsControl)) return null;
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in address[(endpoint.Length + 1)..].Split('&'))
        {
            var i = pair.IndexOf('=');
            if (i <= 0 || !pair[..i].All(c => char.IsAsciiLetterOrDigit(c) || c == '_') ||
                !result.TryAdd(pair[..i], Uri.UnescapeDataString(pair[(i + 1)..].Replace('+', ' ')))) return null;
        }
        return result;
    }

    internal static async Task<Uri> OpenBrowserAsync(Uri target, CancellationToken ct)
    {
        var query = Query(target.OriginalString, MaiProfile.Issuer + "/protocol/openid-connect/auth");
        if (query is null || query.GetValueOrDefault("client_id") != MaiProfile.Client ||
            query.GetValueOrDefault("redirect_uri") != MaiProfile.Callback ||
            query.GetValueOrDefault("response_type") != "code" || query.GetValueOrDefault("scope") != "openid" ||
            query.GetValueOrDefault("code_challenge_method") != "S256" ||
            query.GetValueOrDefault("code_challenge") is not { Length: 43 } ||
            query.GetValueOrDefault("state") is not { Length: > 0 } state)
            throw new SessionException("mai_invalid_request");

        var visit = new Visit(state, new(TaskCreationOptions.RunContinuationsAsynchronously));
        if (Interlocked.CompareExchange(ref _pending, visit, null) != null)
            throw new SessionException("mai_login_in_progress");
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(3));
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                timeout.Token.ThrowIfCancellationRequested();
                if (MainActivity.Foreground is not { IsFinishing: false, IsDestroyed: false } activity)
                    throw new SessionException("mai_browser_unavailable");
                RequireLink(activity);
                try
                {
                    using var intent = new Intent(Intent.ActionView, Android.Net.Uri.Parse(target.AbsoluteUri));
                    activity.StartActivity(intent.AddCategory(Intent.CategoryBrowsable));
                }
                catch (Java.Lang.RuntimeException) { throw new SessionException("mai_browser_unavailable"); }
            });
            return await visit.Result.Task.WaitAsync(timeout.Token);
        }
        finally { Interlocked.CompareExchange(ref _pending, null, visit); }
    }

    // Back from the browser can return without a callback. Only the pending
    // browser wait is cancelled. Never interrupt a token exchange or refresh.
    internal static bool CancelVisit()=>Volatile.Read(ref _pending)?.Result.TrySetCanceled()==true;

    internal static bool Receive(global::Android.Content.Context context, Intent? intent)
    {
        if (Volatile.Read(ref _pending) is not { } visit || intent?.Action != Intent.ActionView ||
            intent.DataString is not { } address || Query(address, MaiProfile.Callback) is not { } query ||
            query.GetValueOrDefault("state") != visit.State || query.GetValueOrDefault("iss") != MaiProfile.Issuer ||
            !Uri.TryCreate(address, UriKind.Absolute, out var result)) return false;
        RequireLink(context);
        if (query.ContainsKey("error") && !query.ContainsKey("code"))
            return visit.Result.TrySetException(new SessionException("mai_login_refused"));
        return !query.ContainsKey("error") && query.GetValueOrDefault("code") is { Length: > 0 }
            && visit.Result.TrySetResult(result);
    }
}
