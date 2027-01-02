using Ecosystem.Identity.Client;
using Urbe.Client.Ui;
using Urbe.Core;
using Urbe.Core.Data.Typed;
using Urbe.Core.Sync;

namespace Urbe.Client;

// An opaque id is never derived from the local folder. The pre-existing offline grant
// and the live Sync confirmation are independent requirements.
public sealed record NumaTableBinding(TypedSyncAccountScope Scope, Uri Origin, string Audience, string Client, string VaultId, string? HistoryGeneration = null);
internal sealed record NumaVaultSession(NumaAccount Account, NumaTableBinding Binding, CancellationToken OfflineGrantEnd);

public sealed partial class MainView
{
    // Set by the trusted native host before constructing the view. Never infer access from a folder.
    public static NumaDeviceLogin? DeviceLogin { internal get; set; }
    private NumaDeviceLogin? _device = DeviceLogin;
    internal Task AccountStartup { get; private set; } = Task.CompletedTask;
    private CancellationTokenSource? _accountConnection;
    private CancellationTokenSource? _changedHistory;
    private NumaWorkspace? _workspace;
    private IUrbeVaultStorage? _localVault;
    private bool _mounting;
    private sealed record PendingActivation(NumaDeviceLogin Device, NumaAccount Account,
        IUrbeVaultStorage Storage, string Key, long Generation);
    private PendingActivation? _pendingActivation;
    private int _activationWakeQueued;
    private bool _accountConnecting, _syncReceiptSeen, _syncNeedsAttention;
    private CancellationTokenSource? _initialRetry;
    private int _initialRetryAttempts;

    // A temporary service failure can recover on the same network (no new
    // ConnectivityManager callback). Retry only the exact in-memory activation
    // intent while foreground/online; never retry a definitive grant denial.
    private void StopInitialActivationRetry(bool reset = false)
    {
        var source = _initialRetry;
        _initialRetry = null;
        source?.Cancel();
        if (reset) _initialRetryAttempts = 0;
    }

    private void ScheduleInitialActivationRetry()
    {
        if (_pendingActivation is not { } pending || !ActivationMatches(pending) ||
            _initialRetry != null || TableResumePaused || !_networkSignal.Connected || UrbeApp.ActiveView != this) return;
        var source = _initialRetry = CancellationTokenSource.CreateLinkedTokenSource(pending.Account.SignedOut);
        var delay = TimeSpan.FromSeconds(2 << _initialRetryAttempts);
        _initialRetryAttempts = Math.Min(_initialRetryAttempts + 1, 5);
        _ = RetryInitialActivationAsync(pending, source, delay);
    }

    private async Task RetryInitialActivationAsync(PendingActivation pending, CancellationTokenSource source, TimeSpan delay)
    {
        try
        {
            await Task.Delay(delay, source.Token);
            if (_initialRetry != source || source.IsCancellationRequested || !ActivationMatches(pending) ||
                !_networkSignal.Connected || TableResumePaused || UrbeApp.ActiveView != this) return;
            _initialRetry = null;
            TryResumeInitialActivation();
        }
        catch (OperationCanceledException) { }
        finally
        {
            if (_initialRetry == source) _initialRetry = null;
            source.Dispose();
        }
    }

    // A connection is not a receipt. Identity, connectivity, a mounted grant and
    // the successful queue pass are separate facts; labels describe only what is known.
    partial void UpdateAccountPresentation()
    {
        if (!Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(UpdateAccountPresentation);
            return;
        }
        if (!CanConnectAccountOnboarding) return;
        string status;
        if (_snapshot == null) status = "Sem pasta";
        else if (_accountTables is { } session && Current(session))
        {
            if (_networkSignal.Offline) status = session.HasPending ? "Offline · salvo aqui" : "Offline · arquivos locais";
            else if (_syncingTables) status = "Sincronizando…";
            else if (_syncNeedsAttention) status = "Sincronização não confirmada";
            else if (session.HasPending) status = "Aguardando sincronização";
            else status = _syncReceiptSeen ? "Sincronizado" : "Conta Abi · verificando";
        }
        else if (HasPendingActivation) status = _networkSignal.Connected ? "Conta Abi · preparando cofre" : "Conta Abi · aguardando conexão";
        else if (_accountConnecting) status = "Conectando à Conta Abi…";
        else if (_device?.AuthenticatedAccount != null || _device?.MayHaveStoredSession == true)
            status = "Conta Abi · cofre não confirmado";
        else status = "Somente local";
        Workspace.SetAccountStatus(status);
        Editor.RefreshNoteSyncStatus();
        _firstRun?.RefreshAccountSetup();
    }

    partial void AccountLeasePresentationChanged()
    {
        _syncReceiptSeen = _syncNeedsAttention = false;
    }

    partial void AccountSyncObserved(TypedSyncAccountSession session, TypedSyncSummary? result)
    {
        if (!Current(session)) return;
        _syncNeedsAttention = result == null || result.Interrupted || result.OtherSpace || result.Error != null || result.Rejected > 0;
        _syncReceiptSeen = !_syncNeedsAttention && result is { Pending: 0 } && !session.HasPending;
        UpdateAccountPresentation();
    }

    private string AccountStorageDescription()
    {
        var folder = _vault?.VaultName ?? (_snapshot == null ? "Sem pasta" : "Neste aparelho");
        var status = Workspace.AccountStatus ?? "Somente local";
        var scope = _accountTables is { } session && Current(session)
            ? "Sincronização automática da conta."
            : "Envio só com sua autorização.";
        return $"{status} · {folder}\n{scope}";
    }

    private bool ActivationMatches(PendingActivation pending) =>
        _pendingActivation == pending && _device == pending.Device &&
        pending.Device.AuthenticatedAccount == pending.Account &&
        _vault == pending.Storage && _vault?.AtlasVaultSessionKey == pending.Key &&
        _typedVaultKey == pending.Key && _tablesGeneration == pending.Generation &&
        _snapshot is { IsReadOnly: false } && _accountTables == null && !_mounting;

    private bool HasPendingActivation => _pendingActivation is { } pending && ActivationMatches(pending);

    private bool TryResumeInitialActivation()
    {
        if (_pendingActivation is not { } pending) return false;
        if (!ActivationMatches(pending)) { _pendingActivation = null; StopInitialActivationRetry(reset: true); return false; }
        if (!TableResumePaused && !_networkSignal.Offline && AccountStartup.IsCompleted && !pending.Device.Busy)
        {
            StopInitialActivationRetry();
            AccountStartup = ConnectAsync(pending.Key, pending.Generation, pending.Device,
                requested: false, activate: true, resume: pending);
        }
        return true;
    }

    // This notification can arrive before the first cofre has a mounted lease.
    // Coalesce hints and retry only the original authenticated account+folder intent.
    private void WakeInitialActivation()
    {
        if (Volatile.Read(ref _pendingActivation) is not { } observed || Interlocked.Exchange(ref _activationWakeQueued, 1) != 0) return;
        Avalonia.Threading.Dispatcher.UIThread.Post(async () =>
        {
            try
            {
                await AccountStartup;
                if (UrbeApp.ActiveView == this && _networkSignal.Connected && ReferenceEquals(observed, _pendingActivation) && ActivationMatches(observed)) TryResumeInitialActivation();
            }
            finally { Volatile.Write(ref _activationWakeQueued, 0); }
        });
    }

    partial void DeviceVaultReady()
    {
        if (_typedVaultKey == null) ResumeDeviceLogin();
    }

    public void ResumeDeviceLogin()
    {
        _device ??= DeviceLogin;
        if (_device is not null && !TableResumePaused && AccountStartup.IsCompleted && !_device.Busy)
            StartVaultAccount();
    }

    private bool CanConnectAccountOnboarding => (_device ?? DeviceLogin)?.Discovery is not null;

    private async Task<bool> ConnectFirstRunAccountAsync()
    {
        _device ??= DeviceLogin;
        if (_device is not { Discovery: not null } device || _snapshot is not { IsReadOnly: false } || _vault is null)
            return false;
        await AccountStartup;
        if (_accountTables is not null && _workspace is not null) return true;
        if (device.Busy) return false;
        // Explicit first-run intent; no separate activation action, no upload of local folders.
        await (AccountStartup = ConnectAsync(_typedVaultKey, _tablesGeneration, device, requested: true, activate: true));
        return _workspace is not null && _accountTables is not null;
    }

    partial void StartVaultAccount()
    {
        if (TryResumeInitialActivation()) { UpdateAccountPresentation(); return; }
        UpdateAccountPresentation();
        if (_device != null && _workspace == null)
            Editor.GetNoteSyncState = (_, _) => AccountNoteStatus.LocalOnly;
        if (_device is { Busy: false } device && !_mounting && _accountTables == null && AccountStartup.IsCompleted &&
            (device.HasSession || device.MayHaveStoredSession))
            AccountStartup = ConnectAsync(_typedVaultKey, _tablesGeneration, device, requested: false);
    }

    private IEnumerable<DialogItem> IdentityActions()
    {
        if (_device is not { } device) yield break;
        if (device.Busy)
        {
            if (!device.CanCancel) yield break;
            yield return new DialogItem("Cancelar entrada na Conta Abi", Run: () =>
            {
                device.CancelOpening();
                return Task.CompletedTask;
            });
            yield break;
        }
        var hasSession = device.HasSession;
        var stored = !hasSession && device.MayHaveStoredSession;
        if (!HasPendingActivation && (!hasSession && _workspace == null || hasSession && device.Discovery != null && _accountTables == null))
            yield return new DialogItem(stored || hasSession ? "Retomar Conta Abi" : "Conectar à Conta Abi",
                Detail: stored || hasSession
                    ? "Confere o acesso ao cofre da conta sem enviar sua pasta local."
                    : "Use “Remember me” só no seu aparelho. A pasta local não é enviada.", Run: () =>
                {
                    // A stale Resume action must never become an interactive login after sign-out.
                    if ((stored || hasSession) && !device.HasSession && !device.MayHaveStoredSession) return Task.CompletedTask;
                    if (device.Discovery != null && _snapshot != null && Customization.Device.Get(RecoveredLocalKey) == "1" && _workspace == null)
                        return ConnectRecoveredLocalAsync(device);
                    return AccountStartup = ConnectAsync(_typedVaultKey, _tablesGeneration, device, requested: true, activate: device.Discovery != null);
                });
        if (_workspace is { HasPhysicalContent: false } legacy && _accountTables != null && _localVault is IManagedNumaFolderHost)
        {
            yield return new DialogItem(legacy.HasPendingPhysicalMigration ? "Retomar cópia para a pasta Numa" : "Mover cofre para a pasta Numa",
                Detail: "Copia seus arquivos, confere os dados e mantém o original.", Run: MigrateAccountToPhysicalAsync);
            if (legacy.HasPendingPhysicalMigration)
                yield return new DialogItem("Reiniciar cópia para a pasta Numa", Detail: "Preserva a tentativa anterior e cria uma nova cópia.", Run: async () =>
                {
                    if (_workspace != legacy || _mounting || !await Dialogs.ConfirmAsync("Criar outra cópia?", "O cofre original e a tentativa anterior serão mantidos.", "Criar nova cópia")) return;
                    if (_workspace != legacy || _mounting) return;
                    legacy.ArchivePendingMigration();
                    await MigrateAccountToPhysicalAsync();
                });
        }
        if (hasSession || stored)
            yield return new DialogItem("Sair da Conta Abi neste aparelho", Detail: "Os arquivos locais permanecem no cofre.",
                Run: async () =>
                {
                    try
                    {
                        if (_workspace != null && !await ReadyToLeaveWorkspaceAsync(requirePhysicalCopy: false)) return;
                        var previousTables = _accountTables;
                        var ending = device.SignOutAsync();
                        await CloseAccountTablesAsync();
                        if (_workspace != null) await ReturnToDeviceAsync();
                        await ending;
                        if (previousTables?.PhysicalTablesStatus is { } physical &&
                            physical != "Cópia de tabelas verificada na pasta Numa.")
                            ShowLifeNotice("Você saiu da Conta Abi. As tabelas locais foram preservadas; a cópia na pasta Numa não foi confirmada.", ToastKind.Warning);
                        else ShowLifeNotice("Você saiu da Conta Abi neste aparelho.");
                    }
                    catch (SessionException e) when (e.Code == "remote_revocation_unconfirmed")
                    { ShowLifeNotice("Sessão local encerrada. A revogação no servidor continua sem confirmação.", ToastKind.Warning); }
                    catch (Exception e) when (e is SessionException or IOException or DataStoreException or UnauthorizedAccessException)
                    { ShowLifeNotice("Não foi possível confirmar a saída completa neste aparelho.", ToastKind.Warning); }
                });
    }

    private async Task ConnectRecoveredLocalAsync(NumaDeviceLogin device)
    {
        if (_workspace != null || _mounting || Assistant.Running ||
            UrbeApp.VaultStorageFactory?.Invoke() is not IManagedNumaFolderHost selected ||
            !await ReadyToLeaveWorkspaceAsync()) return;
        if (!await Dialogs.ConfirmAsync("Conectar a Conta Abi?",
            "A pasta anterior fica guardada no aparelho, sem envio automático. Escolha onde o Numa criará a nova pasta da conta. Você poderá copiar arquivos e recuperar tabelas separadamente.", "Escolher pasta")) return;
        var original = _vault;
        var generation = _tablesGeneration;
        _mounting = true;
        bool ready = false;
        try
        {
            // User explicitly chose a new installation's folder. A previous
            // visible Numa tree cannot authorize or be silently adopted by this account.
            VaultSnapshot? chosen = null;
            try { chosen = await selected.RestoreManagedNumaFolderAsync(CancellationToken.None); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { }
            chosen ??= await selected.PickNewNumaFolderAsync(CancellationToken.None, replaceRemembered: true);
            if (chosen == null || _vault != original || generation != _tablesGeneration || _workspace != null ||
                Assistant.Running || !await ReadyToLeaveWorkspaceAsync()) return;
            RetireStalePhysicalMount(selected);
            await ShowVaultAsync(chosen);
            Customization.Device.Set(RecoveredLocalKey, null);
            ready = selected.IsConnected && _snapshot is { IsReadOnly: false };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException or System.Text.Json.JsonException)
        { ShowLifeNotice("Não foi possível criar a pasta Numa. A pasta anterior continua guardada.", ToastKind.Warning); }
        finally { _mounting = false; }
        if (ready) await (AccountStartup = ConnectAsync(_typedVaultKey, _tablesGeneration, device, requested: true, activate: true));
    }

    partial void EndVaultAccount()
    {
        _pendingActivation = null;
        StopInitialActivationRetry(reset: true);
        DetachAccountNotes();
        var previous = _accountConnection;
        _accountConnection = null;
        if (previous != null) Interlocked.CompareExchange(ref _changedHistory, null, previous);
        previous?.Cancel();
        previous?.Dispose();
    }

    private static bool TemporaryFailure(Exception ex) => ex is
        HttpRequestException or TimeoutException or TaskCanceledException { InnerException: TimeoutException }
        or SessionException { Code: "issuer_unavailable" or "discovery_unavailable" };

    private async Task ConnectAsync(string? key, long generation, NumaDeviceLogin device, bool requested, bool activate = false,
        PendingActivation? resume = null, NumaTableBinding? recovering = null)
    {
        if (resume != null && !ActivationMatches(resume)) return;
        if (requested && activate) { _pendingActivation = null; StopInitialActivationRetry(reset: true); }
        bool SameVault() => generation == _tablesGeneration && key == _typedVaultKey &&
            key == _vault?.AtlasVaultSessionKey && _snapshot is { IsReadOnly: false };
        CancellationTokenSource? connection = null;
        var bound = false;
        _accountConnecting = true;
        UpdateAccountPresentation();
        try
        {
            var selection = device.LastSelection();
            // An existing authenticated selection is always resumed by GET, even
            // on an explicit tap. Only first activation requires a local folder.
            if (selection != null) activate = false;
            if (requested && activate && _snapshot == null) { ShowFirstRun(); return; }
            NumaVaultSession? host = null;
            NumaWorkspace? workspace = null;
            bool offline = false;
            try
            {
                if (!await device.ConnectAsync(requested, restoreOnly: !requested || selection != null)) return;
                if (resume != null && !ActivationMatches(resume)) return;
                if (_accountTables != null || generation != _tablesGeneration) return;
                if (requested && activate && selection == null && SameVault() && key != null &&
                    _vault is { } local && device.AuthenticatedAccount is { } account)
                    _pendingActivation = new(device, account, local, key, generation);
                if (device.Discovery != null)
                {
                    // A local folder stays local. Auto-open only a new device or a selection
                    // previously confirmed in this device's authenticated session store.
                    if (_snapshot != null && _workspace == null && !requested && selection == null && resume == null && recovering == null) return;
                    if (activate && selection == null && (!HasPendingActivation || _networkSignal.Offline)) return;
                    host = await device.DiscoverAsync(CancellationToken.None, activate);
                    if (generation != _tablesGeneration || _accountTables != null) return;
                    // Success and definitive refusal both conclude the POST intent.
                    if (activate) { _pendingActivation = null; StopInitialActivationRetry(reset: true); }
                    // A renewed credential may re-open only the recorded account,
                    // vault and space. A new history generation is reconciled below.
                    if (host == null || selection != null &&
                        (host.Binding != (selection with { HistoryGeneration = host.Binding.HistoryGeneration }) ||
                         host.Binding.Origin.AbsoluteUri != selection.Origin.AbsoluteUri))
                    {
                        device.RememberSelection(null);
                        ShowLifeNotice(activate
                            ? "Não foi possível ativar o cofre. Nenhum acesso retirado é reaberto automaticamente."
                            : "Conta conectada, mas o cofre não foi confirmado. Seus arquivos locais continuam disponíveis.", ToastKind.Warning);
                        return;
                    }
                }
                else host = key is null ? null : device.ForVault(key);
            }
            catch (Exception ex) when (selection != null && TemporaryFailure(ex))
            {
                if (generation != _tablesGeneration || _accountTables != null || device.LastSelection() != selection) return;
                offline = true;
            }

            var expected = offline ? selection : host?.Binding;
            if (expected == null) return;
            if (recovering != null && (offline || expected.HistoryGeneration == recovering.HistoryGeneration ||
                expected != (recovering with { HistoryGeneration = expected.HistoryGeneration }) ||
                expected.Origin.AbsoluteUri != recovering.Origin.AbsoluteUri)) return;
            IReadOnlyList<IncomingDelta>? recovered = null;
            if (device.Discovery is { } discovery)
            {
                workspace = discovery.Workspace(expected).Current();
                if (_workspace != null && _workspace != workspace) throw new NumaScopeChangedException();
                if (workspace.Binding != expected)
                {
                    if (offline && workspace.Succeeds(expected))
                    {
                        // A process kill between the atomic selector and encrypted preference
                        // must not erase the last authenticated selection or start an old queue.
                        ShowLifeNotice("Histórico restaurado. Conecte-se para confirmar a retomada do cofre.", ToastKind.Warning);
                        return;
                    }
                    if (host == null || offline || _workspace != null || _mounting || TableResumePaused || workspace.Succeeds(expected))
                        throw new NumaScopeChangedException();
                    await _tablesDrain;
                    bool CanRecover() => generation == _tablesGeneration && _workspace == null && _accountTables == null &&
                        !TableResumePaused && !_refreshingFromDisk && _device == device && device.HasSession;
                    if (!CanRecover() || !await ReadyToLeaveWorkspaceAsync() || !CanRecover()) return;
                    using var pending = CancellationTokenSource.CreateLinkedTokenSource(host.Account.SignedOut, host.OfflineGrantEnd);
                    _mounting = true;
                    try
                    {
                        (workspace, recovered) = await workspace.ReconcileAsync(host, ManagedFolder(workspace),
                            discovery.DataHandler, CanRecover, pending.Token);
                    }
                    catch (Exception ex) when (ex is InvalidDataException or SyncProtocolException or DataStoreException)
                    {
                        ShowLifeNotice("Reconciliação suspensa. A fila e os arquivos anteriores foram preservados.", ToastKind.Warning);
                        return;
                    }
                    finally { _mounting = false; }
                }
                if (_workspace != null && !workspace.MatchesMountedStorage(_vault))
                {
                    if (!workspace.HasPhysicalContent) throw new NumaScopeChangedException();
                    // Recover from a failed post-pointer visual transition. The old
                    // storage must never be allowed to bind the confirmed queue.
                    RetireStalePhysicalMount(_localVault);
                    key = _typedVaultKey;
                    generation = _tablesGeneration;
                }
                if (_workspace == null)
                {
                    if (!await MountWorkspaceAsync(workspace, generation,
                        host?.OfflineGrantEnd ?? CancellationToken.None, offline)) return;
                    key = _typedVaultKey;
                    generation = _tablesGeneration;
                }
            }
            if (string.IsNullOrEmpty(key) || !SameVault() || _store == null || _accountTables != null ||
                (workspace != null && !workspace.MatchesMountedStorage(_vault))) return;
            connection = host == null ? new CancellationTokenSource()
                : CancellationTokenSource.CreateLinkedTokenSource(host.Account.SignedOut, host.OfflineGrantEnd);
            _accountConnection = connection;
            var lifetime = connection.Token;
            if (workspace == null && await host!.Account.VerifiedAccessAsync(expected, lifetime) is null)
            {
                if (SameVault() && !lifetime.IsCancellationRequested)
                    ShowLifeNotice("Sincronização não confirmada para este cofre. Os dados locais continuam disponíveis.", ToastKind.Warning);
                return;
            }
            if (!SameVault() || lifetime.IsCancellationRequested) return;

            // ReadVerifiedToken runs on the existing Sync worker, never on the UI thread.
            string? Read(CancellationToken ct)
            {
                using var pending = CancellationTokenSource.CreateLinkedTokenSource(ct, lifetime);
                try
                {
                    void Changed() => Interlocked.Exchange(ref _changedHistory, connection);
                    var token = (host == null ? device.RecheckStoredAsync(expected, pending.Token, Changed)
                        : host.Account.VerifiedAccessAsync(expected, pending.Token, Changed)).GetAwaiter().GetResult();
                    if (token is null && !lifetime.IsCancellationRequested) connection.Cancel();
                    // No request was sent when the lease ended in the access check. Signal
                    // cancellation before the worker could persist a spurious transport failure.
                    pending.Token.ThrowIfCancellationRequested();
                    return token;
                }
                catch (Exception e) when (e is SessionException or System.Text.Json.JsonException)
                { throw new IOException("Sessão da Conta Abi indisponível."); }
            }

            var documents = workspace == null ? null : new BoundDocuments(workspace.Queue, workspace.Owner,
                expected.VaultId, expected.HistoryGeneration!, (delta, known, conflict, token) =>
                    ApplyAccountNote(workspace, delta, known, conflict, token), _vault as IPhysicalTypedSnapshotStorage,
                    device.Discovery?.DataHandler);
            // Bind closes the previous lease. Do not let that cleanup cancel this pending one.
            _accountConnection = null;
            bound = await BindAccountTablesAsync(key, new(expected.Scope, expected.Origin, Read, documents),
                lifetime, sendOnCommit: true);
            if (!bound) return;
            _accountConnection = connection;
            if (_firstRun is { IsVisible: true, IsConnectingAccount: false } && workspace != null) _firstRun.CompleteAccountSetup();
            if (workspace != null && host != null)
            {
                try { device.RememberSelection(host); }
                catch (SessionException)
                { ShowLifeNotice("A seleção do cofre não pôde ser guardada para uso offline.", ToastKind.Warning); }
                if (recovered == null && selection != null && workspace.Slot != null &&
                    selection.HistoryGeneration != expected.HistoryGeneration && workspace.Succeeds(selection))
                    recovered = _accountTables?.Notes?.RestoredConflicts();
                if (recovered?.FirstOrDefault(c => !c.Deleted) is { } copy)
                    ShowLifeNotice("Histórico restaurado. Confira as versões em Conflitos. " + ConflictAuthor(copy.Author), ToastKind.Warning);
                else if (recovered is { Count: > 0 })
                    ShowLifeNotice("Histórico restaurado. Uma exclusão remota diverge da cópia neste aparelho.", ToastKind.Warning);
            }
            if (!TableResumePaused && _accountTables is { } tables)
            {
                // Only a positively confirmed, unchanged history generation can resume pending work.
                if (documents != null)
                    await SyncAccountTablesAsync(tables, automatic: true, checkRemote: true);
                else if (!tables.HasPending && tables.OnDevice(store => store.Seq) == 0)
                    await SyncAccountTablesAsync(tables, automatic: false);
            }
        }
        catch (Exception ex) when (activate && TemporaryFailure(ex) && HasPendingActivation)
        {
            if (resume == null) ShowLifeNotice("Conta conectada. A preparação do cofre será retomada automaticamente.", ToastKind.Warning);
            ScheduleInitialActivationRetry();
        }
        catch (NumaScopeChangedException)
        {
            if (activate) { _pendingActivation = null; StopInitialActivationRetry(reset: true); }
            if (generation == _tablesGeneration && _accountTables == null)
            {
                try { device.RememberSelection(null); }
                catch (SessionException)
                { ShowLifeNotice("Não foi possível limpar a seleção local do cofre.", ToastKind.Warning); }
            }
            ShowLifeNotice("Histórico do cofre alterado. As edições foram preservadas. Reconcilie antes de sincronizar.", ToastKind.Warning);
        }
        catch (Exception e) when (e is IOException or HttpRequestException or TimeoutException or OperationCanceledException or
            UnauthorizedAccessException or InvalidDataException or
            SessionException or System.Text.Json.JsonException or InvalidOperationException or DataStoreException)
        {
            if (activate) { _pendingActivation = null; StopInitialActivationRetry(reset: true); }
            if (generation == _tablesGeneration && connection?.IsCancellationRequested != true)
                ShowLifeNotice("Conta Abi indisponível. Os dados locais continuam acessíveis.", ToastKind.Warning);
        }
        finally
        {
            _accountConnecting = false;
            UpdateAccountPresentation();
            if (!bound)
            {
                if (ReferenceEquals(_accountConnection, connection)) _accountConnection = null;
                connection?.Dispose();
            }
        }
    }
}
