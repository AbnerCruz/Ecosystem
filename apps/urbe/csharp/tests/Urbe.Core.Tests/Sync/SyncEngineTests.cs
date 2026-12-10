using Urbe.Core.Assistant;
using Urbe.Core.Sync;

namespace Urbe.Core.Tests.Sync;

public sealed class SyncEngineTests
{
    private sealed class Replica
    {
        public MemoryAssistantStorage Storage { get; } = new();
        public InMemorySyncVault Vault { get; } = new();
        public SyncEngine Engine { get; private set; }
        private readonly ISyncAuthority _authority;
        public Replica(ISyncAuthority authority) { _authority = authority; Engine = new SyncEngine(Storage, Vault, authority); }
        public void Reopen() => Engine = new SyncEngine(Storage, Vault, _authority);

        /// <summary>The host's save: the vault changes, then the journal records it.</summary>
        public SyncOperation Edit(string id, string path, string text) { Vault.Save(id, path, text); return Engine.RecordEdit(id, path, text); }
    }

    private static (InMemorySyncAuthority Authority, Replica A, Replica B) World()
    {
        var authority = new InMemorySyncAuthority();
        return (authority, new Replica(authority), new Replica(authority));
    }

    private static void Seed(Replica a, Replica b)
    {
        a.Edit("doc_1", "Nota.md", "v1");
        Assert.Equal(1, a.Engine.PushPending().Accepted);
        b.Engine.Pull();
    }

    [Fact]
    public void SeedGivesTwoReplicasTheSameNoteAndCursor()
    {
        var (authority, a, b) = World();
        Seed(a, b);
        Assert.Equal("v1", b.Vault.Find("doc_1")!.Content);
        Assert.Equal("Nota.md", b.Vault.Find("doc_1")!.Path);
        a.Engine.Pull();
        Assert.Equal(a.Engine.Cursor, b.Engine.Cursor);
        Assert.Equal(authority.Revision("doc_1"), b.Engine.Known("doc_1")!.Revision);
        Assert.Empty(a.Engine.Operations);
    }

    [Fact]
    public void OfflineEditSurvivesReopenWithoutTouchingTheNetwork()
    {
        var storage = new MemoryAssistantStorage();
        var vault = new InMemorySyncVault();
        var first = new SyncEngine(storage, vault, new ThrowingAuthority());
        vault.Save("doc_1", "Nota.md", "offline text");
        var recorded = first.RecordEdit("doc_1", "Nota.md", "offline text");

        var reopened = new SyncEngine(storage, vault, new ThrowingAuthority());
        var pending = Assert.Single(reopened.Operations);
        Assert.Equal(recorded.OpId, pending.OpId);
        Assert.Null(pending.BaseRevision);
        Assert.Equal(SyncRevision.HashContent("offline text"), pending.ContentHash);
        Assert.Equal(SyncOperationStatus.Pending, pending.Status);
    }

    [Fact]
    public void LostAckRetriesTheSameOperationAndMakesOneRevision()
    {
        var (authority, a, _) = World();
        a.Edit("doc_1", "Nota.md", "text");
        authority.LoseNextAck = true;
        var first = a.Engine.PushPending();
        Assert.True(first.Interrupted);
        Assert.Equal(1, first.Remaining);
        Assert.Equal(1, authority.Revisions);

        a.Reopen();
        var second = a.Engine.PushPending();
        Assert.False(second.Interrupted);
        Assert.Equal(1, second.Accepted);
        Assert.Equal(1, authority.Revisions);
        Assert.Empty(a.Engine.Operations);
        Assert.Equal(authority.Revision("doc_1"), a.Engine.Known("doc_1")!.Revision);
    }

    [Fact]
    public void ChangedPayloadUnderTheSameKeyIsRejectedAndNothingIsStored()
    {
        var (authority, a, _) = World();
        var op = a.Edit("doc_1", "Nota.md", "text");
        a.Engine.PushPending();
        var tampered = "other";
        var request = new SyncPushRequest(a.Engine.ReplicaId, op.OpId, "doc_1", SyncOperationKind.Edit, null, "Nota.md", SyncRevision.HashContent(tampered), tampered);
        var result = Assert.IsType<SyncPushResult.Rejected>(authority.Push(request));
        Assert.Equal(SyncRejection.KeyMismatch, result.Reason);
        Assert.Equal("text", authority.Content("doc_1"));
        Assert.Equal(1, authority.Revisions);
    }

    [Fact]
    public void ConflictKeepsTheLocalTextInAVisibleCopyThatSyncs()
    {
        var (authority, a, b) = World();
        Seed(a, b);
        b.Edit("doc_1", "Nota.md", "B offline");
        a.Edit("doc_1", "Nota.md", "A online");
        a.Engine.PushPending();

        var push = b.Engine.PushPending();
        Assert.Equal(1, push.Conflicts);
        Assert.Equal(SyncOperationStatus.Conflict, b.Engine.Operations.Single(o => o.NoteId == "doc_1").Status);
        var copy = Assert.Single(b.Vault.Notes, n => n.NoteId != "doc_1");
        Assert.Equal("B offline", copy.Content);
        Assert.Contains("conflito", copy.Path);
        Assert.EndsWith(".md", copy.Path);
        Assert.Equal("A online", authority.Content("doc_1")); // canonical unchanged

        b.Engine.Sync();
        Assert.Equal("A online", b.Vault.Find("doc_1")!.Content);
        Assert.Equal("B offline", authority.Content(copy.NoteId));
        a.Engine.Pull();
        Assert.Equal("B offline", a.Vault.Find(copy.NoteId)!.Content);
        // doing it again changes nothing: no second copy
        b.Engine.Sync();
        Assert.Equal(2, b.Vault.Notes.Count);
    }

    [Fact]
    public void PullFailureRollsBackTheCursorAndReplayConverges()
    {
        var (authority, a, b) = World();
        a.Edit("doc_1", "Um.md", "1");
        a.Edit("doc_2", "Dois.md", "2");
        a.Edit("doc_3", "Tres.md", "3");
        a.Engine.PushPending();

        b.Vault.FailAfterPuts = 1;
        Assert.Throws<InvalidOperationException>(() => b.Engine.Pull(pageSize: 2));
        Assert.Null(b.Engine.Cursor);
        b.Reopen();
        Assert.Null(b.Engine.Cursor);
        Assert.Null(b.Engine.Known("doc_1"));

        b.Vault.ResetFailure();
        var summary = b.Engine.Pull(pageSize: 2);
        Assert.Equal(2, summary.Pages);
        Assert.Equal(3, summary.Applied);
        Assert.Equal(a.Engine.Cursor ?? "3", b.Engine.Cursor);
        Assert.Equal(["1", "2", "3"], b.Vault.Notes.Select(n => n.Content).Order());
    }

    [Fact]
    public void TransportFailureOnPullKeepsWhatWasCommitted()
    {
        var (authority, a, b) = World();
        a.Edit("doc_1", "Um.md", "1");
        a.Engine.PushPending();
        authority.Offline = true;
        var summary = b.Engine.Pull();
        Assert.True(summary.Interrupted);
        Assert.Null(b.Engine.Cursor);
        authority.Offline = false;
        Assert.Equal(1, b.Engine.Pull().Applied);
    }

    [Fact]
    public void TombstoneBlocksTheStaleWriteAndKeepsItsTextAsACopy()
    {
        var (authority, a, b) = World();
        Seed(a, b);
        b.Edit("doc_1", "Nota.md", "late edit");
        a.Vault.Remove("doc_1");
        a.Engine.RecordDelete("doc_1");
        Assert.Equal(1, a.Engine.PushPending().Accepted);
        var revisions = authority.Revisions;

        var push = b.Engine.PushPending();
        Assert.Equal(1, push.Rejected);
        Assert.Equal(revisions + 1, authority.Revisions); // only the conflict copy was added, as a new note
        Assert.Equal(1, authority.LiveNotes);
        Assert.Null(authority.Content("doc_1"));
        Assert.Equal("late edit", Assert.Single(b.Vault.Notes, n => n.NoteId != "doc_1").Content);

        b.Engine.Sync();
        Assert.Null(b.Vault.Find("doc_1")); // the delete reached B
        Assert.True(b.Engine.Known("doc_1")!.Deleted);
        Assert.Equal(1, authority.LiveNotes); // only the copy lives

        // head-based write against the tombstone is refused too, and the note never comes back
        var fresh = new SyncPushRequest("c", Guid.NewGuid(), "doc_1", SyncOperationKind.Edit, authority.Revision("doc_1"), "Nota.md", SyncRevision.HashContent("x"), "x");
        Assert.Equal(SyncRejection.Tombstoned, Assert.IsType<SyncPushResult.Rejected>(authority.Push(fresh)).Reason);
        Assert.Throws<InvalidOperationException>(() => b.Engine.RecordEdit("doc_1", "Nota.md", "again"));
        a.Engine.Pull();
        Assert.Null(a.Vault.Find("doc_1"));
    }

    [Fact]
    public void CaseOnlyRenameKeepsTheIdAndDoesNotDuplicate()
    {
        var (authority, a, b) = World();
        Seed(a, b);
        var before = authority.Revision("doc_1");
        a.Vault.Save("doc_1", "nota.md", "v1");
        a.Engine.RecordRename("doc_1", "nota.md");
        Assert.Equal(1, a.Engine.PushPending().Accepted);
        Assert.NotEqual(before, authority.Revision("doc_1"));

        b.Engine.Pull();
        var note = Assert.Single(b.Vault.Notes);
        Assert.Equal(("doc_1", "nota.md", "v1"), (note.NoteId, note.Path, note.Content));
        Assert.Equal(["nota.md"], authority.LivePaths);
        Assert.Equal(1, authority.LiveNotes);
    }

    [Fact]
    public void ChainedUnsentEditsCollapseAndSentOnesChain()
    {
        var (authority, a, b) = World();
        Seed(a, b);
        a.Edit("doc_1", "Nota.md", "v2");
        a.Edit("doc_1", "Nota.md", "v3");
        Assert.Single(a.Engine.Operations);
        authority.LoseNextAck = true;
        a.Engine.PushPending();
        a.Edit("doc_1", "Nota.md", "v4"); // the sent op stays, the new one chains on its predicted revision
        Assert.Equal(2, a.Engine.Operations.Count);
        a.Engine.PushPending();
        Assert.Empty(a.Engine.Operations);
        Assert.Equal("v4", authority.Content("doc_1"));
        Assert.Equal(3, authority.Revisions);
        b.Engine.Pull();
        Assert.Equal("v4", b.Vault.Find("doc_1")!.Content);
    }

    [Fact]
    public void PullDoesNotOverwriteLocalPendingWorkAndKeepsTheIncomingForTheConflict()
    {
        var (authority, a, b) = World();
        Seed(a, b);
        a.Edit("doc_1", "Nota.md", "A");
        a.Engine.PushPending();
        b.Edit("doc_1", "Nota.md", "B");
        b.Engine.Pull();
        Assert.Equal("B", b.Vault.Find("doc_1")!.Content); // local first
        b.Engine.PushPending();
        Assert.Equal("A", b.Vault.Find("doc_1")!.Content); // the incoming applied once B's text was safe
        Assert.Contains(b.Vault.Notes, n => n.Content == "B" && n.NoteId != "doc_1");
    }

    [Fact]
    public void LocalTextNeverRecordedIsPreservedBeforeAPullOverwritesIt()
    {
        var (_, a, b) = World();
        Seed(a, b);
        a.Edit("doc_1", "Nota.md", "A");
        a.Engine.PushPending();
        b.Vault.Save("doc_1", "Nota.md", "typed outside the journal");
        b.Engine.Pull();
        Assert.Equal("A", b.Vault.Find("doc_1")!.Content);
        Assert.Contains(b.Vault.Notes, n => n.Content == "typed outside the journal" && n.NoteId != "doc_1");
    }

    [Fact]
    public void PathCollisionIsRejectedAndTheLocalNoteStays()
    {
        var (_, a, b) = World();
        a.Edit("doc_1", "Nota.md", "A");
        a.Engine.PushPending();
        b.Edit("doc_2", "NOTA.md", "B");
        var push = b.Engine.PushPending();
        Assert.Equal(1, push.Rejected);
        Assert.Equal("B", b.Vault.Find("doc_2")!.Content);
        Assert.Equal(SyncOperationStatus.Rejected, Assert.Single(b.Engine.Operations).Status);
    }

    [Fact]
    public void NoteCreatedAndDeletedBeforeAnyPushLeavesNoOperation()
    {
        var (authority, a, _) = World();
        a.Edit("doc_1", "Nota.md", "x");
        Assert.Null(a.Engine.RecordDelete("doc_1"));
        Assert.Empty(a.Engine.Operations);
        a.Engine.PushPending();
        Assert.Equal(0, authority.PushCalls);
    }

    [Fact]
    public void CorruptJournalIsQuarantinedAndReportedNotErased()
    {
        var storage = new MemoryAssistantStorage();
        storage.Write(SyncJournal.FileName, "{ not json");
        var error = Assert.Throws<SyncJournalCorruptException>(() => new SyncEngine(storage, new InMemorySyncVault(), new ThrowingAuthority()));
        Assert.Equal("{ not json", storage.Read(SyncJournal.FileName));
        Assert.Equal("{ not json", storage.Read(error.Backup));
        // the same corruption again does not pile up copies
        Assert.Throws<SyncJournalCorruptException>(() => new SyncEngine(storage, new InMemorySyncVault(), new ThrowingAuthority()));
        Assert.Single(storage.List(), n => n.StartsWith("journal.corrupt-", StringComparison.Ordinal));

        SyncJournal.ResetAfterCorruption(storage);
        Assert.Null(storage.Read(SyncJournal.FileName));
        Assert.Equal("{ not json", storage.Read(error.Backup));
        Assert.Empty(new SyncEngine(storage, new InMemorySyncVault(), new ThrowingAuthority()).Operations);
    }

    [Theory]
    [InlineData("{\"version\":1,\"replicaId\":\"r\",\"notes\":{},\"incoming\":{},\"ops\":[{\"opId\":\"00000000-0000-0000-0000-000000000000\"}]}")]
    [InlineData("{\"version\":1,\"replicaId\":\"\",\"notes\":{},\"incoming\":{},\"ops\":[]}")]
    [InlineData("[]")]
    [InlineData("null")]
    public void InvalidJournalShapesAreCorrupt(string text)
    {
        var storage = new MemoryAssistantStorage();
        storage.Write(SyncJournal.FileName, text);
        Assert.Throws<SyncJournalCorruptException>(() => SyncJournal.Open(storage));
        Assert.Equal(text, storage.Read(SyncJournal.FileName));
    }

    [Fact]
    public void JournalOfANewerVersionIsLeftUntouched()
    {
        var storage = new MemoryAssistantStorage();
        var text = "{\"version\":2,\"replicaId\":\"r\"}";
        storage.Write(SyncJournal.FileName, text);
        Assert.Throws<SyncJournalVersionException>(() => SyncJournal.Open(storage));
        Assert.Equal(text, storage.Read(SyncJournal.FileName));
        Assert.DoesNotContain(storage.List(), n => n.StartsWith("journal.corrupt-", StringComparison.Ordinal));
    }

    [Fact]
    public void UnverifiableWriteIsAnErrorNotSilentMemoryState()
    {
        var engine = new SyncEngine(new SilentlyBrokenStorage(), new InMemorySyncVault(), new ThrowingAuthority());
        Assert.Throws<IOException>(() => engine.RecordEdit("doc_1", "Nota.md", "text"));
        Assert.Empty(engine.Operations);
    }

    [Theory]
    [InlineData("")]
    [InlineData("../fora.md")]
    [InlineData("/abs.md")]
    [InlineData("a//b.md")]
    [InlineData(".urbe/notas.json")]
    [InlineData("a\\b.md")]
    public void InvalidPathsAreRefused(string path)
    {
        var engine = new SyncEngine(new MemoryAssistantStorage(), new InMemorySyncVault(), new ThrowingAuthority());
        Assert.Throws<ArgumentException>(() => engine.RecordEdit("doc_1", path, "x"));
        Assert.Throws<ArgumentException>(() => engine.RecordEdit("", "Nota.md", "x"));
        Assert.Throws<ArgumentNullException>(() => engine.RecordEdit("doc_1", "Nota.md", null!));
        Assert.Empty(engine.Operations);
    }

    [Fact]
    public void ForgedDeltaIsRefusedWithoutApplyingAnything()
    {
        var storage = new MemoryAssistantStorage();
        var vault = new InMemorySyncVault();
        var engine = new SyncEngine(storage, vault, new FixedAuthority(new SyncPullPage(
            [new SyncDelta(1, "doc_1", SyncRevision.Of("A.md", "real"), "A.md", false, "forged")], "1", false)));
        Assert.Throws<SyncProtocolException>(() => engine.Pull());
        Assert.Empty(vault.Notes);
        Assert.Null(engine.Cursor);
    }

    [Fact]
    public void SyncNeverWritesAFileUntilUsedAndWorksOnARealFolder()
    {
        var folder = Path.Combine(Path.GetTempPath(), "urbe-sync-" + Guid.NewGuid().ToString("N"));
        try
        {
            var storage = new FolderAssistantStorage(folder);
            var vault = new InMemorySyncVault();
            var authority = new InMemorySyncAuthority();
            var engine = new SyncEngine(storage, vault, authority);
            Assert.False(Directory.Exists(folder));
            vault.Save("doc_1", "Nota.md", "texto ação");
            engine.RecordEdit("doc_1", "Nota.md", "texto ação");
            Assert.True(File.Exists(Path.Combine(folder, "journal.json")));
            Assert.Single(Directory.GetFiles(folder, "payload-*.txt"));

            var reopened = new SyncEngine(new FolderAssistantStorage(folder), vault, authority);
            Assert.Equal(1, reopened.PushPending().Accepted);
            Assert.Empty(Directory.GetFiles(folder, "payload-*.txt")); // settled work leaves no payload behind
            Assert.Empty(Directory.GetFiles(folder, "*.tmp"));
            Assert.Equal("texto ação", authority.Content("doc_1"));
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    private sealed class FixedAuthority(SyncPullPage page) : ISyncAuthority
    {
        public SyncPushResult Push(SyncPushRequest request) => throw new NotSupportedException();
        public SyncPullPage Pull(string? cursor, int limit) => page;
    }

    /// <summary>Accepts writes and forgets them (like a folder adapter that swallowed an IO error).</summary>
    private sealed class SilentlyBrokenStorage : IAssistantStorage
    {
        public string? Read(string name) => null;
        public void Write(string name, string text) { }
        public void Delete(string name) { }
        public IEnumerable<string> List() => [];
    }
}
