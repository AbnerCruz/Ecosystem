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
#if URBE_P25_NETWORK_CHECK
    private sealed class NativeTableSignal : ITableConnectivity
    {
        public event Action? Restored;
        public void Notify() => Restored?.Invoke();
    }

    private readonly NativeTableSignal _networkSignal = new();
    public void NotifyTableNetworkAvailable() => _networkSignal.Notify();
#endif

    private string? _typedVaultKey;
    private TypedSyncAccountSession? _accountTables;
    private CancellationTokenRegistration _accountEnd;
    private CancellationToken _grantEnd;
    private Task _tablesDrain = Task.CompletedTask;
    private long _tablesGeneration;
    private bool _syncingTables;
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
        _grantEnd = grantEnd;
        BindAccountNotes(session);
        _accountEnd = grantEnd.Register(() =>
        {
            _ = session.DisposeAsync();
            Dispatcher.UIThread.Post(() =>
            {
                if (_accountTables != session) return;
                if (session.Notes != null)
                {
                    ShowLifeNotice("Acesso ao cofre não confirmado. Sincronização suspensa. As edições locais foram mantidas.", ToastKind.Warning);
#if NUMA_IDENTITY_PILOT
                    _ = RetireWorkspaceAsync(session);
                    return;
#endif
                }
                _ = CloseAccountTablesAsync();
            });
        });
#if URBE_P25_NETWORK_CHECK
        connectivity ??= _networkSignal;
#endif
        if ((connectivity != null || sendOnCommit) && Current(session))
        {
            // A callback may run off-thread or arrive after unsubscription. Never retarget it.
            int scheduled = 0;
            void RequestResume()
            {
                if (grantEnd.IsCancellationRequested || Interlocked.Exchange(ref scheduled, 1) != 0) return;
                Dispatcher.UIThread.Post(() => TryResume(true));
            }
            void TryResume(bool vaultReady)
            {
                bool active = vaultReady && UrbeApp.ActiveView == this && Current(session) && !TableResumePaused;
                // One hint per lease, including while waiting. Never inspect the queue during a sync.
                if (active && (_syncingTables || _refreshingFromDisk ||
                    (AccountTables?.Table.HasCellDraft == true && session.HasPending)))
                {
                    _deferredReconnect = TryResume;
                    return;
                }
                // Consume before starting. Only a new signal can request another attempt.
                Volatile.Write(ref scheduled, 0);
                if (active && CaptureAccountTableResume() is { } resume) _ = resume();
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
    partial void EndVaultAccount();
    partial void BindAccountNotes(TypedSyncAccountSession session);
    partial void NoteSyncFinished(TypedSyncAccountSession session, bool interrupted);
    partial void NoteSyncStarting(TypedSyncAccountSession session);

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
        _syncingTables = false;
        RemoveAccountPanel();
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
                        () => Current(session) && version == _panelVersion && !_syncingTables), SyncOpenTablesAsync) { ZIndex = 3 };
                    AccountTables.Table.Changed += () => Dispatcher.UIThread.Post(() =>
                    {
                        if (Current(session) && session.Notes != null) RefreshAfterTableForm();
                    });
                    AccountTables.Table.CellEditEnded += () => { if (Current(session)) ResumeDeferredReconnect(); };
                }
                var panel = AccountTables;
                panel.SetSyncText("Espaço da Conta Abi. Alterações ficam na fila deste aparelho até sincronizar.");
                if (!_stage.Children.Contains(panel)) _stage.Children.Add(panel);
                panel.IsVisible = true;
                return Task.CompletedTask;
            }),
            new DialogItem("Sincronizar tabelas da conta", Detail: "Enviar pendências e consultar o espaço", Run: SyncOpenTablesAsync)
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

    private async Task SyncAccountTablesAsync(TypedSyncAccountSession session, bool automatic, bool checkRemote = false)
    {
        if (!Current(session) || _syncingTables || (automatic && (TableResumePaused || _refreshingFromDisk ||
            (!checkRemote && !session.HasPending)))) return;
        var panel = AccountTables;
        if (panel?.Table.HasCellDraft == true)
        {
            if (!automatic) ShowLifeNotice("Confirme a edição da célula antes de sincronizar.", ToastKind.Warning);
            return;
        }
        if (panel != null) panel.Table.IsEnabled = false;
        _syncingTables = true;
        var interrupted = true;
        NoteSyncStarting(session);
        try
        {
            var result = await session.SyncAsync();
            if (!Current(session)) return;
            interrupted = result.Interrupted;
            if (result.Interrupted || result.OtherSpace || result.Error != null || result.Rejected > 0 || result.Pending > 0)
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
            if (_accountTables == session) _syncingTables = false;
            if (panel != null && AccountTables == panel && Current(session))
            {
                panel.Table.IsEnabled = true;
                panel.Table.Refresh();
            }
            if (Current(session)) NoteSyncFinished(session, interrupted);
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
