using Avalonia.Controls;
using Lunet.Client;
using Lunet.Client.Shell;

namespace Lunet.Desktop;

/// <summary>
/// The desktop head (ADR 0013): a window around the one Lunet shell. Everything the person sees is
/// <see cref="LunetShell"/> from <c>Lunet.Client</c>, the same control the Android head will host.
/// </summary>
public sealed class MainWindow : Window
{
    private readonly DesktopWavPlayer _sound;
    /// <param name="projectsRoot">Where the games are.</param>
    /// <param name="dataRoot">Where progress, Biblioteca, Studio drafts, settings and AI live; defaults to the user's
    /// AppData/Lunet. The --screens captures pass a temporary folder, so they never write into a person's data.</param>
    public MainWindow(string projectsRoot, string? dataRoot = null)
    {
        Title = "Lunet";
        Width = 1280; Height = 800;
        MinWidth = 360; MinHeight = 480;
        var root = dataRoot ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Lunet");
        var ai = Path.Combine(root, "ai");
        var legacySecrets = Path.Combine(ai, "secrets.json");
        // A custom data root (captures, measurements) never touches the person's OS vault.
        DesktopSecretVaultResult secrets;
        try
        {
            secrets = dataRoot is null
                ? DesktopSecretVault.Open(Path.Combine(root, "secure"), legacySecrets)
                : DesktopSecretVault.Open(legacySecrets, () => new Lunet.Ai.MemorySecretVault());
        }
        catch (Exception)
        {
            // Opening the app must never fail because the vault or migration threw.
            secrets = DesktopSecretVault.Open(legacySecrets, () => null);
        }
        Shell = new LunetShell(projectsRoot)
        {
            HardwareKeyboard = true,
            LearningProgressPath = Path.Combine(root, "learning", "progress.json"),
            LibraryPath = Path.Combine(root, "Library"),
            GitAccountPath = Path.Combine(root, "git-account.json"),
            StudioWorkspacePath = Path.Combine(root, "StudioWorkspace"),
            SettingsPath = Path.Combine(root, "settings.json"),
            SecretVault = secrets.Vault,
            SecretsPersistInOsVault = secrets.Backend == DesktopSecretBackend.OperatingSystem,
            AiHost = new Lunet.Client.Views.AiHost(new Lunet.Ai.LunetAiSettingsStore(Path.Combine(ai, "settings.json"),
                secrets.Vault), ai, Web: new Lunet.Ai.LunetAiWebSession()),
        };
        // Migrate a legacy plaintext Git token into the vault on first open (same rules as AI secrets.json).
        var gitAccounts = Shell.GitAccounts();
        var gitAccount = gitAccounts.LoadForDisplay();
        if (secrets.Backend == DesktopSecretBackend.Session)
        {
            var locked = secrets.UserWarning == DesktopSecretVault.LockedDetail;
            Shell.Notifications.Stand(new ShellError(
                locked ? DesktopSecretVault.LockedTitle : DesktopSecretVault.UnavailableTitle,
                secrets.UserWarning ?? DesktopSecretVault.UnavailableDetail,
                [], ShellNotifications.KindSecrets));
        }
        else if (gitAccount.TokenUnavailable)
            Shell.Notifications.Publish(ShellNotifications.KindSecrets, "Não foi possível ler o token Git",
                "O cofre do sistema não respondeu. Nada foi alterado. Em Conta você pode informar um token novo.");
        else if (secrets.UserWarning is not null || gitAccounts.MigrationPending)
            Shell.Notifications.Publish(ShellNotifications.KindSecrets, "Segredos antigos mantidos",
                secrets.UserWarning ?? "Não foi possível migrar o token Git para o cofre. O arquivo antigo foi mantido.");
        Shell.Game.WgpuFactory = (compiled, project, fault) =>
            new DesktopWgpuPreview(compiled, project, fault, Shell.Game.Write, Shell.Game.RecordFrame);
        _sound = new DesktopWavPlayer(message => Shell.Report(message));
        Shell.PlaySound = _sound.Play;
        Shell.TryPlayPreparedWav = _sound.PlayFile;
        Shell.StopSound = _sound.Stop;
        Shell.IsSoundPlaying = () => _sound.IsActive;
        Content = Shell;
        Background = Shell.Background;
        Opened += (_, _) => Shell.Report($"Pronto em {Program.SinceLaunch.ElapsedMilliseconds} ms (partida a frio até a janela) · pasta: {projectsRoot}");
    }

    public LunetShell Shell { get; }

    /// <summary>Measurement mode: open a project and start it as a person would (buttons call the same methods).</summary>
    internal void OpenAndRun(string project)
    {
        Shell.OpenProject(project);
        _ = Shell.RunGame();
    }

    internal void Step() => Shell.TickGame(1 / 60.0);

    protected override void OnClosed(EventArgs e)
    {
        _sound.Dispose();
        Shell.Shutdown();
        base.OnClosed(e);
    }
}
