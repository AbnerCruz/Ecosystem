using Urbe.Core.Data.Typed;
using Urbe.Core.Sync;

namespace Urbe.Client;

/// <summary>
/// Internal provisioning boundary: the issuer/subject and the origin/instance/space must be verified together
/// before constructing this grant. ReadVerifiedToken must be bound to that same session and Sync audience,
/// fail closed on replacement/revocation, and honor cancellation. This type performs no OIDC discovery.
/// </summary>
internal sealed record ProvisionedTypedSyncSession(TypedSyncAccountScope Scope, Uri Origin,
    Func<CancellationToken, string?> ReadVerifiedToken, BoundDocuments? Documents = null);

internal sealed record BoundDocuments(string Queue, string Owner, string VaultId, string HistoryGeneration,
    Func<SyncDelta, NoteSyncState?, bool, CancellationToken, bool> Apply, IPhysicalTypedSnapshotStorage? PhysicalStorage = null,
    HttpMessageHandler? DataHandler = null);

/// <summary>
/// One account lease over a dedicated app-private queue. The host must await disposal before activating a
/// replacement lease or reopening the vault in another mode. No network service is inferred from app settings.
/// </summary>
internal sealed class TypedSyncAccountSession : IAsyncDisposable
{
    private readonly object _gate = new();
    private readonly SemaphoreSlim _serial = new(1);
    private readonly CancellationTokenSource _lifetime = new();
    private readonly TypedSyncAccountScope _scope;
    private readonly SyncedTypedDataStore _store;
    private readonly HttpClient _http;
    private readonly HttpSyncAuthority _authority;
    private Task? _stopping;
    private bool _readingWhileOpen;
    private readonly BoundDocuments? _documents;
    private readonly PhysicalTablePublicationLoop? _physicalTables;
    private readonly object _physicalGate = new();
    internal string? PhysicalTablesStatus => _physicalTables?.Status;
    internal event Action? PhysicalTablesChanged;
    internal AccountNoteJournal? Notes { get; }
    internal AccountAttachmentJournal? Attachments { get; }
    internal Func<string, CancellationToken, byte[]?>? ReadAttachment { get; set; }
    internal Func<string, byte[], CancellationToken, bool>? ApplyAttachment { get; set; }
    private event Action? NoteCommitted;

    public TypedSyncAccountSession(string privateQueueDirectory, ProvisionedTypedSyncSession provisioned)
    {
        ArgumentNullException.ThrowIfNull(provisioned);
        ArgumentNullException.ThrowIfNull(provisioned.ReadVerifiedToken);
        ArgumentNullException.ThrowIfNull(provisioned.Scope);
        var origin = provisioned.Origin;
        if (origin is not { IsAbsoluteUri: true } || origin.Scheme != Uri.UriSchemeHttps ||
            origin.Host.Length == 0 || origin.UserInfo.Length != 0 ||
            origin.PathAndQuery != "/" || origin.Fragment.Length != 0)
            throw new ArgumentException("Origem HTTPS provisionada inválida.", nameof(provisioned));

        _scope = provisioned.Scope;
        _store = SyncedTypedDataStore.OpenForAccount(privateQueueDirectory, _scope);
        try
        {
            _http = OpenTransport(origin, provisioned.Documents?.VaultId, provisioned.Documents?.HistoryGeneration,
                provisioned.Documents?.DataHandler);
            try
            {
                if (provisioned.Documents is { } documents)
                {
                    Notes = new AccountNoteJournal(Path.Combine(documents.Queue, "notes"),
                        documents.Owner + "/" + documents.HistoryGeneration);
                    Attachments = new AccountAttachmentJournal(Path.Combine(documents.Queue, "attachments"),
                        documents.Owner + "/" + documents.HistoryGeneration);
                    _documents = documents;
                    if (documents.PhysicalStorage is { PhysicalSnapshotIdentity: { } identity } physical)
                    {
                        _physicalTables = new PhysicalTablePublicationLoop(new PhysicalTableSnapshotPublisher(physical,
                            identity, Path.Combine(documents.Queue, "physical-tables", "receipt.json")));
                        _physicalTables.Changed += () => PhysicalTablesChanged?.Invoke();
                        _store.Committed += QueuePhysicalTables;
                    }
                }
                _authority = new HttpSyncAuthority(_http, _scope.Space, ReadToken, _lifetime.Token);
            }
            catch { _http.Dispose(); throw; }
        }
        catch { _store.Dispose(); _lifetime.Dispose(); throw; }

        QueuePhysicalTables();

        string ReadToken()
        {
            _lifetime.Token.ThrowIfCancellationRequested();
            var token = provisioned.ReadVerifiedToken(_lifetime.Token);
            _lifetime.Token.ThrowIfCancellationRequested();
            return !string.IsNullOrWhiteSpace(token) ? token : throw new IOException("Sessão de sincronização indisponível.");
        }
    }

    internal static HttpClient OpenTransport(Uri origin, string? vault, string? generation, HttpMessageHandler? handler)
    {
        var http = handler == null
            ? new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
            : new HttpClient(handler, disposeHandler: false);
        try
        {
            http.BaseAddress = origin;
            http.Timeout = TimeSpan.FromSeconds(10);
            if (vault != null)
            {
                http.DefaultRequestHeaders.Add("X-Numa-Vault", vault);
                http.DefaultRequestHeaders.Add("X-Numa-History", generation);
            }
            return http;
        }
        catch { http.Dispose(); throw; }
    }

    private void QueuePhysicalTables()
    {
        if (_physicalTables == null || _lifetime.IsCancellationRequested) return;
        lock (_physicalGate)
        {
            if (_lifetime.IsCancellationRequested) return;
            try { _physicalTables.Queue(_store.PortableSnapshot()); }
            catch (Exception ex) when (ex is IOException or DataStoreException or InvalidOperationException)
            { _physicalTables.MarkCaptureFailed(); }
        }
    }

    internal async Task<bool> FlushPhysicalTablesAsync(CancellationToken token)
    {
        if (_physicalTables == null) return true;
        // Retry a previous capture or provider failure from the still-private committed data.
        // The UI need not wait indefinitely for a concurrent pull or slow provider.
        await Task.Run(QueuePhysicalTables).WaitAsync(token).ConfigureAwait(false);
        return await _physicalTables.DrainAsync(token).ConfigureAwait(false);
    }

    // UI transactions must never wait on a network request or escape with a store reference.
    internal T OnDevice<T>(Func<ITypedDataStore, T> operation)
    {
        // A passive pull must not lock the open grid for the duration of an HTTP exchange.
        // The store serializes its own commits and applies deltas under the same store lock.
        var exclusive = _serial.Wait(0);
        try
        {
            lock (_gate)
            {
                if (_stopping != null || (!exclusive && !_readingWhileOpen)) throw Unavailable();
                return operation(_store);
            }
        }
        finally { if (exclusive) _serial.Release(); }
    }

    internal static DataStoreException Unavailable() =>
        new(DataErrorCode.Io, "Tabela da conta indisponível. Abra novamente pelo cofre.");

    internal bool HasPending => _store.PendingCount > 0 || Notes?.HasPending == true || Attachments?.PendingCount > 0;
    internal event Action? Committed
    {
        add { _store.Committed += value; NoteCommitted += value; }
        remove { _store.Committed -= value; NoteCommitted -= value; }
    }

    // A local save must not wait on HTTP. The journal locks only its own durable transitions.
    internal void SaveNote(string path, string text, bool created)
    {
        lock (_gate)
        {
            if (_stopping != null || Notes == null) throw Unavailable();
            Notes.Save(path, text, created);
        }
        if (Notes.HasPending) NoteCommitted?.Invoke();
    }

    internal Task SaveAttachmentAsync(NoteSaveAttempt intent, byte[] bytes) => Task.Run(() =>
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_stopping != null || Attachments == null, this);
            Attachments!.Saved(intent, bytes);
        }
        NoteCommitted?.Invoke();
    });

    public Task<TypedSyncSummary> SyncAsync(bool readingWhileOpen = false) => Run(() =>
    {
        // One worker, bearer check and cancellation scope for all record types.
        var complete = Notes?.Sync(_authority, (delta, known, conflict) =>
            _documents!.Apply(delta, known, conflict, _lifetime.Token), _lifetime.Token) ?? true;
        _lifetime.Token.ThrowIfCancellationRequested();
        TypedSyncSummary summary;
        try { summary = _store.SyncForAccount(_authority, _scope); }
        finally { QueuePhysicalTables(); }
        if (!summary.Interrupted && !summary.OtherSpace && Attachments is { } files &&
            ReadAttachment is { } read && ApplyAttachment is { } apply)
        {
            var ct = _lifetime.Token;
            complete &= files.Sync(_authority, path => read(path, ct), (path, bytes) => apply(path, bytes, ct), ct);
            summary = summary with { Pending = summary.Pending + files.PendingCount, Rejected = summary.Rejected + files.RejectedCount };
        }
        return complete ? summary : summary with { Interrupted = true };
    }, readingWhileOpen);

    internal Task<int> CopyFirstTablesAsync(FileTypedDataStore.BackupTables backup, CancellationToken grant) =>
        Run(() =>
        {
            using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(grant, _lifetime.Token);
            return _store.CopyFirstTables(backup, _scope, lifetime.Token);
        });

    /// <summary>Run a short local operation inside the lease. Do not retain store references or reenter the lease.</summary>
    public Task<T> RunLocalAsync<T>(Func<ITypedDataStore, T> operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        return Run(() => operation(_store));
    }

    private async Task<T> Run<T>(Func<T> operation, bool readingWhileOpen = false)
    {
        await _serial.WaitAsync().ConfigureAwait(false);
        try
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_stopping is not null, this);
                _readingWhileOpen = readingWhileOpen;
            }
            return await Task.Run(operation, _lifetime.Token).ConfigureAwait(false);
        }
        finally
        {
            lock (_gate) _readingWhileOpen = false;
            _serial.Release();
        }
    }

    public ValueTask DisposeAsync()
    {
        lock (_gate)
            return new ValueTask(_stopping ??= Task.Run(StopAsync));
    }

    private async Task StopAsync()
    {
        try { await _lifetime.CancelAsync().ConfigureAwait(false); }
        finally
        {
            await _serial.WaitAsync().ConfigureAwait(false);
            try
            {
                _store.Committed -= QueuePhysicalTables;
                lock (_physicalGate)
                {
                    // All sync operations have drained; capture the final committed state
                    // even though the network lease has ended. This never reopens authority.
                    if (_physicalTables != null)
                    {
                        try { _physicalTables.Queue(_store.PortableSnapshot()); }
                        catch (Exception ex) when (ex is IOException or DataStoreException or InvalidOperationException)
                        { _physicalTables.MarkCaptureFailed(); }
                    }
                }
                try { if (_physicalTables != null) await _physicalTables.CompleteAsync().ConfigureAwait(false); }
                finally
                {
                    try { _store.Dispose(); }
                    finally { _http.Dispose(); _lifetime.Dispose(); }
                }
            }
            finally { _serial.Release(); }
        }
    }
}
