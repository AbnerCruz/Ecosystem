namespace Urbe.Client;

/// <summary>UC-58: the first opening, guided (folder, appearance, Assistente), offered once per device.</summary>
public sealed partial class MainView
{
    private const string FirstRunKey = "urbe.primeiraAbertura";
    private const string RecoveredLocalKey = "urbe.pastaAnteriorSomenteLocal";
    private FirstRunView? _firstRun;

    /// <summary>Whether a first opening without a folder offers the guided setup (the real heads; tests turn it on).</summary>
    public bool OffersFirstRun { get; set; } = UrbeApp.LocalStatePath is not null;

    /// <summary>The guided setup (made the first time it shows).</summary>
    public FirstRunView FirstRun
    {
        get
        {
            if (_firstRun is not null) return _firstRun;
            _firstRun = new FirstRunView
            {
                RestoreBackup = CanRestoreToDevice ? RestoreBackupAsync : null,
                ChooseFolder = async () => { await OpenVaultAsync(provisionManagedFolder: CanProvisionManagedFolder); return _snapshot is not null; },
                ChooseTheme = async id =>
                {
                    if (!VaultWritable) return;
                    var result = await Customization.SetAsync(new System.Text.Json.Nodes.JsonObject { ["tema"] = id });
                    if (result.Errors.Count > 0) ShowLifeNotice("O tema não foi guardado: " + result.Errors[0].Message, Ui.ToastKind.Warning);
                }
            };
#if NUMA_IDENTITY_PILOT
            if (CanConnectAccountOnboarding)
            {
                _firstRun.ConnectAccount = ConnectFirstRunAccountAsync;
                if (_vault is IManagedNumaFolderHost)
                    _firstRun.OpenExistingFolder = async () =>
                    {
                        await OpenVaultAsync(provisionManagedFolder: false);
                        if (_snapshot is null) return false;
                        // Selecting old user files does not confer a cloud cofre binding.
                        Customization.Device.Set(RecoveredLocalKey, "1");
                        return true;
                    };
                _firstRun.ConnectionPending = () => HasPendingActivation;
            }
#endif
            _firstRun.Finished += connect =>
            {
                Customization.Device.Set(FirstRunKey, "1");
                if (connect) { Assistant.Open(); Assistant.ShowSettings(); }
            };
            _stage.Children.Add(_firstRun);
            return _firstRun;
        }
    }

    /// <summary>Configurações → Configuração inicial, or the first opening with no folder yet.</summary>
    public void ShowFirstRun() => FirstRun.Start(_snapshot is null ? 0 : 1);

    private bool CanProvisionManagedFolder
    {
        get
        {
#if NUMA_IDENTITY_PILOT
            return CanConnectAccountOnboarding && _snapshot is null;
#else
            return false;
#endif
        }
    }

    private void OfferFirstRun()
    {
        if (!OffersFirstRun || Customization.Device.Get(FirstRunKey) is not null) return;
#if NUMA_IDENTITY_PILOT
        if (CanConnectAccountOnboarding && _device is { MayHaveStoredSession: false, HasSession: false })
        {
            ShowFirstRun();
            return;
        }
#endif
        if (_snapshot is null) ShowFirstRun();
    }
}
