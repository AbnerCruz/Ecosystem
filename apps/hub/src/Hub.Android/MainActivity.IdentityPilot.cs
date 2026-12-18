#if HUB_IDENTITY_PILOT
using Android.App;
using Android.Content;
using Android.OS;
using Android.Widget;

namespace HubApp;

internal static class PilotIdentityUi
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    internal static event Action? Changed;
    internal static string? Message { get; private set; }
    internal static bool Busy { get; private set; }

    internal static Task BeginAsync(Activity activity) => RunAsync(async () =>
    {
        await PilotAccountSession.BeginAsync(activity, CancellationToken.None);
        return "Aguardando retorno do navegador.";
    });

    internal static Task ReturnAsync(Context context, Intent? intent) => RunAsync(async () =>
        await PilotAccountSession.ReturnAsync(context, intent, CancellationToken.None) is not null
            ? "Sessão Eco vinculada." : Message);

    internal static Task SignOutAsync(Context context) => RunAsync(async () =>
    {
        await PilotAccountSession.CancelPendingAsync();
        return await PilotAccountSession.SignOutAsync(context, CancellationToken.None)
            ? "Sessão encerrada." : "Sessão local encerrada; revogação remota não confirmada.";
    });

    private static async Task RunAsync(Func<Task<string?>> action)
    {
        await Gate.WaitAsync();
        Busy = true;
        try
        {
            Changed?.Invoke();
            Message = await action();
        }
        catch (Exception) { Message = "Não foi possível confirmar a operação da Conta Eco."; }
        finally
        {
            Busy = false;
            Gate.Release();
            Changed?.Invoke();
        }
    }
}

// A future authorized manifest must explicitly export and register the verified HTTPS
// App Link. This candidate does not receive links from outside its process yet.
[Activity(Name = "io.ecosystem.hub.pilot.AccountReturnActivity", Exported = false, NoHistory = true)]
public sealed class PilotAccountReturnActivity : Activity
{
    protected override async void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        try { await PilotIdentityUi.ReturnAsync(this, Intent); }
        finally { Finish(); }
    }
}

public sealed partial class MainActivity
{
    private TextView? _pilotStatus;
    private Button? _pilotEnter;
    private Button? _pilotLeave;

    private void AddIdentityPilotControls(LinearLayout content)
    {
        _pilotStatus = new TextView(this);
        _pilotEnter = new Button(this) { Text = "Entrar na Conta Eco" };
        _pilotLeave = new Button(this) { Text = "Encerrar sessão" };
        _pilotEnter.Click += async (_, _) => await PilotIdentityUi.BeginAsync(this);
        _pilotLeave.Click += async (_, _) => await PilotIdentityUi.SignOutAsync(this);
        content.AddView(_pilotStatus);
        content.AddView(_pilotEnter);
        content.AddView(_pilotLeave);
        PilotIdentityUi.Changed += RenderIdentityPilot;
        RenderIdentityPilot();
    }

    private void RenderIdentityPilot() => RunOnUiThread(() =>
    {
        if (_destroyed || _pilotStatus is null || _pilotEnter is null || _pilotLeave is null)
            return;

        _pilotEnter.Enabled = _pilotLeave.Enabled = false;
        if (PilotIdentityUi.Busy)
        {
            _pilotStatus.Text = "Processando Conta Eco…";
            return;
        }

        try
        {
            var saved = PilotAccountSession.HasSavedSession(this);
            var status = saved ? "Sessão guardada neste aparelho." : "Nenhuma sessão guardada.";
            _pilotStatus.Text = PilotIdentityUi.Message is { } message ? status + " " + message : status;
            _pilotEnter.Enabled = !saved;
            _pilotLeave.Enabled = saved;
        }
        catch (Exception)
        {
            _pilotStatus.Text = "Conta Eco indisponível nesta instalação.";
        }
    });
}
#endif
