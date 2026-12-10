using Urbe.Core;
using Urbe.Core.Assistant;
using Urbe.Core.Sync;

namespace Urbe.Client;

/// <summary>An authority that is never reachable (IOException): everything recorded stays pending until a real one is given.</summary>
public sealed class UnreachableSyncAuthority : ISyncAuthority
{
    public SyncPushResult Push(SyncPushRequest request) => throw new IOException("Nenhum servidor de sincronização configurado.");
    public SyncPullPage Pull(string? cursor, int limit) => throw new IOException("Nenhum servidor de sincronização configurado.");
}

/// <summary>
/// The host side of opt-in note sync: owns the <see cref="SyncEngine"/> of one open vault and tells it what the person
/// did. <see cref="TryOpen"/> returns null (and touches nothing: no file, no engine, no hashing) unless the vault's
/// settings say sync is on, so a vault that never opted in behaves exactly as before.
/// <para>
/// <see cref="Reconcile"/> is the one hook: called when the notes changed (the host's NotesChanged), it compares the
/// library with what the engine knows and records the difference, durably and offline: a new or edited note
/// (<see cref="SyncEngine.RecordEdit"/>), a pure rename (<see cref="SyncEngine.RecordRename"/>), a note that left the
/// library (<see cref="SyncEngine.RecordDelete"/>). It never calls the network. Only text notes (.md, .markdown, .txt) sync.
/// </para>
/// </summary>
public sealed class NoteSyncHost
{
    private readonly NoteLibrary _library;
    private readonly Dictionary<string, (long Revision, string Path, string Hash)> _seen = new(StringComparer.Ordinal);

    /// <param name="engineVault">What the engine sees as the vault, given the folder one; the default is the folder one itself. A host that
    /// runs the engine off the UI thread passes a wrapper here that does each call on the UI thread (SYNC.md, "Threads").</param>
    /// <param name="engineAssets">The same for the folders and attachments: what the asset engine sees as the vault.</param>
    public NoteSyncHost(IAssistantStorage syncStorage, IUrbeVaultStorage storage, NoteLibrary library, Func<LegacyTrash> trash, ISyncAuthority? authority = null,
        Func<FolderSyncVault, ISyncVault>? engineVault = null, Func<FolderAssetVault, IAssetVault>? engineAssets = null)
    {
        ArgumentNullException.ThrowIfNull(syncStorage);
        _library = library ?? throw new ArgumentNullException(nameof(library));
        Vault = new FolderSyncVault(storage, library, trash);
        Engine = new SyncEngine(syncStorage, engineVault?.Invoke(Vault) ?? Vault, authority ?? new UnreachableSyncAuthority());
        // folders and attachments need the record face of the authority; one that has none (an authority of notes only) syncs notes alone
        if (authority is ISyncRecordAuthority records && authority is not ObservedSyncAuthority { CarriesRecords: false })
        {
            var folderAssets = new FolderAssetVault(storage, library);
            Assets = new AssetSyncEngine(syncStorage, engineAssets?.Invoke(folderAssets) ?? folderAssets, records, Engine.ReplicaId);
        }
    }

    /// <summary>The engine of folders (empty ones too) and attachments, or null when the authority cannot carry them.</summary>
    public AssetSyncEngine? Assets { get; }

    public SyncEngine Engine { get; }
    public FolderSyncVault Vault { get; }

    /// <summary>The notes of the library as they are now (immutable documents). Call it on the thread that owns the library.</summary>
    public IReadOnlyList<UrbeDocument> Documents() => _library.Store.List();

    /// <summary>What <see cref="Reconcile"/> could not record, by note (a note deleted by the authority and edited here, an invalid path...).</summary>
    public IReadOnlyList<string> Problems { get; private set; } = [];

    /// <summary>The host for this vault, or null when sync is off (the default) or the storage cannot sync notes. Reads one small file at most.</summary>
    public static NoteSyncHost? TryOpen(IUrbeVaultStorage storage, NoteLibrary library, Func<LegacyTrash> trash, ISyncAuthority? authority = null,
        Func<FolderSyncVault, ISyncVault>? engineVault = null, Func<FolderAssetVault, IAssetVault>? engineAssets = null)
    {
        ArgumentNullException.ThrowIfNull(storage);
        if (storage.OpenSyncStorage() is not { } syncStorage || !NoteSyncSettings.IsEnabled(syncStorage)) return null;
        return new NoteSyncHost(syncStorage, storage, library, trash, authority, engineVault, engineAssets);
    }

    public static bool IsSyncable(string path) =>
        path.EndsWith(".md", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".markdown", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".txt", StringComparison.OrdinalIgnoreCase);

    /// <summary>Records what changed in the library since the engine last knew it; returns how many operations were recorded.</summary>
    public int Reconcile() => Reconcile(_library.Store.List());

    /// <summary>
    /// The same, from the notes as a caller took them (documents are immutable): a host that runs this off the UI thread takes
    /// the list on the UI thread and gives it here. Call it on the thread that owns the engine only.
    /// </summary>
    public int Reconcile(IReadOnlyList<UrbeDocument> documents)
    {
        ArgumentNullException.ThrowIfNull(documents);
        var recorded = 0;
        var problems = new List<string>();
        var present = new HashSet<string>(StringComparer.Ordinal);
        List<SyncOperation>? ops = null;
        foreach (var doc in documents)
        {
            if (!IsSyncable(doc.Path) || doc.Path.StartsWith(".urbe/", StringComparison.OrdinalIgnoreCase)) continue;
            present.Add(doc.Id);
            if (_seen.TryGetValue(doc.Id, out var seen) && seen.Revision == doc.Revision && seen.Path == doc.Path) continue;
            var hash = SyncRevision.HashContent(doc.Content);
            var known = Engine.Known(doc.Id);
            ops ??= Engine.Operations.ToList();
            var pending = ops.LastOrDefault(o => o.NoteId == doc.Id && o.Status == SyncOperationStatus.Pending);
            var expected = pending?.ResultRevision() ?? known?.Revision;
            if (SyncRevision.OfHash(doc.Path, hash) != expected)
            {
                try
                {
                    var renamedOnly = expected is not null && _seen.TryGetValue(doc.Id, out var before) && before.Hash == hash && before.Path != doc.Path;
                    if (renamedOnly) Engine.RecordRename(doc.Id, doc.Path); else Engine.RecordEdit(doc.Id, doc.Path, doc.Content);
                    recorded++;
                    ops = null;
                }
                catch (Exception e) when (e is InvalidOperationException or ArgumentException)
                {
                    problems.Add(doc.Path + ": " + e.Message);
                    continue; // not marked seen: tried again at the next change
                }
            }
            _seen[doc.Id] = (doc.Revision, doc.Path, hash);
        }
        // a note the engine knows (or has unsent work for) that is no longer in the library was deleted here
        ops = Engine.Operations.ToList();
        var gone = Engine.KnownLiveNoteIds
            .Concat(ops.Where(o => o.Status == SyncOperationStatus.Pending && o.Kind != SyncOperationKind.Delete).Select(o => o.NoteId))
            .Distinct(StringComparer.Ordinal)
            .Where(id => !present.Contains(id) && !ops.Any(o => o.NoteId == id && o.Status == SyncOperationStatus.Pending && o.Kind == SyncOperationKind.Delete))
            .ToList();
        foreach (var id in gone)
        {
            try { Engine.RecordDelete(id); recorded++; _seen.Remove(id); }
            catch (InvalidOperationException e) { problems.Add(id + ": " + e.Message); }
        }
        Problems = problems;
        return recorded;
    }
}
