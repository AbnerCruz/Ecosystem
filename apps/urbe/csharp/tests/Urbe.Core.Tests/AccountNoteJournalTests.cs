using Urbe.Core.Assistant;
using Urbe.Core.Sync;

namespace Urbe.Core.Tests;

public sealed class AccountNoteJournalTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "urbe-note-journal-" + Guid.NewGuid().ToString("N"));
    private const string Owner = "fixture issuer/service/subject/vault/space";
    private const string Name = "Nota.md";

    [Fact]
    public void P25_ReceiptMatchesCurrentRevisionAndRetryUsesSameOperation()
    {
        var journal = new AccountNoteJournal(_directory, Owner);
        journal.Save("Local.md", "preexisting", created: false);
        Assert.False(journal.HasPending);
        Assert.Equal(AccountNoteJournalStatus.LocalOnly, journal.Inspect("Local.md", "preexisting"));
        journal.Save(Name, "first", created: true);
        var authority = new Fixture();
        authority.Send = request =>
        {
            // The callback stands in for a local edit while the request is in flight.
            Task.Run(() => journal.Save(Name, "second", created: false))
                .WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
            throw new IOException("offline");
        };
        Assert.Throws<IOException>(() => journal.Sync(authority, Unused, CancellationToken.None));
        Assert.True(journal.HasPending);
        Assert.Equal(AccountNoteJournalStatus.Error, journal.Inspect(Name, "second"));
        var persisted = SyncJournal.Open(new FolderAssistantStorage(_directory));
        Assert.Equal(2, persisted.State.Ops.Count);
        Assert.Equal(authority.Pushes[0].OpId, persisted.State.Ops[0].OpId);
        Assert.Equal("second", persisted.ReadPayload(persisted.State.Ops[1].ContentHash!));

        journal = new AccountNoteJournal(_directory, Owner);
        authority.Send = request =>
        {
            var expected = request.Content == "first" ? AccountNoteJournalStatus.Error : AccountNoteJournalStatus.Pending;
            Assert.Equal(expected, journal.Inspect(Name, "second"));
            return Accept(request, authority.Pushes.Count);
        };
        Assert.True(journal.Sync(authority, Unused, CancellationToken.None));
        Assert.Equal(3, authority.Pushes.Count);
        Assert.Equal(authority.Pushes[0], authority.Pushes[1]);
        Assert.Equal(SyncRevision.Of(Name, "first"), authority.Pushes[2].BaseRevision);
        Assert.NotEqual(authority.Pushes[1].OpId, authority.Pushes[2].OpId);
        Assert.Equal(AccountNoteJournalStatus.Confirmed, journal.Inspect(Name, "second"));
        Assert.Equal(AccountNoteJournalStatus.LocalOnly, journal.Inspect(Name, "first"));
        Assert.False(journal.HasPending);
    }

    [Fact]
    public void P25_ConflictKeepsBothRevisionsAndDoesNotRetryRejectedOperation()
    {
        var journal = new AccountNoteJournal(_directory, Owner);
        journal.Save(Name, "base", created: true);
        var authority = new Fixture { Send = request => Accept(request, 1) };
        Assert.True(journal.Sync(authority, Unused, CancellationToken.None));
        var noteId = Assert.Single(authority.Pushes).NoteId;
        journal.Save(Name, "local", created: false);
        var remote = new SyncDelta(2, noteId, SyncRevision.Of(Name, "remote"), Name, false, "remote");
        authority.Send = r => new SyncPushResult.Conflict(
            new SyncReceipt(r.OpId, r.NoteId, SyncReceiptOutcome.Conflict, remote.Revision, 2), remote.Revision);
        authority.Read = cursor => cursor == "second" ? new([], cursor, false) : new([remote], "second", false);
        Assert.False(journal.Sync(authority, (delta, known, conflict) =>
        {
            Assert.True(conflict);
            Assert.Equal(remote, delta);
            Assert.Equal(SyncRevision.Of(Name, "base"), known!.Revision);
            return false;
        }, CancellationToken.None));

        journal.Save(Name, "later", created: false);
        journal = new AccountNoteJournal(_directory, Owner);
        var visible = new List<SyncDelta>();
        Assert.True(journal.Sync(authority, (delta, _, conflict) =>
        {
            Assert.True(conflict);
            visible.Add(delta);
            return true;
        }, CancellationToken.None));
        Assert.True(journal.Sync(authority, Unused, CancellationToken.None));
        Assert.Equal(remote, Assert.Single(visible));
        Assert.Equal(2, authority.Pushes.Count);
        Assert.Equal(AccountNoteJournalStatus.Conflict, journal.Inspect(Name, "later"));
        Assert.False(journal.HasPending);
        Assert.Contains(Directory.GetFiles(_directory, "payload-*.txt"), file => File.ReadAllText(file) == "local");
        Assert.Contains(Directory.GetFiles(_directory, "payload-*.txt"), file => File.ReadAllText(file) == "later");
        Assert.Contains(Directory.GetFiles(_directory, "payload-*.txt"), file => File.ReadAllText(file) == "remote");
    }

    [Fact]
    public void P25_RejectsReceiptForDifferentRevisionWithoutRemovingLocalEdit()
    {
        var journal = new AccountNoteJournal(_directory, Owner);
        journal.Save(Name, "local", created: true);
        var authority = new Fixture
        {
            Send = request => new SyncPushResult.Accepted(new SyncReceipt(request.OpId, request.NoteId,
                SyncReceiptOutcome.Accepted, SyncRevision.Of(Name, "other"), 1))
        };
        Assert.Throws<SyncProtocolException>(() => journal.Sync(authority, Unused, CancellationToken.None));
        var persisted = SyncJournal.Open(new FolderAssistantStorage(_directory));
        Assert.Equal(Assert.Single(authority.Pushes).OpId, Assert.Single(persisted.State.Ops).OpId);
        Assert.Equal(AccountNoteJournalStatus.Pending, journal.Inspect(Name, "local"));
    }

    [Fact]
    public void P25_RefusesAnotherOwnerOrAnUnownedJournal()
    {
        var owned = new AccountNoteJournal(_directory, Owner);
        Assert.Throws<InvalidDataException>(() => new AccountNoteJournal(_directory, "another account"));
        using var legacy = new AccountNoteJournalTests();
        Directory.CreateDirectory(legacy._directory);
        var path = Path.Combine(legacy._directory, SyncJournal.FileName);
        const string json = """{"version":1,"replicaId":"old","notes":{},"ops":[],"incoming":{}}""";
        File.WriteAllText(path, json);
        Assert.Throws<InvalidDataException>(() => new AccountNoteJournal(legacy._directory, Owner));
        Assert.Equal(json, File.ReadAllText(path));
        GC.KeepAlive(owned);
    }

    static bool Unused(SyncDelta _, NoteSyncState? __, bool ___) =>
        throw new InvalidOperationException("O teste não esperava delta.");

    static SyncPushResult Accept(SyncPushRequest request, long seq) =>
        new SyncPushResult.Accepted(new SyncReceipt(request.OpId, request.NoteId, SyncReceiptOutcome.Accepted,
            SyncRevision.Of(request.Path, request.Content!), seq));

    private sealed class Fixture : ISyncAuthority
    {
        internal readonly List<SyncPushRequest> Pushes = [];
        internal Func<SyncPushRequest, SyncPushResult> Send = _ => throw new InvalidOperationException();
        internal Func<string?, SyncPullPage> Read = cursor => new([], cursor, false);

        public SyncPushResult Push(SyncPushRequest request)
        {
            Pushes.Add(request);
            return Send(request);
        }

        public SyncPullPage Pull(string? cursor, int limit) => Read(cursor);
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }
}
