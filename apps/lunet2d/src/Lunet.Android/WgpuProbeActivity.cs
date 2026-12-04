#if LUNET_EMULATOR
using System.Runtime.InteropServices;
using Android.App;
using Android.Content.PM;
using Android.OS;
using Android.Views;

namespace Lunet.Android;

/// <summary>Exercises the native Vulkan path on a real Android SurfaceView in the emulator build.</summary>
[Activity(Name = "io.lunet.studio.WgpuProbeActivity", Exported = true, Process = ":wgpu_probe",
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.ScreenLayout |
        ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public sealed class WgpuProbeActivity : Activity, ISurfaceHolderCallback
{
    private const string Tag = "LunetWgpu";

    private sealed class Session(nint window)
    {
        public readonly nint Window = window;
        public nint Probe;
        public bool Failed;
        public Task Work = Task.CompletedTask;
    }

    private Session? _session;
    private SurfaceView? _view;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        _view = new SurfaceView(this);
        _view.Holder!.AddCallback(this);
        SetContentView(_view);
    }

    public void SurfaceCreated(ISurfaceHolder holder)
    {
        var surface = holder.Surface;
        if (surface is null || !surface.IsValid) return;
#pragma warning disable CS0618 // Call on the callback thread with its own JNI environment.
        nint window = WindowFromSurface(global::Android.Runtime.JNIEnv.Handle, surface.Handle);
#pragma warning restore CS0618
        GC.KeepAlive(surface);
        if (window == 0)
        {
            global::Android.Util.Log.Error(Tag, "probe_failed=ANativeWindow");
            return;
        }
        _session = new Session(window);
    }

    public void SurfaceChanged(ISurfaceHolder holder, global::Android.Graphics.Format format, int width, int height)
    {
        if (_session is not { } session || width <= 0 || height <= 0) return;
        session.Work = session.Work.ContinueWith(_ =>
        {
            if (session.Failed) return;
            try
            {
                if (session.Probe == 0) session.Probe = Open(session.Window);
                session.Failed = session.Probe == 0 || Present(session.Probe, (uint)width, (uint)height) != 0;
            }
            catch (Exception error)
            {
                global::Android.Util.Log.Error(Tag, error.ToString());
                session.Failed = true;
            }

            if (session.Failed) global::Android.Util.Log.Error(Tag, "probe_failed=Vulkan");
        }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }

    public void SurfaceDestroyed(ISurfaceHolder holder)
    {
        if (_session is not { } session) return;
        _session = null;
        var teardown = session.Work.ContinueWith(_ =>
        {
            try
            {
                if (session.Probe != 0) Close(session.Probe);
            }
            finally { ReleaseWindow(session.Window); }
        }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);

        // Android requires the drawing thread to leave the surface before this callback returns.
        // A hung driver can only terminate the isolated test process.
        if (!teardown.Wait(TimeSpan.FromSeconds(6)))
        {
            global::Android.Util.Log.Error(Tag, "probe_failed=surface_teardown_timeout");
            Process.KillProcess(Process.MyPid());
        }
        global::Android.Util.Log.Info(Tag, "surface_destroyed");
    }

    [DllImport("android", EntryPoint = "ANativeWindow_fromSurface")]
    private static extern nint WindowFromSurface(nint env, nint surface);
    [DllImport("android", EntryPoint = "ANativeWindow_release")]
    private static extern void ReleaseWindow(nint window);

    [DllImport("lunet_wgpu_probe", EntryPoint = "lunet_wgpu_probe_open")]
    private static extern nint Open(nint window);
    [DllImport("lunet_wgpu_probe", EntryPoint = "lunet_wgpu_probe_present")]
    private static extern int Present(nint session, uint width, uint height);
    [DllImport("lunet_wgpu_probe", EntryPoint = "lunet_wgpu_probe_close")]
    private static extern void Close(nint session);
}
#endif
