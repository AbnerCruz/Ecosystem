using System.Security.Cryptography;
using System.Text;
using Avalonia.Threading;
using Urbe.Client.Ui;
using Urbe.Core.Data.Typed;
using Urbe.Core.Sync;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Urbe.Client.Tests")]

namespace Urbe.Client;

// Optional foreground hint from the host. It supplies no identity, origin or access rights.
internal interface ITableConnectivity
{
    event Action? Restored;
}

public sealed partial class MainView
{
#if URBE_P25_NETWORK_CHECK || NUMA_IDENTITY_PILOT
    private sealed class NativeTableSignal : ITableConnectivity
    {
        // Unknown until Android reports a default network. This never establishes service access.
        private int _state;
        public bool Connected => Volatile.Read(ref _state) > 0;
        public bool Offline => Volatile.Read(ref _state) < 0;
        public event Action? Restored;
        public void Available()
        {
            Volatile.Write(ref _state, 1);
            Restored?.Invoke();
        }
        public void Lost() => Volatile.Write(ref _state, -1);
        public void Stop() => Volatile.Write(ref _state, 0);
    }

    private readonly NativeTableSignal _networkSignal = new();
#if NUMA_IDENTITY_PILOT
    private int _successfulAccountChecks;
#endif
    public void NotifyTableNetworkAvailable()
    {
        _networkSignal.Available();
#if NUMA_IDENTITY_PILOT
        WakeInitialActivation();
        // A connectivity hint can precede the explicit Connect tap. Do not let
        // its delayed UI callback target a new connection or activation intent.
        var seenStartup = AccountStartup;
        var seenDevice = _device;
        var seenGeneration = Volatile.Read(ref _tablesGeneration);
        Dispatcher.UIThread.Post(() =>
        {
            if (UrbeApp.ActiveView == this && _networkSignal.Connected && _accountTables == null &&
                _pendingActivation == null && ReferenceEquals(AccountStartup, seenStartup) && seenStartup.IsCompleted &&
                ReferenceEquals(_device, seenDevice) && seenGeneration == _tablesGeneration)
                ResumeDeviceLogin();
            UpdateAccountPresentation();
        });
#endif
    }
    public void NotifyTableNetworkLost()
    {
        _networkSignal.Lost();
        Dispatcher.UIThread.Post(() =>
        {
#if NUMA_IDENTITY_PILOT
            if (_networkSignal.Offline) StopInitialActivationRetry();
#endif
            Editor.RefreshNoteSyncStatus(); UpdateAccountPresentation();
        });
    }
    public void StopTableNetworkObservation()
    {
        // OnPause/OnDestroy run on the Android UI thread.
        _networkSignal.Stop();
        StopAccountWakeup();
    }
#endif

    private string? _typedVaultKey;
    private TypedSyncAccountSession? _accountTables;
    private CancellationTokenRegistration _accountEnd;
    private CancellationToken _grantEnd;
    private Task _tablesDrain = Task.CompletedTask;
    private long _tablesGeneration;
    private bool _syncingTables;
    private bool _redrawAfterCell;
    private bool _interactivePull;
    private Action? _stopWatchingConnection;
    private Action? RequestAccountResume;
    private Action<bool>? _deferredReconnect;
    internal bool TableResumePaused { get; set; }
    private long _panelVersion;
    internal TypedDataPanel? AccountTables { get; private set; }

    // Trusted host only. A live, verified offline edit grant for this exact vault is mandatory.
    // A session end, account replacement or grant withdrawal must cancel the supplied lifetime.
    internal async Task<bool> BindAccountTablesAsync(string vaultKey, ProvisionedTypedSyncSession grant,
        CancellationToken grantEnd, ITableConnectivity? connectivity = null, bool sendOnCommit = false)
    {
        Dispatcher.UIThread.VerifyAccess();
        var drain = CloseAccountTablesAsync();
        var ticket = _tablesGeneration;
        try { await drain; }
        catch (Exception ex) when (ex is IOException or DataStoreException or UnauthorizedAccessException)
        {
            ShowLifeNotice("A fila anterior não pôde ser fechada com segurança. Reabra o aplicativo.", ToastKind.Warning);
            return false;
        }
        if (ticket != _tablesGeneration || !grantEnd.CanBeCanceled || grantEnd.IsCancellationRequested ||
            string.IsNullOrWhiteSpace(vaultKey) || _typedVaultKey != vaultKey || _vault?.AtlasVaultSessionKey != vaultKey ||
            _snapshot is not { IsReadOnly: false } || _store == null) return false;

        if (grant is not { Scope: { } scope, ReadVerifiedToken: not null, Origin.IsAbsoluteUri: true }) return false;
        var key = System.Text.Json.JsonSerializer.Serialize(new[] { vaultKey, scope.Issuer, scope.Subject,
            scope.ServiceInstance, scope.Space, grant.Origin.AbsoluteUri });
        var root = TypedDataFolder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Urbe", "typed-data");
        var queue = Path.Combine(root, "account-v1", Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))));
        TypedSyncAccountSession session;
        try
        {
            session = new TypedSyncAccountSession(grant.Documents == null ? queue : Path.Combine(grant.Documents.Queue, "tables"), grant with
            {
                ReadVerifiedToken = ct =>
                {
                    if (grantEnd.IsCancellationRequested) return null;
                    var token = grant.ReadVerifiedToken(ct);
                    return grantEnd.IsCancellationRequested ? null : token;
                }
            });
        }
        catch (Exception ex) when (ex is IOException or DataStoreException or UnauthorizedAccessException or ArgumentException)
        {
            ShowLifeNotice("Não foi possível abrir a fila desta conta. As tabelas locais continuam disponíveis.", ToastKind.Warning);
            return false;
        }
        _accountTables = session;
        AccountLeasePresentationChanged();
        session.PhysicalTablesChanged += () => Dispatcher.UIThread.Post(() =>
        {
            if (Current(session)) AccountTables?.SetSyncText(AccountTableLocation(session));
        });
        _grantEnd = grantEnd;
        RecoverNoteMove(session);
        BindAccountNotes(session);
        BindAccountAttachments(session);
        _accountEnd = grantEnd.Register(() =>
        {
            _ = session.DisposeAsync();
            Dispatcher.UIThread.Post(() =>
            {
                if (_accountTables != session) return;
                if (session.Notes != null)
                {
#if NUMA_IDENTITY_PILOT
                    _ = RetireWorkspaceAsync(session);
                    return;
#else
                    ShowLifeNotice("Acesso ao cofre não confirmado. Sincronização suspensa. As edições locais foram mantidas.", ToastKind.Warning);
#endif
                }
                _ = CloseAccountTablesAsync();
            });
        });
#if URBE_P25_NETWORK_CHECK || NUMA_IDENTITY_PILOT
        connectivity ??= _networkSignal;
#endif
        if ((connectivity != null || sendOnCommit) && Current(session))
        {
            // A callback may run off-thread or arrive after unsubscription. Never retarget it.
            int scheduled = 0;
#if NUMA_IDENTITY_PILOT
            int atRequest = 0;
#endif
            void RequestResume()
            {
                if (grantEnd.IsCancellationRequested || Interlocked.Exchange(ref scheduled, 1) != 0) return;
#if NUMA_IDENTITY_PILOT
                atRequest = Volatile.Read(ref _successfulAccountChecks);
#endif
                Dispatcher.UIThread.Post(() => TryResume(true));
            }
            void TryResume(bool vaultReady)
            {
                UpdateAccountPresentation();
                bool active = vaultReady && UrbeApp.ActiveView == this && Current(session) && !TableResumePaused;
                bool checkRemote = false;
#if NUMA_IDENTITY_PILOT
                active &= !_networkSignal.Offline;
                // A successful pass already covered another hint received while it ran.
                // Still drain edits committed in flight, or retry if that pass was interrupted.
                checkRemote = session.Notes != null && _networkSignal.Connected && atRequest == _successfulAccountChecks;
#endif
                // One hint per lease, including while waiting. Never inspect the queue during a sync.
                if (active && (_syncingTables || _refreshingFromDisk ||
                    (AccountTables?.Table.HasCellDraft == true && (checkRemote || session.HasPending))))
                {
                    _deferredReconnect = TryResume;
                    return;
                }
                // Consume before starting. Only a new signal can request another attempt.
                Volatile.Write(ref scheduled, 0);
                if (active && CaptureAccountTableResume(checkRemote) is { } resume) _ = resume();
            }
            // The durable journal signals local commits only. Share the same coalesced resume
            // with connectivity, including draft protection, cancellation and live authorization.
            if (connectivity != null) connectivity.Restored += RequestResume;
            if (sendOnCommit) session.Committed += RequestResume;
            RequestAccountResume = RequestResume;
            _stopWatchingConnection = () =>
            {
                if (connectivity != null) connectivity.Restored -= RequestResume;
                if (sendOnCommit) session.Committed -= RequestResume;
            };
        }
        UpdateAccountPresentation();
        return Current(session);
    }

    private void ResumeDeferredReconnect(bool vaultReady = true)
    {
        // Enter may raise LostFocus inside the grid rebuild. Finish drawing before disabling it for sync.
        if (Interlocked.Exchange(ref _deferredReconnect, null) is { } resume)
            Dispatcher.UIThread.Post(() => resume(vaultReady));
    }

    private bool Current(TypedSyncAccountSession session) =>
        session == _accountTables && !_grantEnd.IsCancellationRequested && _typedVaultKey != null &&
        _snapshot is { IsReadOnly: false } && _typedVaultKey == _vault?.AtlasVaultSessionKey;

    // Implemented only by the private identity composition. Calls disappear from the normal build.
    partial void StartVaultAccount();
    partial void UpdateAccountPresentation();
    partial void AccountLeasePresentationChanged();
    partial void AccountSyncObserved(TypedSyncAccountSession session, TypedSyncSummary? result);
    partial void EndVaultAccount();
    partial void BindAccountNotes(TypedSyncAccountSession session);
    partial void NoteSyncFinished(TypedSyncAccountSession session, bool interrupted, bool tablesChanged);
    partial void NoteSyncStarting(TypedSyncAccountSession session);
    partial void StopAccountWakeup();

    internal Task CloseAccountTablesAsync()
    {
        Dispatcher.UIThread.VerifyAccess();
        ++_tablesGeneration;
        _accountEnd.Unregister();
        EndVaultAccount();
        _stopWatchingConnection?.Invoke();
        _stopWatchingConnection = null;
        RequestAccountResume = null;
        _deferredReconnect = null;
        var session = _accountTables;
        _accountTables = null;
        AccountLeasePresentationChanged();
        _syncingTables = _redrawAfterCell = _interactivePull = false;
        RemoveAccountPanel();
        UpdateAccountPresentation();
        if (session != null) _tablesDrain = session.DisposeAsync().AsTask();
        return _tablesDrain;
    }

    private void RemoveAccountPanel()
    {
        if (AccountTables is not { } panel) return;
        ++_panelVersion;
        AccountTables = null;
        panel.IsVisible = false;
        _stage.Children.Remove(panel);
    }

    internal DialogItem[] AccountTableActions()
    {
        if (_accountTables is not { } session || !Current(session) || _syncingTables) return [];
        return [
            new DialogItem("Tabelas da conta", Detail: "Espaço vinculado a este cofre", Run: () =>
            {
                if (!Current(session) || _syncingTables) return Task.CompletedTask;
                var version = _panelVersion;
                if (AccountTables is null)
                {
                    AccountTables = new TypedDataPanel(new AccountTableStore(session,
                        () => Current(session) && version == _panelVersion && (!_syncingTables || _interactivePull)), SyncOpenTablesAsync) { ZIndex = 3 };
                    AccountTables.Table.Changed += () => Dispatcher.UIThread.Post(() =>
                    {
                        if (Current(session) && session.Notes != null) RefreshAfterTableForm();
                    });
                    AccountTables.Table.CellEditEnded += () =>
                    {
                        if (!Current(session) || version != _panelVersion) return;
                        if (_redrawAfterCell) Dispatcher.UIThread.Post(() =>
                        {
                            if (Current(session) && version == _panelVersion && !_syncingTables &&
                                _redrawAfterCell && AccountTables?.Table is { HasCellDraft: false } grid)
                            {
                                _redrawAfterCell = false;
                                grid.Refresh();
                            }
                        });
                        ResumeDeferredReconnect();
                    };
                }
                var panel = AccountTables;
                panel.SetSyncText(AccountTableLocation(session));
                if (!_stage.Children.Contains(panel)) _stage.Children.Add(panel);
                panel.IsVisible = true;
                return Task.CompletedTask;
            }),
            new DialogItem("Sincronizar tabelas da conta", Detail: session.Notes != null ? "Verificação opcional; a fila também sincroniza automaticamente" : "Enviar pendências e consultar o espaço", Run: SyncOpenTablesAsync)
        ];

        Task SyncOpenTablesAsync() => SyncAccountTablesAsync(session, automatic: false);
    }

    // The disk refresh may replace the vault or the grant while awaiting I/O.
    // Resume only the original lease, never whichever account is current afterwards.
    internal Func<Task>? CaptureAccountTableResume(bool foreground = false)
    {
        if (_accountTables is not { } session || !Current(session) || _syncingTables ||
            TableResumePaused || _refreshingFromDisk) return null;
        var checkRemote = foreground && session.Notes != null;
        if (!checkRemote && !session.HasPending) return null;
        return () => SyncAccountTablesAsync(session, automatic: true, checkRemote);
    }

    private static string AccountTableLocation(TypedSyncAccountSession session) =>
        "Espaço da Conta Abi. Alterações ficam na fila deste aparelho até sincronizar." +
        (session.PhysicalTablesStatus is { } physical ? "\n" + physical : "");

    private async Task SyncAccountTablesAsync(TypedSyncAccountSession session, bool automatic, bool checkRemote = false)
    {
        if (!Current(session) || _syncingTables || (automatic && (TableResumePaused || _refreshingFromDisk ||
            (!checkRemote && !session.HasPending)))) return;
#if NUMA_IDENTITY_PILOT
        if (automatic && _networkSignal.Offline) return;
#endif
        var panel = AccountTables;
        if (panel?.Table.HasCellDraft == true)
        {
            if (!automatic) ShowLifeNotice("Confirme a edição da célula antes de sincronizar.", ToastKind.Warning);
            return;
        }
        var readingWhileOpen = automatic && checkRemote && panel is { IsVisible: true } && !session.HasPending;
        _interactivePull = readingWhileOpen;
        if (!readingWhileOpen && panel != null) panel.Table.IsEnabled = false;
        _syncingTables = true;
        UpdateAccountPresentation();
        TypedSyncSummary? observed = null;
        var interrupted = true;
        var tablesChanged = false;
        NoteSyncStarting(session);
        try
        {
            if (session.Notes != null && _vault is IAccountFileStorage storage)
            {
                try { await storage.VerifyContentAsync(_grantEnd); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    if (Current(session)) ShowLifeNotice("A pasta física do cofre não está disponível. A sincronização foi suspensa.", ToastKind.Warning);
                    return;
                }
                if (!Current(session)) return;
            }
            var result = await session.SyncAsync(readingWhileOpen);
            if (!Current(session)) return;
            observed = result;
            interrupted = result.Interrupted;
            tablesChanged = result.Applied > 0 || result.Rejected > 0;
            if (result.OtherSpace || result.Rejected > 0 || (!readingWhileOpen &&
                (result.Interrupted || result.Error != null || result.Pending > 0)))
                ShowLifeNotice($"Sincronização incompleta. Pendentes: {result.Pending}. Recusadas: {result.Rejected}.", ToastKind.Warning);
            else if (!automatic || (result.Pushed > 0 && result.Applied > 0))
                ShowLifeNotice($"Tabelas da conta: {result.Applied} aplicadas, {result.Pending} pendentes.");
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException or TimeoutException or DataStoreException or OperationCanceledException or ObjectDisposedException or SyncProtocolException or InvalidDataException or UnauthorizedAccessException)
        {
            if (Current(session) && (!automatic || session.Notes == null))
                ShowLifeNotice("Não foi possível sincronizar os dados da conta.", ToastKind.Warning);
        }
        finally
        {
            if (_accountTables == session) _syncingTables = _interactivePull = false;
            if (panel != null && AccountTables == panel && Current(session))
            {
                if (!readingWhileOpen) panel.Table.IsEnabled = true;
                if (!automatic || tablesChanged || _redrawAfterCell || (interrupted && !readingWhileOpen))
                {
                    // A new draft may have started while the remote page was in flight.
                    _redrawAfterCell = panel.Table.HasCellDraft;
                    if (!_redrawAfterCell) panel.Table.Refresh();
                }
            }
            if (Current(session))
            {
                AccountSyncObserved(session, observed);
                NoteSyncFinished(session, interrupted, tablesChanged);
            }
            if (_accountTables == session) ResumeDeferredReconnect();
        }
    }

    // The synchronous grid never owns the queue. Stale controls cannot redirect edits into a new session.
    private sealed class AccountTableStore(TypedSyncAccountSession session, Func<bool> current) : ITypedDataStore
    {
        private T Use<T>(Func<ITypedDataStore, T> action) =>
            current() ? session.OnDevice(action) : throw TypedSyncAccountSession.Unavailable();
        private T Read<T>(Func<ITypedDataStore, T> action, T empty)
        {
            if (!current()) return empty;
            try { return Use(action); }
            catch (DataStoreException) when (!current()) { return empty; }
        }
        public long Seq => Read(s => s.Seq, 0L);
        public IReadOnlyList<TypeDef> Types => Read(s => s.Types, Array.Empty<TypeDef>());
        public TypeDef? GetType(string name) => Read(s => s.GetType(name), null);
        public EntityView? Get(string type, string id) => Read(s => s.Get(type, id), null);
        public IReadOnlyList<EntityView> List(string type) => Read(s => s.List(type), Array.Empty<EntityView>());
        public CommitResult Commit(IReadOnlyList<DataOp> ops) => Use(s => s.Commit(ops));
        public string ExportCanonical() => Use(s => s.ExportCanonical());
        public BackupInfo Backup(string directory) => Use(s => s.Backup(directory));
        public IReadOnlyList<DataOp>? ReadOps(long afterSeq) => Use(s => s.ReadOps(afterSeq));
        public void Dispose() { }
    }
}
