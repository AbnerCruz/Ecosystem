#if HUB_IDENTITY_LAB
using Android.App;
using Android.Content;
using Android.OS;
using Android.Widget;
using Ecosystem.Identity.Client;

namespace HubApp;

// Never compiled into the normal Hub. Disposable emulator + adb reverse, no token storage on disk.
internal static class HubIdentityLab
{
    internal const string Scheme = "io.ecosystem.hub.lab";
    private static readonly Uri Issuer = new("http://127.0.0.1:17610/realms/eco-lab");
    private static readonly Uri Callback = new(Scheme + "://auth/callback");
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(8) };
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static AccountSession? _session;
    private static (AuthorizationRequest Request, DateTimeOffset Until)? _pending;
    internal static string Status { get; private set; } = "Conta de laboratório: desconectada";
    internal static event Action? Changed;

    internal static async Task<Uri> BeginAsync()
    {
        await Gate.WaitAsync();
        try
        {
            if (_session?.State == SessionState.SignedIn) throw new InvalidOperationException();
            _pending = null;
            var d = await OidcDiscovery.FetchAsync(Http, Issuer, CancellationToken.None);
            var endpoints = d.ToEndpoints("hub-lab", Callback, "openid");
            foreach (var url in new[] { endpoints.Authorization, endpoints.Token, endpoints.Revocation })
                if (url.GetLeftPart(UriPartial.Authority) != Issuer.GetLeftPart(UriPartial.Authority))
                    throw new InvalidOperationException();
            _session = new AccountSession(Http, endpoints, new MemoryRefreshTokenStore());
            var request = _session.BeginLogin();
            _pending = (request, DateTimeOffset.UtcNow.AddMinutes(3));
            Show("Conta de laboratório: aguardando navegador");
            return request.Url;
        }
        finally { Gate.Release(); }
    }

    internal static async Task CompleteAsync(string? address)
    {
        await Gate.WaitAsync();
        try
        {
            // An unrelated exported intent should not terminate a legitimate pending login.
            if (_pending is not { } pending || !Uri.TryCreate(address, UriKind.Absolute, out var callback) ||
                callback.GetLeftPart(UriPartial.Path) != Callback.ToString() ||
                callback.Fragment.Length != 0 || callback.UserInfo.Length != 0 ||
                pending.Until <= DateTimeOffset.UtcNow || _session is null)
                return;
            try
            {
                await _session.CompleteLoginAsync(pending.Request, callback, CancellationToken.None);
                _pending = null;
                Show("Conta de laboratório: conectada nesta sessão");
            }
            catch (SessionException ex) when (ex.Code == "state_mismatch") { }
            catch (Exception)
            {
                _pending = null;
                _session = null;
                Show("Conta de laboratório: retomada não confirmada");
            }
        }
        finally { Gate.Release(); }
    }

    internal static async Task SignOutAsync()
    {
        await Gate.WaitAsync();
        try
        {
            var session = _session;
            _pending = null;
            _session = null;
            try
            {
                if (session is not null) await session.SignOutAsync(CancellationToken.None);
                Show("Conta de laboratório: desconectada neste app");
            }
            catch (Exception) { Show("Sessão local encerrada; revogação remota não confirmada"); }
        }
        finally { Gate.Release(); }
    }

    internal static void Show(string status)
    {
        Status = status;
        Changed?.Invoke();
    }
}

[Activity(Exported = true, NoHistory = true)]
[IntentFilter(new[] { Intent.ActionView }, Categories = new[] { Intent.CategoryDefault, Intent.CategoryBrowsable },
    DataScheme = HubIdentityLab.Scheme, DataHost = "auth", DataPath = "/callback")]
public sealed class HubIdentityLabCallback : Activity
{
    protected override async void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        try { await HubIdentityLab.CompleteAsync(Intent?.DataString); }
        finally { Finish(); }
    }
}

public sealed partial class MainActivity
{
    private TextView? _identityLabStatus;

    private void AddIdentityLabControls(LinearLayout content)
    {
        _identityLabStatus = new TextView(this);
        var signIn = new Button(this) { Text = "Conectar conta (laboratório)" };
        signIn.Click += async (_, _) =>
        {
            signIn.Enabled = false;
            try
            {
                var address = await HubIdentityLab.BeginAsync();
                if (!_destroyed) StartActivity(new Intent(Intent.ActionView, global::Android.Net.Uri.Parse(address.AbsoluteUri)));
            }
            catch (Exception)
            {
                HubIdentityLab.Show("Não foi possível abrir o login de laboratório");
            }
            finally { if (!_destroyed) signIn.Enabled = true; }
        };
        var signOut = new Button(this) { Text = "Encerrar sessão de laboratório" };
        signOut.Click += async (_, _) => await HubIdentityLab.SignOutAsync();
        content.AddView(_identityLabStatus);
        content.AddView(signIn);
        content.AddView(signOut);
        AddKeystoreDiagnostic(content);
        HubIdentityLab.Changed += RenderIdentityLabStatus;
        RenderIdentityLabStatus();
    }

    private void RenderIdentityLabStatus() => RunOnUiThread(() =>
    {
        if (!_destroyed && _identityLabStatus is not null)
            _identityLabStatus.Text = HubIdentityLab.Status;
    });
}
#endif
