using System.Security.Cryptography;
using System.Text;
using Avalonia.Threading;
using Urbe.Client.Ui;
using Urbe.Core.Data.Typed;
using Urbe.Core.Sync;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Urbe.Client.Tests")]

namespace Urbe.Client;

public sealed partial class MainView
{
    private string? _typedVaultKey;
    private TypedSyncAccountSession? _accountTables;
    private CancellationTokenRegistration _accountEnd;
    private CancellationToken _grantEnd;
    private Task _tablesDrain = Task.CompletedTask;
    private long _tablesGeneration;
    private bool _syncingTables;
    private long _panelVersion;
    internal TypedDataPanel? AccountTables { get; private set; }

    // Trusted host only. A live, verified offline edit grant for this exact vault is mandatory.
    // A session end, account replacement or grant withdrawal must cancel the supplied lifetime.
    internal async Task<bool> BindAccountTablesAsync(string vaultKey, ProvisionedTypedSyncSession grant,
        CancellationToken grantEnd)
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
            session = new TypedSyncAccountSession(queue, grant with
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
        _accountEnd = grantEnd.Register(() =>
        {
            _ = session.DisposeAsync();
            Dispatcher.UIThread.Post(() =>
            {
                if (_accountTables == session) _ = CloseAccountTablesAsync();
            });
        });
        return Current(session);
    }

    private bool Current(TypedSyncAccountSession session) =>
        session == _accountTables && !_grantEnd.IsCancellationRequested && _typedVaultKey != null &&
        _snapshot is { IsReadOnly: false } && _typedVaultKey == _vault?.AtlasVaultSessionKey;

    internal Task CloseAccountTablesAsync()
    {
        Dispatcher.UIThread.VerifyAccess();
        ++_tablesGeneration;
        _accountEnd.Unregister();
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
                var panel = AccountTables ??= new TypedDataPanel(new AccountTableStore(session,
                    () => Current(session) && version == _panelVersion && !_syncingTables), SyncOpenTablesAsync) { ZIndex = 3 };
                panel.SetSyncText("Espaço da Conta Eco. Alterações ficam na fila deste aparelho até sincronizar.");
                if (!_stage.Children.Contains(panel)) _stage.Children.Add(panel);
                panel.IsVisible = true;
                return Task.CompletedTask;
            }),
            new DialogItem("Sincronizar tabelas da conta", Detail: "Enviar pendências e consultar o espaço", Run: SyncOpenTablesAsync)
        ];

        async Task SyncOpenTablesAsync()
        {
            if (!Current(session) || _syncingTables) return;
            var panel = AccountTables;
            if (panel?.Table.HasCellDraft == true)
            {
                ShowLifeNotice("Confirme a edição da célula antes de sincronizar.", ToastKind.Warning);
                return;
            }
            if (panel != null) panel.Table.IsEnabled = false;
            _syncingTables = true;
            try
            {
                var result = await session.SyncAsync();
                if (!Current(session)) return;
                if (result.Interrupted || result.OtherSpace || result.Error != null || result.Rejected > 0)
                    ShowLifeNotice($"Sincronização incompleta. Pendentes: {result.Pending}. Recusadas: {result.Rejected}.", ToastKind.Warning);
                else ShowLifeNotice($"Tabelas da conta: {result.Applied} aplicadas, {result.Pending} pendentes.");
            }
            catch (Exception ex) when (ex is IOException or HttpRequestException or DataStoreException or OperationCanceledException or ObjectDisposedException)
            {
                if (Current(session)) ShowLifeNotice("Não foi possível sincronizar as tabelas da conta.", ToastKind.Warning);
            }
            finally
            {
                if (_accountTables == session) _syncingTables = false;
                if (panel != null && AccountTables == panel && Current(session))
                {
                    panel.Table.IsEnabled = true;
                    panel.Table.Refresh();
                }
            }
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
