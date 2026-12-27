using Avalonia.Threading;
using Urbe.Client.Ui;
using Urbe.Core;
using Urbe.Core.Data.Typed;
using Urbe.Core.Sync;

namespace Urbe.Client;

public sealed partial class MainView
{
    private CancellationTokenSource? _noteRetry;
    private int _failedAttempts;
    private int _quietChecks;
    private bool _receivedNote;
    private readonly Dictionary<string, bool> _failedJournalWrites = new(StringComparer.Ordinal);

    private IManagedNumaFolderHost? ManagedFolder(NumaWorkspace workspace) =>
        _vault as IManagedNumaFolderHost ?? (workspace.HasPhysicalContent
            ? UrbeApp.VaultStorageFactory?.Invoke() as IManagedNumaFolderHost : null);

    private async Task<bool> MountWorkspaceAsync(NumaWorkspace workspace, long generation, CancellationToken ct, bool existingOnly)
    {
        if (_mounting || _workspace != null || !await ReadyToLeaveWorkspaceAsync()) return false;
        var managed = ManagedFolder(workspace);
        var storage = await workspace.OpenAsync(managed, existingOnly, ct);
        var snapshot = await storage.PickAsync(ct);
        if (snapshot is not { IsReadOnly: false } || !workspace.MatchesMountedStorage(storage) || generation != _tablesGeneration || _workspace != null ||
            _mounting || _refreshingFromDisk || TableResumePaused || Editor.IsVisible || ct.IsCancellationRequested)
            return false;
        _mounting = true;
        try
        {
            _localVault = _vault ?? managed;
            SelectStorage(storage);
            _workspace = workspace;
            await ShowVaultAsync(snapshot);
            // The wizard completes only after binding, not just mounting.
            Explorer.HomeTitle = Workspace.Title = "Numa";
            return _workspace == workspace && !ct.IsCancellationRequested && _typedVaultKey == storage.AtlasVaultSessionKey;
        }
        finally { _mounting = false; }
    }

    private void SelectStorage(IUrbeVaultStorage? value)
    {
        Editor.ForgetAccountDocument();
        _vault = value;
        Editor.Pinned.Storage = FilePreview.Storage = Editor.Split.Preview.Storage = value;
    }

    private async Task<bool> ReadyToLeaveWorkspaceAsync(bool requirePhysicalCopy = true)
    {
        if (_batch > 0 || _refreshingFromDisk || !Editor.CanSwitchAccountVault || AccountTables?.Table.HasCellDraft == true ||
            TypedDataPanel?.Table.HasCellDraft == true)
        {
            ShowLifeNotice("Termine a edição atual antes de trocar de cofre.", ToastKind.Warning);
            return false;
        }
        if (!await Editor.Pinned.TryUnpinAsync() || !await Editor.Split.Preview.TryCloseAsync() ||
            !await FilePreview.TryCloseAsync()) return false;
        if (Editor.IsVisible)
        {
            await Editor.FlushAsync();
            if (Editor.HasChanges || Editor.SaveState is "pending" or "error") return false;
            await Editor.CloseToHomeAsync();
            if (Editor.IsVisible) return false;
        }
        await FlushPendingWritesAsync();
        var physicalConfirmed = await FlushPhysicalTablesAsync();
        if (requirePhysicalCopy && !physicalConfirmed) return false;
        return Editor.CanSwitchAccountVault && !Editor.IsVisible;
    }

    private async Task RetireWorkspaceAsync(TypedSyncAccountSession session)
    {
        // An explicit refusal ends the local selection too. Keep unsent bytes under the old
        // owner. If a local edit needs attention, leave it visible without any remote access.
        if (_accountTables != session) return;
        var recover = _accountConnection != null && Volatile.Read(ref _changedHistory) == _accountConnection
            ? _workspace?.Binding : null;
        ShowLifeNotice(recover == null
            ? "Acesso ao cofre não confirmado. Sincronização suspensa. As edições locais foram mantidas."
            : "O servidor foi restaurado. Conferindo as versões antes de sincronizar.", ToastKind.Warning);
        try
        {
            if (recover == null) _device?.RememberSelection(null);
            WriteDraftNow();
            await DraftWrites;
            if (_accountTables == session && _workspace != null &&
                await ReadyToLeaveWorkspaceAsync(requirePhysicalCopy: recover != null) && _accountTables == session)
            {
                _mounting = true;
                try { await ReturnToDeviceAsync(); }
                finally { _mounting = false; }
                // The prior worker has drained. Re-discover only the same binding, never
                // start the browser or redirect pending work to a different selection.
                if (recover != null && _device is { HasSession: true } device && !TableResumePaused &&
                    _workspace == null && _accountTables == null && UrbeApp.ActiveView == this)
                    await (AccountStartup = ConnectAsync(_typedVaultKey, _tablesGeneration, device, false, recovering: recover));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or DataStoreException
            or Ecosystem.Identity.Client.SessionException or InvalidOperationException)
        {
            ShowLifeNotice("O cofre ficou sem sincronização. Confira as edições locais antes de trocar de pasta.", ToastKind.Warning);
        }
        finally
        {
            if (_accountTables == session) await CloseAccountTablesAsync();
        }
    }

    private async Task MigrateAccountToPhysicalAsync()
    {
        if (_workspace is not { HasPhysicalContent: false } workspace ||
            _accountTables is not { } account || !Current(account) || _mounting || _syncingTables || Assistant.Running ||
            UrbeApp.VaultStorageFactory?.Invoke() is not IManagedNumaFolderHost selected) return;
        if (!await Dialogs.ConfirmAsync("Mover cofre para uma pasta do aparelho?",
            "O Numa vai copiar e conferir notas, anexos e tabelas. Seu cofre original e as alterações pendentes serão mantidos. A pasta escolhida ficará acessível no gerenciador de arquivos.", "Escolher pasta")) return;
        if (!Current(account) || _workspace != workspace || !await ReadyToLeaveWorkspaceAsync()) return;
        var enabled = IsEnabled;
        _mounting = true;
        var stopped = false;
        try
        {
            VaultSnapshot? chosen = null;
            try { chosen = await selected.RestoreManagedNumaFolderAsync(CancellationToken.None); }
            catch (Exception ex) when (!workspace.HasPendingPhysicalMigration && ex is (IOException or UnauthorizedAccessException or System.Text.Json.JsonException))
            { /* choose another parent explicitly, never erase original files */ }
            chosen ??= await selected.PickNewNumaFolderAsync(CancellationToken.None, replaceRemembered: true);
            if (chosen == null || !Current(account) || _workspace != workspace || Assistant.Running || !await ReadyToLeaveWorkspaceAsync()) return;
            IsEnabled = false;
            _copyingPhysicalVault = true;
            ShowLifeNotice("Copiando e conferindo os arquivos do cofre…");
            stopped = true;
            await CloseAccountTablesAsync();
            await Task.Run(() => workspace.MigrateLegacyContentAsync(selected, CancellationToken.None));
            await CompletePhysicalSwitchAsync(workspace, selected, () => ShowVaultAsync(chosen));
            _copyingPhysicalVault = false;
            ShowLifeNotice("Arquivos conferidos na pasta Numa. O cofre original foi mantido.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException or DataStoreException or System.Text.Json.JsonException)
        {
            ShowLifeNotice(stopped ? "Cópia interrompida. O cofre original e as alterações pendentes foram mantidos." :
                "A pasta não pôde ser aberta. Se já existir uma pasta Numa, escolha outro local. O cofre atual foi mantido.", ToastKind.Warning);
        }
        finally
        {
            _copyingPhysicalVault = false;
            IsEnabled = enabled;
            _mounting = false;
            if (stopped) ResumeDeviceLogin();
        }
    }

    // The migration pointer is durable before any visual refresh. Invalidate all
    // old mount and editor authority synchronously; even a failed UI refresh
    // cannot rebind a private Notes path to the now-physical account queue.
    internal Task CompletePhysicalSwitchAsync(NumaWorkspace expected, IUrbeVaultStorage? local, Func<Task> showNewLocal)
    {
        if (_workspace != expected || !expected.HasPhysicalContent)
            throw new IOException("A nova associação física não foi confirmada.");
        RetireStalePhysicalMount(local);
        return showNewLocal();
    }

    private void RetireStalePhysicalMount(IUrbeVaultStorage? local)
    {
        _notesSave?.Stop();
        _notesSave = null;
        _workspace = null;
        _localVault = null;
        _snapshot = null;
        _typedVaultKey = null;
        _vault = local;
        _store = null;
        _library = null;
        _contents.Clear();
        _attachments.Clear();
        ReleaseTypedData();
        // Visual operations follow the authority invalidation, never precede it.
        SelectStorage(local);
        Editor.IsVisible = false;
        LoadHistory(_ => null);
        LoadArea(null);
        Explorer.HomeTitle = Workspace.Title = "Numa";
    }

    private async Task ChooseDeviceFolderAsync()
    {
        if (_localVault == null || !await ReadyToLeaveWorkspaceAsync()) return;
        try
        {
            var workspace = _workspace;
            if (await _localVault.PickAsync() is not { } snapshot || _workspace != workspace) return;
            _device?.RememberSelection(null);
            await ReturnToDeviceAsync(snapshot);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or OperationCanceledException or Ecosystem.Identity.Client.SessionException)
        { ShowLifeNotice("Não foi possível abrir a pasta local.", ToastKind.Warning); }
    }

    private async Task ReturnToDeviceAsync(VaultSnapshot? snapshot = null)
    {
        await CloseAccountTablesAsync();
        if (_workspace == null) return;
        if (_notesSave is { } saves)
        {
            await saves.FlushAsync();
            saves.Stop();
            _notesSave = null;
        }
        SelectStorage(_localVault);
        _workspace = null;
        _localVault = null;
        _snapshot = null;
        _attachments.Clear();
        LoadHistory(_ => null);
        LoadArea(null);
        await LoadAsync([]);
        Explorer.HomeTitle = Workspace.Title = "Numa";
        snapshot ??= _vault == null ? null : await _vault.ReloadAsync() ?? await _vault.RestoreAsync();
        if (snapshot != null) await ShowVaultAsync(snapshot);
    }

    // The native file and queue cannot be committed by a single rename. Keep only the intent
    // before writing the file. Never infer ownership from an untracked note in a local folder.
    private AccountNoteSaveIntent? _intents;
    partial void PrepareAccountNoteWrite(Action<string, string>? captured, string? vaultKey,
        string path, string content, bool created)
    {
        if (captured == null || !AccountNoteJournal.IsTextNote(path) ||
            captured != (created ? AccountNoteCreated : AccountNotePersisted) ||
            vaultKey != _vault?.AtlasVaultSessionKey || _intents == null) return;
        try { _intents.Begin(path, content, created || _failedJournalWrites.GetValueOrDefault(path)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            // Local writing can still proceed. Preserve its outcome separately from the queue.
            ShowLifeNotice("Não foi possível reservar a gravação para sincronização.", ToastKind.Warning);
        }
    }

    partial void BindAccountNotes(TypedSyncAccountSession session)
    {
        if (session.Notes is not { } notes || _workspace is not { } workspace) return;
        var intents = _intents = new AccountNoteSaveIntent(workspace.Queue, workspace.Owner);
        AccountNoteCreated = (path, text) => Persist(path, text, true);
        AccountNotePersisted = (path, text) => Persist(path, text, false);
        Editor.GetNoteSyncState = (path, text) =>
        {
            if (!Current(session) || _failedJournalWrites.ContainsKey(path)) return AccountNoteStatus.Error;
            if (notes.IsSending(path, text)) return AccountNoteStatus.Syncing;
            return notes.Inspect(path, text) switch
            {
                AccountNoteJournalStatus.Pending when _networkSignal.Offline => AccountNoteStatus.Offline,
                AccountNoteJournalStatus.Pending => AccountNoteStatus.Pending,
                AccountNoteJournalStatus.Confirmed => AccountNoteStatus.Confirmed,
                AccountNoteJournalStatus.Error when notes.WaitingForTransport(path) => AccountNoteStatus.Offline,
                AccountNoteJournalStatus.Error => AccountNoteStatus.Error,
                AccountNoteJournalStatus.Conflict => AccountNoteStatus.Conflict,
                _ => AccountNoteStatus.LocalOnly
            };
        };
        Editor.RetryNoteSync = async path =>
        {
            if (!Current(session) || _syncingTables) return;
            if (_failedJournalWrites.TryGetValue(path, out var created) && _contents.TryGetValue(path, out var saved))
            {
                Persist(path, saved, created);
                return;
            }
            if (_workspace != null && notes.TryGetConflict(path, out var remote))
            {
                if (remote.Deleted)
                    ShowLifeNotice("A nota foi removida em outro aparelho. Esta versão local foi preservada.", ToastKind.Warning);
                else
                {
                    var copy = AccountNoteJournal.ConflictPath(remote.Revision);
                    if (_contents.TryGetValue(copy, out var content) && SyncRevision.HashContent(content) == remote.ContentHash)
                    {
                        Editor.Open(new CityNote(copy, content));
                        ShowLifeNotice(ConflictAuthor(remote.Author));
                    }
                    else ShowLifeNotice("A cópia em conflito foi movida. A revisão está preservada no diário.", ToastKind.Warning);
                }
                return;
            }
            await SyncAccountTablesAsync(session, automatic: false);
        };
        notes.SendingChanged += RefreshSending;
        _stopNoteUpdates = () => notes.SendingChanged -= RefreshSending;
        try
        {
            foreach (var group in intents.Pending().GroupBy(write => write.Path, StringComparer.Ordinal))
            {
                if (!_contents.TryGetValue(group.Key, out var saved)) continue;
                if (group.FirstOrDefault(attempt => attempt.Matches(saved)) is { } match)
                    Persist(match.Path, saved, match.Created);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        { ShowLifeNotice("Não foi possível recuperar a gravação interrompida. Os arquivos locais foram mantidos.", ToastKind.Warning); }
        Editor.RefreshNoteSyncStatus();

        void RefreshSending() => Dispatcher.UIThread.Post(() =>
        {
            if (Current(session)) Editor.RefreshNoteSyncStatus();
        });
        void Persist(string path, string text, bool created)
        {
            if (!Current(session)) return;
            created |= _failedJournalWrites.GetValueOrDefault(path);
            try
            {
                session.SaveNote(path, text, created);
                if (intents.Pending().FirstOrDefault(write => write.Path == path && write.Matches(text)) is { } match)
                    intents.Complete(match);
                _failedJournalWrites.Remove(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
                or ArgumentException or DataStoreException)
            {
                _failedJournalWrites[path] = created;
                ShowLifeNotice("Salvo neste aparelho. Não foi possível gravar a fila de sincronização.", ToastKind.Warning);
            }
            Editor.RefreshNoteSyncStatus();
            UpdateAccountPresentation();
        }
    }

    private Action? _stopNoteUpdates;
    private void DetachAccountNotes()
    {
        if (_stopNoteUpdates == null) return; // This lease owns only the hooks that it registered.
        _stopNoteUpdates();
        _stopNoteUpdates = null;
        StopAccountWakeup();
        _failedAttempts = _quietChecks = 0;
        _failedJournalWrites.Clear();
        _intents = null;
        AccountNoteCreated = AccountNotePersisted = null;
        Editor.GetNoteSyncState = (_, _) => AccountNoteStatus.LocalOnly;
        Editor.RetryNoteSync = null;
        Editor.RefreshNoteSyncStatus();
    }

    partial void StopAccountWakeup()
    {
        StopInitialActivationRetry();
        _noteRetry?.Cancel();
        _noteRetry = null;
    }

    partial void NoteSyncStarting(TypedSyncAccountSession session)
    {
        StopAccountWakeup();
        _receivedNote = false;
        if (session.HasPending) _quietChecks = 0;
    }

    partial void NoteSyncFinished(TypedSyncAccountSession session, bool interrupted, bool tablesChanged)
    {
        if (session.Notes == null) return;
        Editor.RefreshNoteSyncStatus();
        if (tablesChanged) RefreshAfterTableForm();
        if (tablesChanged || _receivedNote) _quietChecks = 0;
        if (!interrupted)
        {
            _failedAttempts = 0;
            Interlocked.Increment(ref _successfulAccountChecks);
        }
        if (TableResumePaused || _networkSignal.Offline || _noteRetry != null || UrbeApp.ActiveView != this) return;

        // One lease-bound wake-up for both cases. With no server notifications, check
        // remote changes only on a visible account with a default network. Back off
        // on quiet pulls and transport failures. Commits and reconnects run immediately.
        TimeSpan delay;
        if (interrupted && session.HasPending)
        {
            delay = TimeSpan.FromSeconds(2 << _failedAttempts);
            _failedAttempts = Math.Min(_failedAttempts + 1, 5);
        }
        else
        {
            if (!_networkSignal.Connected) return;
            var reading = Editor.IsVisible || AccountTables?.IsVisible == true;
            delay = TimeSpan.FromSeconds(3 << Math.Min(_quietChecks, reading ? 2 : 4));
            _quietChecks = Math.Min(_quietChecks + 1, 4);
        }
        _noteRetry = CancellationTokenSource.CreateLinkedTokenSource(_grantEnd);
        _ = RetryAfterAsync(session, _noteRetry, delay);
    }

    private async Task RetryAfterAsync(TypedSyncAccountSession session, CancellationTokenSource source, TimeSpan delay)
    {
        try
        {
            await Task.Delay(delay, source.Token);
            if (source.IsCancellationRequested || !Current(session) || _noteRetry != source ||
                TableResumePaused || _networkSignal.Offline || UrbeApp.ActiveView != this) return;
            _noteRetry = null;
            RequestAccountResume?.Invoke();
        }
        catch (OperationCanceledException) when (source.IsCancellationRequested) { }
        finally
        {
            if (_noteRetry == source) _noteRetry = null;
            source.Dispose();
        }
    }

    private bool ApplyAccountNote(NumaWorkspace workspace, SyncDelta delta, NoteSyncState? known, bool conflict, CancellationToken ct)
    {
        // The worker owns the journal. All editor, vault and tab checks stay on the dispatcher.
        ct.ThrowIfCancellationRequested();
        return Dispatcher.UIThread.InvokeAsync<bool>(() =>
            ApplyAccountNoteDeltaAsync(delta, known, conflict, ct, () => _workspace == workspace,
                () => _receivedNote = true)).GetAwaiter().GetResult();
    }
}
