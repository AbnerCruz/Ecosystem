using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Net;
using Urbe.Client;

[assembly: UsesPermission(Android.Manifest.Permission.AccessNetworkState)]

namespace Urbe.AndroidHost;

// Debug verification only. Availability says nothing about reachability of the Sync service.
internal sealed class TableNetworkCheck : ConnectivityManager.NetworkCallback
{
    private ConnectivityManager? _manager;
    private Action? _notify;

    internal static TableNetworkCheck? Start(Context context, MainView? view)
    {
        if (view is null || !OperatingSystem.IsAndroidVersionAtLeast(24) ||
            context.CheckSelfPermission(Android.Manifest.Permission.AccessNetworkState) != Permission.Granted ||
            context.GetSystemService(Context.ConnectivityService) is not ConnectivityManager manager) return null;

        var callback = new TableNetworkCheck { _manager = manager, _notify = view.NotifyTableNetworkAvailable };
        try
        {
            manager.RegisterDefaultNetworkCallback(callback);
            return callback;
        }
        catch (Java.Lang.RuntimeException)
        {
            // An unavailable system observer must not prevent opening the vault or manual sync.
            callback._notify = null;
            return null;
        }
    }

    // The bound subscriber posts to the UI dispatcher and rechecks the original lease there.
    public override void OnAvailable(Network network) => Volatile.Read(ref _notify)?.Invoke();

    internal void Stop()
    {
        Interlocked.Exchange(ref _notify, null);
        if (Interlocked.Exchange(ref _manager, null) is not { } manager) return;
        try { manager.UnregisterNetworkCallback(this); }
        catch (Java.Lang.RuntimeException) { /* a late callback is already inert */ }
    }
}
