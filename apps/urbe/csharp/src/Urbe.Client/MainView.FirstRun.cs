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
                _firstRun.SelectedFolder = () => _vault?.VaultDisplayPath;
                _firstRun.CreatesManagedFolder = _vault is IManagedNumaFolderHost;
                if (_vault is IManagedNumaFolderHost && UrbeApp.VaultStorageFactory != null)
                    _firstRun.ChangeFolder = ChangeFirstRunFolderAsync;
                _firstRun.AccountConnected = () => _device?.AuthenticatedAccount != null;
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
            _firstRun.PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty) UpdateFloatingNav(); };
            _stage.Children.Add(_firstRun);
            return _firstRun;
        }
    }

#if NUMA_IDENTITY_PILOT
    // Only a new, unbound local setup may choose another managed directory.
    // A fresh host uses the existing proven picker; never delete or overwrite the previous tree.
    private async Task<bool> ChangeFirstRunFolderAsync()
    {
        if (_mounting || _workspace != null || _accountTables != null || _device?.Busy == true ||
            _device?.AuthenticatedAccount != null || HasPendingActivation || _vault is not IManagedNumaFolderHost ||
            UrbeApp.VaultStorageFactory?.Invoke() is not IManagedNumaFolderHost selection) return false;
        var original = _vault; var generation = _tablesGeneration;
        if (!await Dialogs.ConfirmAsync("Escolher outra pasta?",
            "A pasta Numa anterior e seus arquivos serão preservados. Escolha um novo local vazio.", "Escolher outra pasta")) return false;
        if (_mounting || _vault != original || generation != _tablesGeneration || _workspace != null ||
            _accountTables != null || _device?.Busy == true || _device?.AuthenticatedAccount != null ||
            !await ReadyToLeaveWorkspaceAsync()) return false;
        _mounting = true;
        try
        {
            var chosen = await selection.PickNewNumaFolderAsync(CancellationToken.None, replaceRemembered: true);
            if (chosen is not { IsReadOnly: false } || _vault != original || generation != _tablesGeneration ||
                _workspace != null || _accountTables != null || _device?.AuthenticatedAccount != null ||
                !await ReadyToLeaveWorkspaceAsync()) return false;
            RetireStalePhysicalMount(selection);
            await ShowVaultAsync(chosen);
            Customization.Device.Set(RecoveredLocalKey, null);
            return selection.IsConnected && _snapshot is { IsReadOnly: false };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException or OperationCanceledException)
        {
            ShowLifeNotice("Não foi possível abrir outra pasta Numa. A pasta anterior foi mantida.", Ui.ToastKind.Warning);
            return false;
        }
        finally { _mounting = false; UpdateAccountPresentation(); }
    }
#endif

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
        UpdateAccountPresentation();
    }
}
