using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Runtime;
using Android.Views;
using Avalonia.Android;
using Ecosystem.Identity.Client;
using Mai.Client;

namespace Mai.AndroidHost;

[Application]
public sealed class MaiApplication : AvaloniaAndroidApplication<MaiApp>
{
    public MaiApplication(IntPtr reference, JniHandleOwnership transfer) : base(reference, transfer)
    {
        MaiApp.CreateView = () =>
        {
            var context = Application.Context;
            var profile = DeviceAccount.VerifiedProfile(context);
            if (profile is null)
                return new MainView(null, new MemoryRefreshTokenStore(), (_, _) =>
                    Task.FromException<Uri>(new SessionException("mai_unavailable")));

            return new MainView(profile.Instance, () => new AndroidRefreshStore(context, profile),
                DeviceAccount.OpenBrowserAsync)
            {
                Management = ManagementHost.Select(profile.Instance, profile.Management),
                FinalReplies = profile.FinalReplies,
                MaiReplies = profile.MaiReplies
            };
        };
    }
}

[Activity(MainLauncher = true, Exported = true, LaunchMode = LaunchMode.SingleTask,
    Theme = "@style/Theme.AppCompat.NoActionBar", WindowSoftInputMode = SoftInput.AdjustResize,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode |
        ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Keyboard |
        ConfigChanges.KeyboardHidden | ConfigChanges.Density)]
public sealed class MainActivity : AvaloniaMainActivity
{
    internal static MainActivity? Foreground { get; private set; }

    protected override void OnCreate(Bundle? state)
    {
        Window?.AddFlags(WindowManagerFlags.Secure);
        base.OnCreate(state);
        BackRequested += (_, e) => { if (DeviceAccount.CancelVisit() || MaiApp.ActiveView?.Back() == true) e.Handled = true; };
    }

    protected override void OnResume()
    {
        base.OnResume();
        Foreground = this;
        MaiApp.ActiveView?.SetActive(true);
    }

    protected override void OnPause()
    {
        if (ReferenceEquals(Foreground, this))
        {
            Foreground = null;
            MaiApp.ActiveView?.SetActive(false);
        }
        base.OnPause();
    }
}

// Disabled in the preview. A reviewed production profile also needs a verified
// Digital Asset Link for the exact package and certificate.
[Activity(Exported = true, Enabled = DeviceAccount.LinkEnabled, NoHistory = true, ExcludeFromRecents = true)]
[IntentFilter(new[] { Intent.ActionView }, Categories = new[] { Intent.CategoryDefault, Intent.CategoryBrowsable },
    DataScheme = "https", DataHost = MaiProfile.Host, DataPath = "/mai/account/callback", AutoVerify = true)]
public sealed class AccountReturnActivity : Activity
{
    protected override void OnCreate(Bundle? state)
    {
        Window?.AddFlags(WindowManagerFlags.Secure);
        base.OnCreate(state);
        try
        {
            if (DeviceAccount.Receive(this, Intent))
                StartActivity(new Intent(this, typeof(MainActivity)).AddFlags(ActivityFlags.ClearTop | ActivityFlags.SingleTop));
        }
        catch (Exception e) when (e is not OutOfMemoryException) { /* Never log the return URI. */ }
        finally { Finish(); }
    }
}
