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

    private const string Awaiting = "Aguardando retorno do navegador.";
    internal static Task BeginAsync(Activity activity) => RunAsync(async () =>
    {
        if (!PilotAccountSession.Waiting)
            await PilotAccountSession.BeginAsync(activity, CancellationToken.None);
        return Awaiting;
    });

    internal static async Task<bool> ReturnAsync(Context context, Intent? intent)
    {
        var accepted = false;
        await RunAsync(async () =>
        {
            var waiting = PilotAccountSession.Waiting;
            accepted = await PilotAccountSession.ReturnAsync(context, intent, CancellationToken.None);
            if (accepted) return "Sessão Eco vinculada.";
            return waiting && !PilotAccountSession.Waiting ? "Entrada não concluída. Tente novamente." : Message;
        });
        return accepted;
    }

    internal static Task ResumeAsync(Context context) => RunAsync(async () =>
    {
        if (PilotAccountSession.Waiting) return Awaiting;
        if (!PilotAccountSession.HasSavedSession(context))
            return Message switch
            {
                Awaiting => "Entrada expirada. Tente novamente.",
                "Sessão Eco ativa." or "Sessão Eco vinculada." => null,
                _ => Message
            };
        return await PilotAccountSession.ResumeAsync(context, CancellationToken.None)
            ? "Sessão Eco ativa." : "Sessão encerrada. Entre novamente.";
    });

    internal static Task SignOutAsync(Context context) => RunAsync(async () =>
    {
        if (PilotAccountSession.Waiting)
        {
            await PilotAccountSession.CancelPendingAsync();
            return "Entrada cancelada.";
        }
        return await PilotAccountSession.SignOutAsync(context, CancellationToken.None)
            ? "Sessão encerrada." : "Sessão local encerrada. Revogação remota não confirmada.";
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

// The generated activity must agree with the selected manifest. An explicit
// intent is never evidence of trust: the login still verifies package, domain and PKCE.
#if HUB_PILOT_APP_LINK
[Activity(Name = "io.ecosystem.hub.pilot.AccountReturnActivity", Exported = true, NoHistory = true)]
#else
[Activity(Name = "io.ecosystem.hub.pilot.AccountReturnActivity", Exported = false, NoHistory = true)]
#endif
public sealed class PilotAccountReturnActivity : Activity
{
    protected override async void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        try
        {
            if (await PilotIdentityUi.ReturnAsync(ApplicationContext!, Intent) && !IsDestroyed && !IsFinishing)
            {
                // Bring back the Hub task, never forward OAuth parameters to the launcher.
                using var hub = new Intent(this, typeof(MainActivity));
                hub.AddFlags(ActivityFlags.NewTask | ActivityFlags.ClearTop | ActivityFlags.SingleTop);
                StartActivity(hub);
            }
        }
        catch (ActivityNotFoundException) { /* The saved session can resume on manual launch. */ }
        finally { Finish(); }
    }
}

public sealed partial class MainActivity
{
    private TextView? _pilotStatus;
    private Button? _pilotEnter;
    private Button? _pilotLeave;

    protected override void OnResume()
    {
        base.OnResume();
        if (!_destroyed && !_startupFailed && _pilotStatus != null && ApplicationContext is { } owner)
            _ = PilotIdentityUi.ResumeAsync(owner);
    }

    private void AddIdentityPilotControls(LinearLayout content)
    {
        _pilotStatus = new TextView(this);
        _pilotEnter = new Button(this) { Text = "Entrar ou criar Conta Eco" };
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
        _pilotLeave.Text = "Encerrar sessão";
        if (PilotIdentityUi.Busy)
        {
            _pilotStatus.Text = "Processando Conta Eco…";
            return;
        }

        try
        {
            if (PilotAccountSession.Waiting)
            {
                _pilotStatus.Text = "Aguardando retorno do navegador.";
                _pilotLeave.Text = "Cancelar entrada";
                _pilotLeave.Enabled = true;
                return;
            }
            var saved = PilotAccountSession.HasSavedSession(this);
            var status = saved ? "Sessão guardada neste aparelho." : "Entre ou crie sua Conta Eco.";
            _pilotStatus.Text = PilotIdentityUi.Message is { } message ? status + " " + message : status;
            var trusted = PilotAccountSession.CanEnter(this);
            if (!trusted) _pilotStatus.Text = status + " Vínculo da Conta Eco indisponível.";
            _pilotEnter.Enabled = !saved && trusted;
            _pilotLeave.Enabled = saved;
        }
        catch (Ecosystem.Identity.Client.SessionException ex) when (ex.Code == "local_session_read_failed")
        {
            _pilotStatus.Text = "Não foi possível ler a sessão. Encerre a sessão local para entrar novamente.";
            _pilotLeave.Enabled = true;
        }
        catch (Exception)
        {
            _pilotStatus.Text = "Conta Eco indisponível nesta instalação.";
        }
    });
}
#endif
