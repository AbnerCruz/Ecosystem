using System.Net;
using System.Threading.Channels;
using Avalonia.Threading;
using Urbe.Core;
using Urbe.Core.Sync;

namespace Urbe.Client;

/// <summary>Where the UI-owned objects (<c>NoteLibrary</c>, <c>DocumentStore</c>, the editor) may be touched from. Implemented by the Avalonia dispatcher.</summary>
public interface ISyncUiThread
{
    /// <summary>Runs <paramref name="work"/> on the UI thread and returns its result (or throws its exception) to the caller, which must not be the UI thread waiting on something that needs the worker.</summary>
    T Invoke<T>(Func<T> work);

    /// <summary>Runs <paramref name="work"/> on the UI thread later; never blocks.</summary>
    void Post(Action work);
}

public sealed class AvaloniaSyncUiThread : ISyncUiThread
{
    public T Invoke<T>(Func<T> work) => Dispatcher.UIThread.CheckAccess() ? work() : Dispatcher.UIThread.Invoke(work);
    public void Post(Action work) => Dispatcher.UIThread.Post(work, DispatcherPriority.Background);
}

/// <summary>No UI thread (tests and tools with no window): calls run on the caller's thread, one at a time.</summary>
public sealed class InlineSyncUiThread : ISyncUiThread
{
    private readonly object _gate = new();
    public T Invoke<T>(Func<T> work) { lock (_gate) return work(); }
    public void Post(Action work) => ThreadPool.QueueUserWorkItem(_ => { lock (_gate) work(); });
}

/// <summary>A change from the server cannot be applied right now (the note is open in the editor); it is tried again, not an error.</summary>
public sealed class NoteSyncDeferredException(string message) : IOException(message);

/// <summary>
/// The vault as the engine sees it when the engine runs off the UI thread: every call is done on the UI thread, one call at a time,
/// so the library, the store and the editor keep their single owner. <paramref name="changed"/> runs on the UI thread after a note
/// was written or removed by sync.
/// </summary>
public sealed class UiThreadSyncVault(ISyncVault inner, ISyncUiThread ui, Action? changed = null) : ISyncVault
{
    public SyncLocalNote? Find(string noteId) => ui.Invoke(() => inner.Find(noteId));

    public void Put(SyncLocalNote note) => ui.Invoke(() => { inner.Put(note); changed?.Invoke(); return 0; });

    public void Remove(string noteId) => ui.Invoke(() => { inner.Remove(noteId); changed?.Invoke(); return 0; });
}

/// <summary>Remembers why the last call to the server failed, so the coordinator can tell "no connection" from "the token is wrong".</summary>
public sealed class ObservedSyncAuthority(ISyncAuthority inner) : ISyncAuthority, ISyncRecordAuthority
{
    private volatile Exception? _last;
    public Exception? LastFailure => _last;

    public SyncPushResult Push(SyncPushRequest request)
    {
        try { var r = inner.Push(request); _last = null; return r; }
        catch (Exception e) { _last = e; throw; }
    }

    public SyncPullPage Pull(string? cursor, int limit)
    {
        try { var r = inner.Pull(cursor, limit); _last = null; return r; }
        catch (Exception e) { _last = e; throw; }
    }

    /// <summary>The record face is there only when the authority behind has it; without it the asset engine is never built (NoteSyncHost checks the type, and so does this).</summary>
    private ISyncRecordAuthority Records => inner as ISyncRecordAuthority ?? throw new NotSupportedException("O servidor de sincronização não leva pastas e anexos.");
    public bool CarriesRecords => inner is ISyncRecordAuthority;

    public long MaxBodyBytes()
    {
        try { var r = Records.MaxBodyBytes(); _last = null; return r; }
        catch (Exception e) when (e is not NotSupportedException) { _last = e; throw; }
    }

    public RecordPushResult PushRecord(RecordPush push)
    {
        try { var r = Records.PushRecord(push); _last = null; return r; }
        catch (Exception e) when (e is not NotSupportedException) { _last = e; throw; }
    }

    public RecordPage PullRecords(string recordType, string? cursor, int limit)
    {
        try { var r = Records.PullRecords(recordType, cursor, limit); _last = null; return r; }
        catch (Exception e) when (e is not NotSupportedException) { _last = e; throw; }
    }
}

/// <summary>Tuning of <see cref="NoteSyncCoordinator"/>; the defaults are the product's, tests shorten them.</summary>
public sealed class NoteSyncOptions
{
    /// <summary>How long after the last change a sync starts by itself.</summary>
    public TimeSpan Debounce { get; init; } = TimeSpan.FromSeconds(3);
    /// <summary>A change never waits longer than this for the sync to start, however much is typed meanwhile.</summary>
    public TimeSpan MaxWait { get; init; } = TimeSpan.FromSeconds(30);
    /// <summary>Waits before trying again after the server could not be reached, then the last one again and again.</summary>
    public IReadOnlyList<TimeSpan> RetryDelays { get; init; } = [TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(5)];
    /// <summary>How long to wait before trying again when the note a change touches is open in the editor.</summary>
    public TimeSpan DeferredRetry { get; init; } = TimeSpan.FromSeconds(10);
    public int PageSize { get; init; } = 50;
    /// <summary>Records per page when listing folders and attachment manifests.</summary>
    public int AssetPageSize { get; init; } = 50;
}

/// <summary>
/// The one worker of a vault's sync. The engine, its journal and its authority are used by this worker only, one command at a time
/// (reconcile, sync, acknowledge); the UI never calls them. What belongs to the UI (the library, the store, the editor) is touched
/// only through <see cref="ISyncUiThread"/>, one short call at a time, so the UI thread is never held for a network call and never
/// waits for this worker. See SYNC.md, "Threads".
/// <para>
/// Automatic syncs: a debounce after a change (<see cref="NotifyChanged"/>), at once on <see cref="NotifyResume"/>, once when
/// started, and a retry with growing waits when the server could not be reached. Being offline is a state ("N alterações para
/// enviar · sem conexão"), never a message. A wrong token, address or space is an error shown in the status, not retried until
/// the person acts (or resumes the app). Nothing here pops up anything.
/// </para>
/// </summary>
public sealed class NoteSyncCoordinator
{
    private enum Kind { Reconcile, Sync, Acknowledge, TypedChanged }
    private sealed record Work(Kind Kind, TaskCompletionSource<NoteSyncStatus>? Done = null);

    private readonly NoteSyncHost _host;
    private readonly ObservedSyncAuthority _net;
    private readonly ISyncUiThread _ui;
    private readonly NoteSyncOptions _options;
    private readonly NoteSyncDeviceStore? _device;
    private readonly string? _vaultKey;
    private readonly Func<DateTimeOffset> _now;
    private readonly Channel<Work> _work = Channel.CreateUnbounded<Work>(new UnboundedChannelOptions { SingleReader = true });
    private readonly Timer _timer;
    private readonly Task _loop;
    private int _reconcileQueued, _syncQueued, _stopped, _vaultChanges;
    private DateTimeOffset? _armedSince;
    // worker-only state
    private HashSet<Guid> _acknowledged = [];
    private bool _syncing, _offline;
    private string? _error, _deferred;
    private DateTimeOffset? _lastSyncedAt;
    private int _failures;
    private Exception? _lastException;   // the last failure said in the status, whole (read by the emulator laboratory's log)
    private volatile NoteSyncStatus _status = NoteSyncStatus.Off;

    /// <param name="host">The vault's sync host, built with <see cref="Vault"/> as its engine vault and <paramref name="net"/> as its authority.</param>
    /// <param name="after">A previous coordinator of the same vault that must have stopped first (two engines never share one journal).</param>
    public NoteSyncCoordinator(NoteSyncHost host, ObservedSyncAuthority net, ISyncUiThread ui, NoteSyncOptions? options = null,
        NoteSyncDeviceStore? device = null, string? vaultKey = null, Task? after = null, Func<DateTimeOffset>? now = null)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _net = net ?? throw new ArgumentNullException(nameof(net));
        _ui = ui ?? throw new ArgumentNullException(nameof(ui));
        _options = options ?? new NoteSyncOptions();
        _device = device;
        _vaultKey = vaultKey;
        _now = now ?? (() => DateTimeOffset.UtcNow);
        _timer = new Timer(_ => Enqueue(Kind.Sync), null, Timeout.Infinite, Timeout.Infinite);
        _loop = Task.Run(() => RunAsync(after));
    }

    /// <summary>The vault to give <see cref="NoteSyncHost"/> for a host that runs this coordinator: calls on the UI thread; <paramref name="changed"/> runs after each note sync wrote or removed.</summary>
    public static Func<FolderSyncVault, ISyncVault> Vault(ISyncUiThread ui, Action? changed = null) => folder => new UiThreadSyncVault(folder, ui, changed);

    /// <summary>The latest status; safe to read from any thread.</summary>
    public NoteSyncStatus Status => _status;

    /// <summary>The status changed. Raised on the UI thread.</summary>
    public event Action<NoteSyncStatus>? StatusChanged;

    /// <summary>A sync wrote or removed notes in the vault, so the host shows them. Raised on the UI thread, after the cycle.</summary>
    public event Action? VaultChanged;

    /// <summary>The typed tables to sync after notes, folders and attachments (null: none open). Read on the worker thread.</summary>
    public Func<SyncedTypedDataStore?>? TypedData { get; set; }

    /// <summary>The server and space that this coordinator's authority talks to; the typed tables belong to one (null: they do not sync).</summary>
    public Func<string?>? TypedDataSpace { get; set; }

    /// <summary>A sync brought typed data from another device, or refused some. Raised on the UI thread, after the cycle.</summary>
    public event Action? TypedDataChanged;

    /// <summary>The worker finished (stopped).</summary>
    public Task Stopped => _loop;

    /// <summary>Counts what sync wrote or removed; the host's <see cref="Vault"/> callback calls it.</summary>
    public void NoteVaultChanged() => Interlocked.Increment(ref _vaultChanges);

    /// <summary>The notes changed (a save, a rename, a delete): recorded by the worker, then a sync follows after the debounce.</summary>
    public void NotifyChanged()
    {
        if (_stopped == 1) return;
        if (Interlocked.Exchange(ref _reconcileQueued, 1) == 0) _work.Writer.TryWrite(new Work(Kind.Reconcile));
    }

    /// <summary>A typed table changed or was opened: a sync follows after the debounce, as for a note (notes need no reconcile for it).</summary>
    public void NotifyTypedDataChanged()
    {
        if (_stopped == 1) return;
        _work.Writer.TryWrite(new Work(Kind.TypedChanged));
    }

    /// <summary>The app came back to the foreground: sync now (what waited offline goes out, what others did comes in).</summary>
    public void NotifyResume()
    {
        if (_stopped == 1) return;
        Enqueue(Kind.Sync);
    }

    /// <summary>"Sincronizar agora": a sync now, whatever the wait; the status after it.</summary>
    public Task<NoteSyncStatus> SyncNowAsync()
    {
        var done = new TaskCompletionSource<NoteSyncStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (_stopped == 1 || !_work.Writer.TryWrite(new Work(Kind.Sync, done))) done.TrySetResult(_status);
        return done.Task;
    }

    /// <summary>The person saw the conflicts: the status stops announcing them (the conflict copies stay as notes).</summary>
    public void AcknowledgeConflicts()
    {
        if (_stopped == 1) return;
        _work.Writer.TryWrite(new Work(Kind.Acknowledge));
    }

    /// <summary>Stops after the command in progress. The vault's journal is already durable; nothing is lost.</summary>
    public Task StopAsync()
    {
        if (Interlocked.Exchange(ref _stopped, 1) == 0)
        {
            _timer.Change(Timeout.Infinite, Timeout.Infinite);
            _work.Writer.TryComplete();
        }
        return _loop;
    }

    // ---------------------------------------------------------------- the worker

    private void Enqueue(Kind kind)
    {
        if (_stopped == 1) return;
        if (kind == Kind.Sync && Interlocked.Exchange(ref _syncQueued, 1) == 1) return;
        _work.Writer.TryWrite(new Work(kind));
    }

    private async Task RunAsync(Task? after)
    {
        if (after is not null) { try { await after.ConfigureAwait(false); } catch { /* it failed on its own; the journal is what counts */ } }
        try
        {
            if (_vaultKey is not null && _device is not null) { try { _acknowledged = [.. _device.Acknowledged(_vaultKey)]; } catch (IOException) { } }
            Guarded(ReconcileNow);
            Publish();
            Enqueue(Kind.Sync);   // once when the vault opens: what others did meanwhile comes in
            await foreach (var work in _work.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                try
                {
                    switch (work.Kind)
                    {
                        case Kind.Reconcile:
                            Interlocked.Exchange(ref _reconcileQueued, 0);
                            if (Guarded(ReconcileNow) > 0) ArmAuto(_options.Debounce);
                            Publish();
                            break;
                        case Kind.Sync:
                            Interlocked.Exchange(ref _syncQueued, 0);
                            Cycle();
                            break;
                        case Kind.Acknowledge:
                            Acknowledge();
                            break;
                        case Kind.TypedChanged:
                            ArmAuto(_options.Debounce);
                            Publish();   // a row saved in a table is waiting from now on, not from the next cycle
                            break;
                    }
                }
                catch (Exception e)
                {
                    // the worker outlives a failure of one command: it is said in the status, and the journal is as it was
                    _syncing = false;
                    _lastException = e; _error = Readable(e);
                    Publish();
                }
                work.Done?.TrySetResult(_status);
            }
        }
        finally
        {
            _timer.Dispose();
            // whoever still waits for a sync gets the status as it is
            while (_work.Reader.TryRead(out var rest)) rest.Done?.TrySetResult(_status);
        }
    }

    /// <summary>Takes the notes on the UI thread and records what changed. Returns how many operations were recorded.</summary>
    private int ReconcileNow()
    {
        var documents = _ui.Invoke(_host.Documents);
        var recorded = _host.Reconcile(documents);
        // folders (empty ones too) and attachments: the vault is listed, one short UI call at a time; only a file whose stamp changed is read
        if (_host.Assets is { } assets) recorded += assets.Reconcile();
        return recorded;
    }

    private int Guarded(Func<int> action)
    {
        try { return action(); }
        catch (Exception e) when (e is IOException or InvalidDataException or InvalidOperationException or SyncJournalCorruptException or SyncJournalVersionException)
        {
            _lastException = e; _error = Readable(e);
            return 0;
        }
    }

    private void Cycle()
    {
        _timer.Change(Timeout.Infinite, Timeout.Infinite);
        _armedSince = null;
        _syncing = true;
        _error = null;
        Publish();
        bool retry = false;
        try
        {
            ReconcileNow();
            var (push, pull) = _host.Engine.Sync(_options.PageSize);
            // folders and attachments follow the notes (a renamed folder's notes have moved by then); a note failure stops the cycle first
            (AssetPushSummary Push, AssetPullSummary? Pull)? assetResult = null;
            if (!push.Interrupted && pull is not { Interrupted: true } && _host.Assets is { } assets) assetResult = assets.Sync(_options.AssetPageSize);
            var interrupted = push.Interrupted || pull is { Interrupted: true } || assetResult is { Push.Interrupted: true } || assetResult is { Pull.Interrupted: true };
            // typed tables (ADR-0055) last: their transactions are independent of notes and folders
            if (!interrupted && _net.CarriesRecords && TypedData?.Invoke() is { } typed && TypedDataSpace?.Invoke() is { } space)
            {
                TypedSyncSummary? typedResult = null;
                try { typedResult = typed.Sync(_net, space, _options.AssetPageSize); }
                catch (ObjectDisposedException) { }   // the table was closed meanwhile; its journal keeps everything for the next opening
                if (typedResult is { Pulled: > 0 } or { Rejected: > 0 } or { OtherSpace: true }) _ui.Post(() => TypedDataChanged?.Invoke());
                interrupted = typedResult is { Interrupted: true };
            }
            if (interrupted)
            {
                retry = Classify(_net.LastFailure);
            }
            else
            {
                _offline = false;
                _deferred = null;
                _failures = 0;
                _lastSyncedAt = _now();
            }
        }
        catch (NoteSyncDeferredException e)
        {
            _deferred = e.Message;
            _offline = false;
            _failures = 0;
            _timer.Change(_options.DeferredRetry, Timeout.InfiniteTimeSpan);
        }
        catch (SyncProtocolException e)
        {
            _error = "O servidor respondeu de um jeito que o Numa não entende (" + e.Message + "). Nada foi perdido; as alterações continuam guardadas e serão enviadas quando isso for resolvido.";
        }
        catch (System.Net.WebException e)
        {
            // Android's own HTTP handler says a lost connection this way ("unexpected end of stream" while the server is down), and a
            // WebException is an InvalidOperationException: it was taken for a fault and never tried again (seen on the emulator, #1109).
            // It is a connection that failed: offline, and tried again like any other
            _lastException = e;
            retry = Classify(e);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException or SyncJournalCorruptException or SyncJournalVersionException)
        {
            _lastException = e; _error = Readable(e);
            retry = e is IOException or InvalidDataException;
        }
        catch (Exception e) when (e is not (NotSupportedException or ObjectDisposedException or OperationCanceledException))
        {
            // a failure this client does not know by type (another platform's own network exception): it is said, and the sync is
            // tried again later like a lost connection, so what waits goes out by itself (before, the worker stood still until a change)
            _lastException = e; _error = Readable(e);
            retry = true;
        }
        finally
        {
            _syncing = false;
        }
        if (retry) { var delay = _options.RetryDelays[Math.Min(_failures, _options.RetryDelays.Count - 1)]; _failures++; _timer.Change(delay, Timeout.InfiniteTimeSpan); }
        Publish();
        if (Interlocked.Exchange(ref _vaultChanges, 0) > 0) _ui.Post(() => VaultChanged?.Invoke());
    }

    /// <summary>Reads why the server call failed. True when trying again later makes sense.</summary>
    private bool Classify(Exception? failure)
    {
        _deferred = null;
        if (failure is HttpRequestException { StatusCode: { } code })
        {
            switch (code)
            {
                case HttpStatusCode.Unauthorized:
                    _error = "O servidor não aceitou o token (401). Confira o token em Sincronização.";
                    return false;
                case HttpStatusCode.Forbidden:
                    _error = "O token não tem permissão para gravar neste espaço (403). Peça um token com acesso de escrita ou confira o espaço.";
                    return false;
                case HttpStatusCode.NotFound:
                    _error = "O servidor não achou o espaço, ou o token não tem acesso a ele (404). Confira o endereço e o nome do espaço em Sincronização.";
                    return false;
                default:
                    _offline = true;
                    _deferred = "O servidor está com problema agora (" + (int)code + "). O Numa tenta de novo sozinho.";
                    return true;
            }
        }
        _offline = true;   // no answer, timeout, no network: the changes wait, nothing is wrong
        return true;
    }

    private void Acknowledge()
    {
        var seen = _host.Engine.Operations.Where(o => o.Status is SyncOperationStatus.Conflict or SyncOperationStatus.Rejected).Select(o => o.OpId)
            .Concat(AssetAttention().Select(a => a.Id)).ToList();
        foreach (var id in seen) _acknowledged.Add(id);
        if (_vaultKey is not null && _device is not null)
        {
            try { _device.Acknowledge(_vaultKey, seen); }
            catch (IOException e) { _error = Readable(e); }
        }
        Publish();
    }

    private void ArmAuto(TimeSpan wait)
    {
        var now = _now();
        _armedSince ??= now;
        // typing without a pause never keeps a change from being sent: after MaxWait the running timer is left alone
        if (now - _armedSince > _options.MaxWait) return;
        _timer.Change(wait, Timeout.InfiniteTimeSpan);
    }

    /// <summary>What folders and attachments want the person to know: notices, refused operations, attachments over the server's maximum. Id is what "Já vi" remembers.</summary>
    private List<(Guid Id, string Message)> AssetAttention()
    {
        if (_host.Assets is not { } assets) return [];
        var list = assets.Notices.Select(n => (n.Id, n.Message)).ToList();
        foreach (var o in assets.Operations.Where(o => o.Status is AssetOpStatus.TooLarge or AssetOpStatus.Rejected or AssetOpStatus.Conflict))
            list.Add((o.OpId, o.Status == AssetOpStatus.Conflict ? "O servidor tinha outra versão de “" + o.Path + "”; a sua foi guardada numa cópia." : o.Outcome ?? "Não foi possível sincronizar “" + o.Path + "”."));
        return list;
    }

    /// <summary>Table transactions still waiting in the open table's journal (ADR-0055): a cycle can finish with them there, as when the tables belong to another space.</summary>
    private int TypedPending()
    {
        try { return TypedData?.Invoke()?.PendingCount ?? 0; }
        catch (ObjectDisposedException) { return 0; }
    }

    /// <summary>Why table changes keep waiting after a cycle that finished: the tables belong to another space, so they never go (null otherwise).</summary>
    private string? TypedOtherSpace()
    {
        try { return TypedData?.Invoke() is { BoundToOtherSpace: true, PendingCount: > 0 } ? SyncedTypedDataStore.OtherSpaceMessage : null; }
        catch (ObjectDisposedException) { return null; }
    }

    private void Publish()
    {
        var ops = _host.Engine.Operations;
        var assetOps = _host.Assets?.Operations ?? [];
        var pending = ops.Count(o => o.Status == SyncOperationStatus.Pending) + assetOps.Count(o => o.Status == AssetOpStatus.Pending) + TypedPending();
        var noteConflicts = ops.Count(o => o.Status is SyncOperationStatus.Conflict or SyncOperationStatus.Rejected && !_acknowledged.Contains(o.OpId));
        var assetAttention = AssetAttention().Where(a => !_acknowledged.Contains(a.Id)).ToList();
        var conflicts = noteConflicts + assetAttention.Count;
        var problems = _host.Problems;
        // "Tudo sincronizado" is a claim about the server: it needs one cycle that completed, and no recorded-but-unread change waiting in the queue
        NoteSyncStatus status;
        if (_syncing) status = new NoteSyncStatus(NoteSyncPhase.Syncing, pending, conflicts, null, _lastSyncedAt);
        else if (_error is not null) status = new NoteSyncStatus(NoteSyncPhase.Error, pending, conflicts, _error, _lastSyncedAt, _offline);
        else if (conflicts > 0)
            status = new NoteSyncStatus(NoteSyncPhase.Conflict, pending, conflicts,
                (noteConflicts > 0 ? "O servidor tinha outro texto numa nota. O seu texto foi guardado numa cópia chamada “… (conflito …)”; abra as duas e fique com o que quiser. " : "")
                + string.Join(" ", assetAttention.Take(2).Select(a => a.Message)) + (assetAttention.Count > 2 ? " (e mais " + (assetAttention.Count - 2) + ")" : ""), _lastSyncedAt, _offline);
        else if (pending > 0 || _offline || _deferred is not null || _lastSyncedAt is null || _reconcileQueued == 1)
            status = new NoteSyncStatus(NoteSyncPhase.Pending, pending, 0, _deferred ?? (_offline ? "Sem conexão com o servidor. As alterações estão guardadas e seguem quando a conexão voltar." : null) ?? TypedOtherSpace(), _lastSyncedAt, _offline);
        else status = new NoteSyncStatus(NoteSyncPhase.UpToDate, 0, 0, problems.Count > 0 ? "Não foi possível registrar: " + string.Join("; ", problems.Take(3)) : null, _lastSyncedAt);
        if (status == _status) return;
        _status = status;
        _ui.Post(() => StatusChanged?.Invoke(status));
    }

    private static string Readable(Exception e) => e switch
    {
        SyncJournalCorruptException => "O diário de sincronização deste vault está corrompido. Uma cópia foi guardada em .urbe/sync; desligue e ligue a sincronização para recomeçar.",
        SyncJournalVersionException => "O diário de sincronização é de uma versão mais nova do Numa. Atualize o app para sincronizar este vault.",
        _ => "A sincronização parou: " + e.Message
    };
}
