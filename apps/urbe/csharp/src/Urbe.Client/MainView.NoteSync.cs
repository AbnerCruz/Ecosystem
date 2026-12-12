using Urbe.Core;
using Urbe.Core.Assistant;
using Urbe.Core.Sync;

namespace Urbe.Client;

/// <summary>
/// Opt-in note sync of the open vault (SYNC.md). Off by default: <see cref="NoteSync"/> is null unless this vault's
/// <c>.urbe/sync/settings.json</c> turned it on, and then nothing below runs.
/// <para>
/// Two modes, never mixed in one vault session. With <b>no server configured</b> (sync on, no connection, no injected authority)
/// the host only records changes in the journal, on the UI thread, offline: nothing leaves the UI thread. With a server, a single
/// <see cref="NoteSyncCoordinator"/> worker owns the engine and talks to the server; the UI only tells it that notes changed.
/// </para>
/// </summary>
public sealed partial class MainView
{
    private NoteSyncHost? _noteSync;
    private NoteSyncCoordinator? _syncCoordinator;
    private Task? _syncStopping;
    private NoteSyncStatus _syncStatus = NoteSyncStatus.Off;

    /// <summary>The authority this vault's sync talks to when set (tests, tools); otherwise the one the saved connection builds.</summary>
    public ISyncAuthority? SyncAuthority { get; set; }

    /// <summary>Builds the authority for a saved connection; the default speaks the eco-sync wire contract over HTTP (<see cref="HttpSyncAuthority"/>).</summary>
    public Func<NoteSyncConnection, ISyncAuthority>? SyncAuthorityFactory { get; set; }

    /// <summary>Where this device keeps the server, space and token of each vault: private app data, never the vault. Defaults to the Assistente's folder.</summary>
    public IAssistantStorage? SyncDeviceStorage { get; set; }

    /// <summary>How the worker reaches the UI thread (Avalonia's dispatcher).</summary>
    public ISyncUiThread SyncUiThread { get; set; } = new AvaloniaSyncUiThread();

    /// <summary>The waits of the automatic sync; the product's defaults unless a test shortens them.</summary>
    public NoteSyncOptions SyncOptions { get; set; } = new();

    /// <summary>The sync of the open vault, or null when the person did not turn it on.</summary>
    public NoteSyncHost? NoteSync => _noteSync;

    /// <summary>The coordinator (the worker) when a server is configured, else null.</summary>
    public NoteSyncCoordinator? SyncCoordinator => _syncCoordinator;

    /// <summary>What the sync is doing, as the Explorer shows it.</summary>
    public NoteSyncStatus SyncStatus => _syncStatus;

    private NoteSyncDeviceStore SyncDevice =>
        _syncDevice ??= new NoteSyncDeviceStore(SyncDeviceStorage ??= UrbeApp.AssistantFolder is { } folder ? new FolderAssistantStorage(folder) : new MemoryAssistantStorage());
    private NoteSyncDeviceStore? _syncDevice;

    private string? SyncVaultKey => _vault?.AtlasVaultSessionKey is { } identity ? ReaderSessionCatalog.VaultKey(identity) : null;

    /// <summary>The server and space of the running sync, which the typed tables are bound to (they never sync to another).</summary>
    private string? _syncSpaceName;

    private ISyncAuthority? ResolveSyncAuthority()
    {
        _syncSpaceName = null;
        if (SyncAuthority is { } injected) { _syncSpaceName = "injected"; return injected; }
        if (SyncVaultKey is not { } key) return null;
        NoteSyncConnection? connection;
        try { connection = SyncDevice.Load(key); }
        catch (IOException) { return null; }
        if (connection is null) return null;
        _syncSpaceName = connection.BaseAddress + "|" + connection.Space;
        if (SyncAuthorityFactory is { } factory) return factory(connection);
        var http = new HttpClient { BaseAddress = connection.BaseAddress, Timeout = TimeSpan.FromSeconds(30) };
        return new HttpSyncAuthority(http, connection.Space, () => connection.Token);
    }

    /// <summary>Stops the sync worker of this view, if any. Safe to call twice; what was recorded is already durable in the journal.</summary>
    private void StopNoteSyncWorker()
    {
        if (_syncCoordinator is not { } coordinator) return;
        _syncStopping = coordinator.StopAsync();
        _syncCoordinator = null;
        _noteSync = null;
    }

    private void StartNoteSync()
    {
        // the previous worker (another opening of the same vault, or this one turned off) stops first: one engine per journal
        if (_syncCoordinator is { } old) { _syncStopping = old.StopAsync(); _syncCoordinator = null; }
        _noteSync = null;
        if (_vault is null || _library is null || _snapshot is null || _snapshot.IsReadOnly || _snapshot.RecoveredFromJournal || _notesReadOnly) { PublishSyncStatus(NoteSyncStatus.Off); return; }
        try
        {
            if (!NoteSyncSettings.IsEnabled(_vault.OpenSyncStorage() ?? new MemoryAssistantStorage())) { PublishSyncStatus(NoteSyncStatus.Off); return; }
            if (ResolveSyncAuthority() is { } authority)
            {
                var observed = new ObservedSyncAuthority(authority);
                NoteSyncCoordinator? coordinator = null;
                var ui = SyncUiThread;
                _noteSync = NoteSyncHost.TryOpen(_vault, _library, () => _trash, observed,
                    folder => new UiThreadSyncVault(new SyncVaultBridge(folder, this), ui, () => coordinator?.NoteVaultChanged()),
                    folder => new UiThreadAssetVault(folder, ui, () => coordinator?.NoteVaultChanged()));
                if (_noteSync is null) { PublishSyncStatus(NoteSyncStatus.Off); return; }
                _noteSync.Engine.ReviewScope = _syncSpaceName;
                coordinator = _syncCoordinator = new NoteSyncCoordinator(_noteSync, observed, ui, SyncOptions, SyncDevice, SyncVaultKey, _syncStopping);
                _syncStopping = null;
                coordinator.StatusChanged += status => { if (_syncCoordinator == coordinator) PublishSyncStatus(status); };
                coordinator.VaultChanged += () => { if (_syncCoordinator == coordinator) AfterSyncChangedNotes(); };
                AttachTypedDataSync(coordinator);
                PublishSyncStatus(new NoteSyncStatus(NoteSyncPhase.Pending));
                return;
            }
            _noteSync = NoteSyncHost.TryOpen(_vault, _library, () => _trash, null);
            _noteSync?.Reconcile();
            PublishSyncStatus(_noteSync is null ? NoteSyncStatus.Off : new NoteSyncStatus(NoteSyncPhase.Pending, _noteSync.Engine.Operations.Count(o => o.Status == SyncOperationStatus.Pending), Detail: "Falta escolher o servidor em Sincronização."));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException)
        {
            _noteSync = null;
            PublishSyncStatus(NoteSyncStatus.Off);
            ShowLifeNotice("A sincronização das notas não pôde ser aberta e ficou desligada: " + ex.Message, Ui.ToastKind.Warning);
        }
    }

    /// <summary>The notes changed: with sync on, what changed is recorded (by the worker when a server is set, else here, durable and offline). A failure is said, never lost silently.</summary>
    private void ReconcileNoteSync()
    {
        if (_syncCoordinator is { } coordinator) { coordinator.NotifyChanged(); return; }
        if (_noteSync is not { } sync) return;
        try { sync.Reconcile(); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException)
        {
            ShowLifeNotice("Não foi possível registrar a mudança para sincronizar: " + ex.Message, Ui.ToastKind.Warning);
        }
    }

    /// <summary>The app is in the foreground again: with sync on and a server set, a sync starts now.</summary>
    private void ResumeNoteSync() => _syncCoordinator?.NotifyResume();

    private void PublishSyncStatus(NoteSyncStatus status)
    {
        _syncStatus = status;
        var (text, color) = status.Phase switch
        {
            NoteSyncPhase.Off => ((string?)null, UrbeTheme.Text3),
            NoteSyncPhase.Syncing => (status.Label, UrbeTheme.Accent),
            NoteSyncPhase.UpToDate => (status.Label, UrbeTheme.Ok),
            NoteSyncPhase.Conflict => (status.Label, UrbeTheme.Warn),
            NoteSyncPhase.NeedsReview => (status.Label, UrbeTheme.Warn),
            NoteSyncPhase.Error => (status.Label, UrbeTheme.Danger),
            _ => (status.Label, UrbeTheme.Text3)
        };
        Explorer.SetSyncLine(text, color);
        SyncStatusChanged?.Invoke(status);
    }

    /// <summary>The sync status changed (on the UI thread).</summary>
    public event Action<NoteSyncStatus>? SyncStatusChanged;

    /// <summary>The worker wrote or removed notes: the Explorer and the Área de trabalho show them.</summary>
    private void AfterSyncChangedNotes()
    {
        _notesShown = null;
        RefreshNotes();
        _graphBoard?.Canvas.InvalidateVisual();
    }

    /// <summary>
    /// The note the worker is about to change by sync is open in the editor: it waits (the engine keeps the old cursor and applies the
    /// page again), so a change from the server never replaces text the person is looking at or has not saved.
    /// </summary>
    private void GuardAgainstOpenNote(params string?[] paths)
    {
        foreach (var path in paths)
            if (path is not null && (Editor.Tabs.Contains(path) || Editor.IsVisible && Editor.Current?.Path == path))
                throw new NoteSyncDeferredException("A nota “" + System.IO.Path.GetFileNameWithoutExtension(path) + "” está aberta no editor. A mudança que veio do servidor entra quando você a fechar.");
    }

    /// <summary>The vault the engine sees when a worker runs it: the folder vault, plus what the host keeps beside it (the shown text of each note). Runs on the UI thread only.</summary>
    private sealed class SyncVaultBridge(FolderSyncVault folder, MainView view) : ISyncVault
    {
        public SyncLocalNote? Find(string noteId) => folder.Find(noteId);

        public void Put(SyncLocalNote note)
        {
            var before = view._store?.Get(note.NoteId) is { } d && d.Id == note.NoteId ? d.Path : null;
            view.GuardAgainstOpenNote(before, note.Path);
            folder.Put(note);
            if (view._store?.Get(note.NoteId) is { } after)
            {
                if (before is not null && before != after.Path) view._contents.Remove(before);
                view._contents[after.Path] = after.Content;
            }
        }

        public void Remove(string noteId)
        {
            var before = view._store?.Get(noteId) is { } d && d.Id == noteId ? d.Path : null;
            view.GuardAgainstOpenNote(before);
            folder.Remove(noteId);
            if (before is not null) view._contents.Remove(before);
        }
    }

    // ---------------------------------------------------------------- Sincronização (settings)

    /// <summary>"Sincronização" in Configurações: turn it on for this vault, choose the server and token, see the state, sync now.</summary>
    public Task ShowSyncSettingsAsync() => Dialogs.SyncAsync(new SyncSettingsHost(this));

    /// <summary>Applies what the person chose in Sincronização; the message to show when it cannot be, else null.</summary>
    public string? ApplySyncSettings(bool enabled, string url, string space, string token)
    {
        if (_vault is null || _vault.OpenSyncStorage() is not { } storage) return "Abra a pasta do vault para sincronizar as notas.";
        if (_snapshot is null || _snapshot.IsReadOnly || _snapshot.RecoveredFromJournal || _notesReadOnly) return "Este vault está protegido (somente leitura); a sincronização não pode ser ligada.";
        var key = SyncVaultKey;
        if (key is null) return "Este vault não tem identidade neste aparelho.";
        try
        {
            if (enabled)
            {
                var saved = SyncDevice.Load(key);
                var effective = string.IsNullOrWhiteSpace(token) ? saved?.Token ?? "" : token.Trim();
                if (NoteSyncConnection.Problem(url, space, effective) is { } problem) return problem;
                SyncDevice.Save(key, new NoteSyncConnection(url.Trim(), space.Trim(), effective));
            }
            NoteSyncSettings.Set(storage, enabled);
        }
        catch (IOException e) { return e.Message; }
        StartNoteSync();
        return null;
    }

    private sealed class SyncSettingsHost(MainView view) : INoteSyncSettingsHost
    {
        public bool Available => view._vault?.OpenSyncStorage() is not null && view._snapshot is { IsReadOnly: false, RecoveredFromJournal: false } && !view._notesReadOnly;
        public bool Enabled => view._noteSync is not null;
        public NoteSyncConnection? Connection
        {
            get { try { return view.SyncVaultKey is { } key ? view.SyncDevice.Load(key) : null; } catch (IOException) { return null; } }
        }
        public NoteSyncStatus Status => view._syncStatus;
        public IDisposable WatchStatus(Action changed)
        {
            void Handler(NoteSyncStatus _) => changed();
            view.SyncStatusChanged += Handler;
            return new Watch(() => view.SyncStatusChanged -= Handler);
        }
        private sealed class Watch(Action stop) : IDisposable { public void Dispose() => stop(); }
        public string? Apply(bool enabled, string url, string space, string token) => view.ApplySyncSettings(enabled, url, space, token);
        public async Task SyncNowAsync()
        {
            if (view._syncCoordinator is { } coordinator) await coordinator.SyncNowAsync();
        }
        public void AcknowledgeConflicts() => view._syncCoordinator?.AcknowledgeConflicts();
        public void ForgetConnection()
        {
            if (view.SyncVaultKey is { } key) { try { view.SyncDevice.Forget(key); } catch (IOException) { } }
            if (view._noteSync is not null) view.StartNoteSync();
        }
    }
}

/// <summary>What the Sincronização dialog needs from the host: the facts, the state, and the actions.</summary>
public interface INoteSyncSettingsHost
{
    /// <summary>This vault and device can sync (a vault folder is open, writable, and the storage keeps a sync journal).</summary>
    bool Available { get; }
    bool Enabled { get; }
    /// <summary>The saved connection of this vault on this device (the token included; the dialog never shows it).</summary>
    NoteSyncConnection? Connection { get; }
    NoteSyncStatus Status { get; }
    /// <summary>Calls <paramref name="changed"/> (on the UI thread) whenever the status changes, until the result is disposed.</summary>
    IDisposable WatchStatus(Action changed);
    /// <summary>Saves and applies. A token left empty keeps the saved one. The message to show when it cannot be applied, else null.</summary>
    string? Apply(bool enabled, string url, string space, string token);
    Task SyncNowAsync();
    void AcknowledgeConflicts();
    /// <summary>Removes the server and token of this vault from this device.</summary>
    void ForgetConnection();
}
