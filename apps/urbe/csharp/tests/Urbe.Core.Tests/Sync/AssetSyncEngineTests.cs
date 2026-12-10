using System.Text;
using Urbe.Core.Assistant;
using Urbe.Core.Sync;

namespace Urbe.Core.Tests.Sync;

/// <summary>Folders and attachments of the vault in memory: what the host's folder adapter promises, nothing more.</summary>
public sealed class InMemoryAssetVault : IAssetVault
{
    private readonly HashSet<string> _folders = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, byte[]> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _names = new(StringComparer.OrdinalIgnoreCase);
    private int _version;
    private readonly Dictionary<string, int> _versions = new(StringComparer.OrdinalIgnoreCase);
    public int Reads { get; private set; }
    /// <summary>Notes (text files the asset engine never sees), only to make a folder non-empty.</summary>
    public HashSet<string> Notes { get; } = new(StringComparer.OrdinalIgnoreCase);

    private static string Parent(string p) { var i = p.LastIndexOf('/'); return i < 0 ? "" : p[..i]; }
    private void Ensure(string folder) { for (var f = folder; f.Length > 0; f = Parent(f)) { _folders.Add(f); _names[f] = f; } }

    public IReadOnlyList<string> Folders() => _folders.Select(f => _names[f]).OrderBy(f => f, StringComparer.Ordinal).ToList();
    public IReadOnlyList<AssetFileInfo> Files() => _files.Select(kv => new AssetFileInfo(_names[kv.Key], kv.Value.Length, kv.Value.Length + ":" + _versions[kv.Key])).ToList();
    public byte[]? Read(string path) { Reads++; return _files.GetValueOrDefault(path)?.ToArray(); }
    public bool HasFolder(string path) => _folders.Contains(path);
    public void CreateFolder(string path) => Ensure(path);
    public void RenameFolder(string from, string to) { _names[from] = to; }
    public bool RemoveFolderIfEmpty(string path)
    {
        if (!_folders.Contains(path)) return false;
        if (_files.Keys.Any(f => f.StartsWith(path + "/", StringComparison.OrdinalIgnoreCase)) || Notes.Any(f => f.StartsWith(path + "/", StringComparison.OrdinalIgnoreCase))
            || _folders.Any(f => f.StartsWith(path + "/", StringComparison.OrdinalIgnoreCase))) return false;
        _folders.Remove(path);
        return true;
    }
    public void CreateFile(string path, byte[] bytes)
    {
        if (_files.ContainsKey(path)) throw new IOException("Já existe: " + path);
        Ensure(Parent(path));
        _files[path] = bytes.ToArray(); _names[path] = path; _versions[path] = ++_version;
    }
    public void DeleteFile(string path) => _files.Remove(path);
    public void MoveFile(string from, string to)
    {
        if (_files.ContainsKey(to)) throw new IOException("Já existe: " + to);
        var bytes = _files[from]; _files.Remove(from);
        Ensure(Parent(to));
        _files[to] = bytes; _names[to] = to; _versions[to] = ++_version;
    }

    /// <summary>What the person does: puts or changes a file.</summary>
    public void Write(string path, byte[] bytes) { Ensure(Parent(path)); _files[path] = bytes.ToArray(); _names[path] = path; _versions[path] = ++_version; }
    public void Write(string path, string text) => Write(path, Encoding.UTF8.GetBytes(text));
    public bool Has(string path) => _files.ContainsKey(path);
    public byte[] Bytes(string path) => _files[path];
    public IEnumerable<string> FilePaths => _files.Keys.Select(k => _names[k]);
}

public sealed class AssetSyncEngineTests
{
    private sealed class Replica
    {
        public MemoryAssistantStorage Storage { get; } = new();
        public InMemoryAssetVault Vault { get; } = new();
        public AssetSyncEngine Engine { get; private set; }
        private readonly InMemorySyncAuthority _authority;
        public Replica(InMemorySyncAuthority authority) { _authority = authority; Engine = new AssetSyncEngine(Storage, Vault, authority); }
        public void Reopen() => Engine = new AssetSyncEngine(Storage, Vault, _authority);
        public (AssetPushSummary Push, AssetPullSummary? Pull) Sync() { var r = Engine.Sync(); Engine.Reconcile(); return r; }
    }

    private static (InMemorySyncAuthority Authority, Replica A, Replica B) World(long? maxBody = null)
    {
        var authority = new InMemorySyncAuthority();
        if (maxBody is { } m) authority.MaxBody = m;
        return (authority, new Replica(authority), new Replica(authority));
    }

    private static byte[] Bytes(int length, int seed = 7)
    {
        var rng = new Random(seed);
        var b = new byte[length];
        rng.NextBytes(b);
        return b;
    }

    // ---------------------------------------------------------------- folders

    [Fact]
    public void AnEmptyFolderAndItsParentReachTheOtherVault()
    {
        var (auth, a, b) = World();
        a.Vault.CreateFolder("Projetos/Vazia");
        a.Sync();
        b.Sync();
        Assert.True(b.Vault.HasFolder("Projetos"));
        Assert.True(b.Vault.HasFolder("Projetos/Vazia"));
        Assert.Equal(2, auth.RecordsOf(AssetSyncEngine.FolderType));
        // nothing comes back as a new change
        Assert.Equal(0, b.Engine.Reconcile());
        Assert.Equal(0, a.Engine.Reconcile());
    }

    [Fact]
    public void RenamingAFolderIsOneRekeyAndKeepsTheRecord()
    {
        var (auth, a, b) = World();
        a.Vault.CreateFolder("Velha");
        a.Sync(); b.Sync();
        var id = a.Engine.Folders.Single().Key;
        a.Vault.RemoveFolderIfEmpty("Velha");
        a.Vault.CreateFolder("Nova");
        Assert.Equal(1, a.Engine.Reconcile());
        var op = a.Engine.Operations.Single();
        Assert.Equal(RecordPushKind.Rekey, op.Kind);
        Assert.Equal(id, op.Id);
        a.Sync(); b.Sync();
        Assert.True(b.Vault.HasFolder("Nova"));
        Assert.False(b.Vault.HasFolder("Velha"));
        Assert.Equal(["Nova"], auth.LiveKeys(AssetSyncEngine.FolderType));
        Assert.Equal(1, auth.RecordsOf(AssetSyncEngine.FolderType));
    }

    [Fact]
    public void ACaseOnlyRenameOfAFolderIsARename_NotADeleteAndCreate()
    {
        var (auth, a, b) = World();
        a.Vault.CreateFolder("docs");
        a.Sync(); b.Sync();
        a.Vault.RenameFolder("docs", "Docs");
        Assert.Equal(1, a.Engine.Reconcile());
        Assert.Equal(RecordPushKind.Rekey, a.Engine.Operations.Single().Kind);
        a.Sync(); b.Sync();
        Assert.Equal(["Docs"], b.Vault.Folders());
        Assert.Equal(["Docs"], auth.LiveKeys(AssetSyncEngine.FolderType));
    }

    [Fact]
    public void DeletingAnEmptyFolderLeavesATombstoneAndRemovesItElsewhere()
    {
        var (auth, a, b) = World();
        a.Vault.CreateFolder("Temporaria");
        a.Sync(); b.Sync();
        a.Vault.RemoveFolderIfEmpty("Temporaria");
        a.Sync(); b.Sync();
        Assert.False(b.Vault.HasFolder("Temporaria"));
        Assert.Equal(0, auth.RecordsOf(AssetSyncEngine.FolderType));
        Assert.True(auth.Record(AssetSyncEngine.FolderType, a.Engine.Folders.Single().Key)!.Deleted);
    }

    [Fact]
    public void ARemoteDeleteOfAFolderThatStillHoldsFilesKeepsItAndSaysSo()
    {
        var (auth, a, b) = World();
        a.Vault.CreateFolder("Mista");
        a.Sync(); b.Sync();
        b.Vault.Notes.Add("Mista/nota.md");   // here it is no longer empty (a note the other device never saw)
        a.Vault.RemoveFolderIfEmpty("Mista");
        a.Sync(); b.Sync();
        Assert.True(b.Vault.HasFolder("Mista"));                          // kept
        Assert.Contains(b.Engine.Notices, n => n.Message.Contains("Mista") && n.Message.Contains("mantida"));
        // and it goes back up as a folder of its own, so the other device gets it again
        b.Sync(); a.Sync();
        Assert.True(a.Vault.HasFolder("Mista"));
        Assert.Equal(["Mista"], auth.LiveKeys(AssetSyncEngine.FolderType));
    }

    [Fact]
    public void AFolderCreatedAndDeletedBeforeAnySendNeverReachesTheServer()
    {
        var (auth, a, _) = World();
        a.Vault.CreateFolder("Fugaz");
        a.Engine.Reconcile();
        a.Vault.RemoveFolderIfEmpty("Fugaz");
        a.Engine.Reconcile();
        Assert.Empty(a.Engine.Operations);
        a.Sync();
        Assert.Equal(0, auth.RecordPushCalls);
    }

    [Fact]
    public void TheSameFolderCreatedOnTwoDevicesIsOneFolder()
    {
        var (auth, a, b) = World();
        a.Vault.CreateFolder("Comum");
        b.Vault.CreateFolder("Comum");
        a.Sync();
        b.Sync();   // its create is refused as a duplicate key and dropped; the pull adopts the existing record
        a.Sync(); b.Sync();
        Assert.Equal(1, auth.RecordsOf(AssetSyncEngine.FolderType));
        Assert.Empty(b.Engine.Operations);
        Assert.Equal(a.Engine.Folders.Keys.Single(), b.Engine.Folders.Keys.Single());
    }

    // ---------------------------------------------------------------- attachments

    [Fact]
    public void AnAttachmentOfSeveralChunksArrivesIdenticalAndEveryChunkIsContentAddressed()
    {
        var (auth, a, b) = World(maxBody: 4096);   // 3072-byte chunks
        var bytes = Bytes(10_000);
        a.Vault.Write("Fotos/praia.png", bytes);
        a.Sync(); b.Sync();
        Assert.True(b.Vault.Has("Fotos/praia.png"));
        Assert.Equal(bytes, b.Vault.Bytes("Fotos/praia.png"));
        Assert.Equal(1, auth.RecordsOf(AssetSyncEngine.AttachmentType));
        var sha = AttachmentManifest.Hash(bytes);
        Assert.Equal(4, auth.RecordsOf(AttachmentManifest.BlobType(sha)));
        Assert.All(auth.RecordLog.Where(d => d.RecordType == AttachmentManifest.BlobType(sha)), d => Assert.Equal(d.RecordId, AttachmentManifest.Hash(Convert.FromBase64String(d.Body!))));
        // the manifest comes after every chunk in the ordered stream
        var log = auth.RecordLog.ToList();
        Assert.True(log.Last(d => d.RecordType.StartsWith("numa.blob:")).Seq < log.Single(d => d.RecordType == AssetSyncEngine.AttachmentType).Seq);
        Assert.Equal(0, a.Engine.Reconcile());
        Assert.Equal(0, b.Engine.Reconcile());
    }

    [Fact]
    public void AnUploadThatStopsHalfWayIsNeverReferenced_AndResumesWithoutResendingWhatWentUp()
    {
        var (auth, a, b) = World(maxBody: 4096);
        var bytes = Bytes(10_000);
        a.Vault.Write("grande.pdf", bytes);
        auth.DropRecordPushAfter = 2;   // two chunks go up, then the connection drops
        var first = a.Sync();
        Assert.True(first.Push.Interrupted);
        Assert.Equal(0, auth.RecordsOf(AssetSyncEngine.AttachmentType));       // no manifest: nothing references the pieces
        Assert.Equal(2, auth.RecordsOf(AttachmentManifest.BlobType(AttachmentManifest.Hash(bytes))));
        b.Sync();
        Assert.False(b.Vault.Has("grande.pdf"));                                 // the other vault sees nothing, not even a stub
        // the app is closed and opened again; the journal knows how far it got
        a.Reopen();
        auth.DropRecordPushAfter = null;
        var calls = auth.RecordPushCalls;
        a.Sync(); b.Sync();
        Assert.Equal(2 + 1, auth.RecordPushCalls - calls);                       // the other two chunks and the manifest
        Assert.Equal(bytes, b.Vault.Bytes("grande.pdf"));
    }

    [Fact]
    public void ACorruptedDownloadIsNeverWritten()
    {
        var (auth, a, b) = World(maxBody: 4096);
        a.Vault.Write("x.png", Bytes(5000));
        a.Sync();
        auth.CorruptChunksOnPull = true;
        Assert.Throws<SyncProtocolException>(() => b.Engine.Pull());
        Assert.False(b.Vault.Has("x.png"));
        Assert.Empty(b.Engine.Attachments);
        auth.CorruptChunksOnPull = false;   // the same item is applied once the pieces are good
        b.Engine.Pull();
        Assert.True(b.Vault.Has("x.png"));
    }

    [Fact]
    public void ADownloadCutShortWritesNothingAndIsTriedAgain()
    {
        var (auth, a, b) = World(maxBody: 4096);
        a.Vault.Write("y.png", Bytes(9000));
        a.Sync();
        auth.Offline = false;
        // the list comes through; the pieces do not (the server goes away between the two)
        b.Engine.Pull();   // applies it
        Assert.True(b.Vault.Has("y.png"));
        var c = new Replica(auth);
        auth.Offline = true;
        var cut = c.Engine.Pull();
        Assert.True(cut.Interrupted);
        Assert.False(c.Vault.Has("y.png"));
        auth.Offline = false;
        Assert.False(c.Engine.Pull().Interrupted);
        Assert.Equal(b.Vault.Bytes("y.png"), c.Vault.Bytes("y.png"));
    }

    [Fact]
    public void AnAttachmentOverTheServersMaximumIsNotSentAndSaysWhy_AndGoesWhenTheLimitGrows()
    {
        var (auth, a, b) = World(maxBody: 4096);   // 57 chunks of 3072 bytes: 175,104 bytes
        var limit = AttachmentManifest.MaxAttachmentBytes(4096);
        Assert.Equal(57L * 3072, limit);
        a.Vault.Write("pequeno.png", Bytes(1000));
        a.Vault.Write("enorme.mp4", Bytes((int)limit + 1));
        a.Sync(); b.Sync();
        Assert.True(b.Vault.Has("pequeno.png"));
        Assert.False(b.Vault.Has("enorme.mp4"));
        var op = a.Engine.Operations.Single();
        Assert.Equal(AssetOpStatus.TooLarge, op.Status);
        Assert.Contains("enorme.mp4", op.Outcome);
        Assert.Contains("máximo", op.Outcome);
        Assert.Contains("175.104 bytes", op.Outcome);   // the server's maximum, in the message
        Assert.Equal(1, auth.RecordsOf(AssetSyncEngine.AttachmentType));
        Assert.DoesNotContain(auth.RecordLog, d => d.RecordType.StartsWith("numa.blob:") && d.Body is not null && Convert.FromBase64String(d.Body).Length == 0);
        // exactly at the limit goes up; a server with a larger body takes the big one too
        auth.MaxBody = 1024 * 1024;
        a.Sync(); b.Sync();
        Assert.Empty(a.Engine.Operations);
        Assert.Equal(limit + 1, b.Vault.Bytes("enorme.mp4").Length);
    }

    [Fact]
    public void AnAttachmentExactlyAtTheLimitIsSent()
    {
        var (auth, a, b) = World(maxBody: 4096);
        var bytes = Bytes((int)AttachmentManifest.MaxAttachmentBytes(4096));
        a.Vault.Write("limite.bin.png", bytes);
        a.Sync(); b.Sync();
        Assert.Equal(bytes, b.Vault.Bytes("limite.bin.png"));
    }

    [Fact]
    public void RenamingMovingChangingAndDeletingAnAttachment()
    {
        var (auth, a, b) = World(maxBody: 4096);
        var one = Bytes(7000, 1);
        a.Vault.Write("a.png", one);
        a.Sync(); b.Sync();
        // rename: a rekey, no chunks are sent again
        a.Vault.DeleteFile("a.png"); a.Vault.Write("Imagens/b.png", one);
        a.Engine.Reconcile();
        Assert.Equal(RecordPushKind.Rekey, a.Engine.Operations.Single(o => o.Entity == AssetKind.Attachment).Kind);
        var chunkPushes = auth.RecordLog.Count(d => d.RecordType.StartsWith("numa.blob:"));
        a.Sync(); b.Sync();
        Assert.False(b.Vault.Has("a.png"));
        Assert.Equal(one, b.Vault.Bytes("Imagens/b.png"));
        Assert.Equal(chunkPushes, auth.RecordLog.Count(d => d.RecordType.StartsWith("numa.blob:")));
        // change of content at the same path
        var two = Bytes(5000, 2);
        a.Vault.Write("Imagens/b.png", two);
        a.Sync(); b.Sync();
        Assert.Equal(two, b.Vault.Bytes("Imagens/b.png"));
        Assert.Equal(1, auth.RecordsOf(AssetSyncEngine.AttachmentType));
        // delete
        a.Vault.DeleteFile("Imagens/b.png");
        a.Sync(); b.Sync();
        Assert.False(b.Vault.Has("Imagens/b.png"));
        Assert.Equal(0, auth.RecordsOf(AssetSyncEngine.AttachmentType));
    }

    [Fact]
    public void TwoDevicesChangeTheSameAttachment_NoBytesAreLost()
    {
        var (auth, a, b) = World(maxBody: 4096);
        a.Vault.Write("doc.pdf", Bytes(4000, 1));
        a.Sync(); b.Sync();
        var fromA = Bytes(4500, 2);
        var fromB = Bytes(4600, 3);
        a.Vault.Write("doc.pdf", fromA);
        b.Vault.Write("doc.pdf", fromB);
        a.Sync();
        b.Sync(); a.Sync(); b.Sync(); a.Sync();
        Assert.Equal(fromA, a.Vault.Bytes("doc.pdf"));      // the first to arrive is canonical everywhere
        Assert.Equal(fromA, b.Vault.Bytes("doc.pdf"));
        var copy = b.Vault.FilePaths.Single(p => p.Contains("(conflito "));
        Assert.Equal(fromB, b.Vault.Bytes(copy));            // the other version is kept as a visible file...
        Assert.Equal(fromB, a.Vault.Bytes(copy));            // ...and it reached the other device too
        Assert.Contains(b.Engine.Notices, n => n.Message.Contains("doc.pdf"));
    }

    [Fact]
    public void TheSamePathWithDifferentBytesOnFirstSyncKeepsBothFiles()
    {
        var (auth, a, b) = World(maxBody: 4096);
        var one = Bytes(3000, 1);
        var two = Bytes(3100, 2);
        a.Vault.Write("capa.png", one);
        b.Vault.Write("capa.png", two);
        a.Sync();
        b.Sync(); a.Sync(); b.Sync(); a.Sync();
        Assert.Equal(one, b.Vault.Bytes("capa.png"));
        Assert.Equal(two, b.Vault.Bytes(b.Vault.FilePaths.Single(p => p.Contains("(conflito "))));
        Assert.Equal(2, b.Vault.FilePaths.Count());
        Assert.Equal(2, a.Vault.FilePaths.Count());
        Assert.Equal(2, auth.RecordsOf(AssetSyncEngine.AttachmentType));
    }

    [Fact]
    public void ARemoteDeleteOfAnAttachmentChangedHereKeepsTheLocalFile()
    {
        var (auth, a, b) = World(maxBody: 4096);
        a.Vault.Write("v.png", Bytes(3000, 1));
        a.Sync(); b.Sync();
        a.Vault.DeleteFile("v.png");
        a.Sync();
        var mine = Bytes(3300, 9);
        b.Vault.Write("v.png", mine);
        b.Sync(); b.Sync(); a.Sync();
        Assert.Equal(mine, b.Vault.Bytes("v.png"));
        Assert.Equal(mine, a.Vault.Bytes("v.png"));    // came back as a new attachment
    }

    [Fact]
    public void TheSameBytesInTwoVaultsAtTheSamePathAreAdopted_NotCopied()
    {
        var (auth, a, b) = World(maxBody: 4096);
        var bytes = Bytes(3500, 4);
        a.Vault.Write("igual.png", bytes);
        b.Vault.Write("igual.png", bytes);
        a.Sync(); b.Sync(); a.Sync(); b.Sync();
        Assert.Single(b.Vault.FilePaths);
        Assert.Equal(1, auth.RecordsOf(AssetSyncEngine.AttachmentType));
    }

    [Fact]
    public void TheJournalSurvivesReopeningAndOfflineRecordingNeverCallsTheNetwork()
    {
        var (auth, a, b) = World(maxBody: 4096);
        auth.Offline = true;
        a.Vault.CreateFolder("Offline");
        a.Vault.Write("Offline/f.png", Bytes(2000));
        var calls = auth.RecordPushCalls;
        Assert.Equal(2, a.Engine.Reconcile());
        Assert.Equal(calls, auth.RecordPushCalls);
        a.Reopen();
        Assert.Equal(2, a.Engine.Operations.Count);
        Assert.True(a.Sync().Push.Interrupted);
        auth.Offline = false;
        a.Sync(); b.Sync();
        Assert.True(b.Vault.HasFolder("Offline"));
        Assert.True(b.Vault.Has("Offline/f.png"));
    }

    [Fact]
    public void AnUnchangedAttachmentIsNotReadAgainOnceItsStampIsKnown()
    {
        var (auth, a, b) = World(maxBody: 4096);
        a.Vault.Write("estavel.png", Bytes(2500));
        a.Sync(); a.Engine.Reconcile();   // learns the stamp
        a.Engine.Reconcile();
        var reads = a.Vault.Reads;
        for (int i = 0; i < 5; i++) a.Engine.Reconcile();
        Assert.Equal(reads, a.Vault.Reads);
    }

    [Fact]
    public void AnInvalidDeltaFromTheServerIsRefusedAndNothingIsApplied()
    {
        var (auth, a, b) = World(maxBody: 4096);
        // a server record whose revision does not match its key: pushed straight, bypassing the engine
        var body = "{\"v\":1}";
        auth.PushRecord(new RecordPush("x", Guid.NewGuid(), AssetSyncEngine.FolderType, "fld_bad", RecordPushKind.Put, null, new string('a', 64), "Ruim", body, SyncRevision.HashContent(body)));
        Assert.Throws<SyncProtocolException>(() => b.Engine.Pull());
        Assert.False(b.Vault.HasFolder("Ruim"));
    }
}
