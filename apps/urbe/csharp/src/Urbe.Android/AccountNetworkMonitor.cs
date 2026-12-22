#if URBE_P25_NETWORK_CHECK || NUMA_IDENTITY_PILOT
using Android.Content;
using Android.Content.PM;
using Android.Net;
using Urbe.Client;

namespace Urbe.AndroidHost;

// Availability says nothing about reachability of the Sync service.
internal sealed class AccountNetworkMonitor : ConnectivityManager.NetworkCallback
{
    private ConnectivityManager? _manager;
    private readonly object _events = new();
    private MainView? _view;

    internal static AccountNetworkMonitor? Start(Context context, MainView? view)
    {
        if (view is null || !OperatingSystem.IsAndroidVersionAtLeast(24) ||
            context.CheckSelfPermission(Android.Manifest.Permission.AccessNetworkState) != Permission.Granted ||
            context.GetSystemService(Context.ConnectivityService) is not ConnectivityManager manager) return null;

        var callback = new AccountNetworkMonitor { _manager = manager, _view = view };
        try
        {
            // A successful registration delivers OnAvailable for an existing default network.
            // If none exists, do not start a retry loop just to discover that we are offline.
            view.NotifyTableNetworkLost();
            manager.RegisterDefaultNetworkCallback(callback);
            return callback;
        }
        catch (Java.Lang.RuntimeException)
        {
            // An unavailable system observer must not prevent opening the vault or manual sync.
            callback.Stop();
            return null;
        }
    }

    // The bound subscriber posts to the UI dispatcher and rechecks the original lease there.
    public override void OnAvailable(Network network)
    {
        lock (_events) _view?.NotifyTableNetworkAvailable();
    }

    public override void OnLost(Network network)
    {
        lock (_events) _view?.NotifyTableNetworkLost();
    }

    internal void Stop()
    {
        lock (_events)
        {
            _view?.StopTableNetworkObservation();
            _view = null;
        }
        if (Interlocked.Exchange(ref _manager, null) is not { } manager) return;
        try { manager.UnregisterNetworkCallback(this); }
        catch (Java.Lang.RuntimeException) { /* a late callback is already inert */ }
    }
}
#endif
