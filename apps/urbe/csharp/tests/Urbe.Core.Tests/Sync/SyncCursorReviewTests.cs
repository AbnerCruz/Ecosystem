using System.Net;
using System.Text;
using Urbe.Core.Assistant;
using Urbe.Core.Sync;

namespace Urbe.Core.Tests.Sync;

/// <summary>
/// Contenção local do #41 (cofre restaurado de backup): só um sinal inequívoco do servidor (400 num pull que levou cursor e cujo erro
/// fala do cursor) põe o diário em "precisa de revisão". Daí em diante nada é puxado, enviado, apagado ou reescrito, e uma resposta
/// vazia que venha depois não vira "tudo sincronizado". Não há detecção de restauração, nem cursor zerado, nem contrato novo.
/// </summary>
public sealed class SyncCursorReviewTests
{
    private sealed class AsyncOnlyHandler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(answer(request));
    }

    private static HttpResponseMessage Error(HttpStatusCode code, string message) => new(code)
    {
        Content = new StringContent("{\"error\":{\"code\":\"invalid_input\",\"message\":\"" + message + "\"}}", Encoding.UTF8, "application/json")
    };

    private static HttpSyncAuthority Http(Func<HttpRequestMessage, HttpResponseMessage> answer) =>
        new(new HttpClient(new AsyncOnlyHandler(answer)) { BaseAddress = new Uri("http://sync.invalid/") }, "lab", () => "t");

    [Fact]
    public void Http_A400OnAPullThatCarriedACursorAndNamesTheCursor_IsTheCursorRejection()
    {
        var authority = Http(_ => Error(HttpStatusCode.BadRequest, "cursor além da cabeça do espaço (emitido por outra história ou por um backup mais novo); recomece sem cursor"));
        var rejected = Assert.Throws<SyncCursorRejectedException>(() => authority.Pull("c1.5", 10));
        Assert.Contains("cursor", rejected.Message);
    }

    [Fact]
    public void Http_NoOtherFailureIsReadAsARestore()
    {
        // a 400 without a cursor, a 400 about something else, a 500 and a 404: none of them says "the cursor was rejected"
        Assert.IsType<HttpRequestException>(Record.Exception(() => Http(_ => Error(HttpStatusCode.BadRequest, "cursor inválido")).Pull(null, 10)));
        Assert.IsType<HttpRequestException>(Record.Exception(() => Http(_ => Error(HttpStatusCode.BadRequest, "limite inválido")).Pull("c1.5", 10)));
        Assert.IsType<HttpRequestException>(Record.Exception(() => Http(_ => Error(HttpStatusCode.InternalServerError, "cursor quebrou o servidor")).Pull("c1.5", 10)));
        Assert.IsType<HttpRequestException>(Record.Exception(() => Http(_ => Error(HttpStatusCode.NotFound, "espaço não existe")).Pull("c1.5", 10)));
    }

    /// <summary>Delegates to the real in-memory authority until told to reject the cursor; after that it answers pulls with an empty page, like a restored server that caught up.</summary>
    private sealed class MovableAuthority(InMemorySyncAuthority inner) : ISyncAuthority
    {
        public bool RejectCursor, EmptyPages, FailPull;
        public int Pushes, Pulls;
        public List<int> Limits { get; } = [];
        public SyncPushResult Push(SyncPushRequest request) { Pushes++; return inner.Push(request); }
        public SyncPullPage Pull(string? cursor, int limit)
        {
            Pulls++;
            Limits.Add(limit);
            if (FailPull) throw new IOException("sem conexão");
            if (RejectCursor) throw new SyncCursorRejectedException("cursor além da cabeça do espaço");
            if (EmptyPages) return new SyncPullPage([], cursor, false);
            return inner.Pull(cursor, limit);
        }
    }

    private sealed class Rig
    {
        public MemoryAssistantStorage Storage { get; } = new();
        public InMemorySyncVault Vault { get; } = new();
        public InMemorySyncAuthority Server { get; } = new();
        public MovableAuthority Net { get; }
        public SyncEngine Engine { get; private set; }
        public Rig() { Net = new MovableAuthority(Server); Engine = new SyncEngine(Storage, Vault, Net) { ReviewScope = "srv|lab" }; }
        public void Reopen(string scope = "srv|lab") => Engine = new SyncEngine(Storage, Vault, Net) { ReviewScope = scope };
        public void Edit(string id, string path, string text) { Vault.Save(id, path, text); Engine.RecordEdit(id, path, text); }
    }

    private static Rig SyncedWithOneNote()
    {
        var rig = new Rig();
        rig.Edit("doc_1", "Nota.md", "v1");
        rig.Engine.Sync();
        Assert.NotNull(rig.Engine.Cursor);
        return rig;
    }

    [Fact]
    public void TheCursorRejection_PutsTheJournalInReview_KeepingTheVaultTheQueueAndTheCursor()
    {
        var rig = SyncedWithOneNote();
        var cursorBefore = rig.Engine.Cursor;
        rig.Edit("doc_1", "Nota.md", "v2 escrita enquanto o servidor estava restaurado");   // local work waiting in the queue
        rig.Net.RejectCursor = true;
        var pushesBefore = rig.Net.Pushes;

        // the whole cycle: with a cursor it asks the server first, so a rejection stops it before the queued edit is sent
        var (push, pull) = rig.Engine.Sync();

        Assert.True(rig.Engine.NeedsReview);
        Assert.True(pull!.NeedsReview);
        Assert.Equal(0, push.Accepted);
        Assert.Equal(pushesBefore, rig.Net.Pushes);                       // nothing was sent
        Assert.Equal(cursorBefore, rig.Engine.Cursor);                    // the cursor was not reset
        Assert.Equal("v2 escrita enquanto o servidor estava restaurado", rig.Vault.Find("doc_1")!.Content);   // the vault was not touched
        Assert.Single(rig.Engine.Operations, o => o.Status == SyncOperationStatus.Pending);                   // the queue is intact
        Assert.Equal(cursorBefore, rig.Engine.Review!.Cursor);
    }

    [Fact]
    public void AnEmptyAnswerAfterwards_DoesNotClearTheReview_NorSendsNorPullsAnything()
    {
        var rig = SyncedWithOneNote();
        rig.Edit("doc_1", "Nota.md", "v2 local");
        rig.Net.RejectCursor = true;
        rig.Engine.Sync();
        // the server now answers with an empty page (the false "Tudo sincronizado" of the lab): the journal must not believe it
        rig.Net.RejectCursor = false; rig.Net.EmptyPages = true;
        int pushes = rig.Net.Pushes, pulls = rig.Net.Pulls;

        var (push, pull) = rig.Engine.Sync();

        Assert.True(rig.Engine.NeedsReview);
        Assert.True(pull!.NeedsReview);
        Assert.False(pull.Interrupted);
        Assert.Equal(pushes, rig.Net.Pushes);
        Assert.Equal(pulls, rig.Net.Pulls);                                // the server was not even asked
        Assert.Equal(1, push.Remaining);
        Assert.Equal("v2 local", rig.Vault.Find("doc_1")!.Content);
        Assert.Equal("v1", rig.Server.Content("doc_1"));                   // and the server did not receive the local text
    }

    [Fact]
    public void TheReviewIsDurable_ItSurvivesReopeningTheJournal_AndLocalEditsKeepBeingRecorded()
    {
        var rig = SyncedWithOneNote();
        rig.Net.RejectCursor = true;
        rig.Engine.Sync();
        rig.Reopen();
        Assert.True(rig.Engine.NeedsReview);

        rig.Edit("doc_1", "Nota.md", "v3 depois de reabrir");              // recording is local and durable: still allowed
        rig.Reopen();
        Assert.True(rig.Engine.NeedsReview);
        Assert.Contains(rig.Engine.Operations, o => o.Status == SyncOperationStatus.Pending);
    }

    [Fact]
    public void AnotherServerOrSpace_IsAnotherHistory_TheReviewOfTheOldOneDoesNotHoldIt()
    {
        var rig = SyncedWithOneNote();
        rig.Net.RejectCursor = true;
        rig.Engine.Sync();
        rig.Net.RejectCursor = false;
        rig.Reopen("outro|espaco");
        Assert.False(rig.Engine.NeedsReview);
        Assert.False(rig.Engine.Sync().Pull!.NeedsReview);
        rig.Reopen("srv|lab");                                             // back to the first one: nothing was cleared by accident only if the journal still says so
        Assert.False(rig.Engine.NeedsReview);                              // it was dropped when the scope changed (a different history); a new rejection will flag it again
    }

    [Fact]
    public void AJournalFromBeforeThisChange_StillOpens_WithNoReview()
    {
        var rig = SyncedWithOneNote();
        var text = rig.Storage.Read(SyncJournal.FileName)!;
        Assert.DoesNotContain("\"review\"", text);                         // nothing is written until there is something to say
        rig.Reopen();
        Assert.False(rig.Engine.NeedsReview);
    }

    [Fact]
    public void ATransientFailureOfTheFirstPull_FailsClosed_NothingIsSentAndNothingIsConfirmed()
    {
        var rig = SyncedWithOneNote();
        rig.Edit("doc_1", "Nota.md", "v2 na fila");
        var op = Assert.Single(rig.Engine.Operations, o => o.Status == SyncOperationStatus.Pending);
        rig.Net.FailPull = true;
        int pushes = rig.Net.Pushes;

        var (push, pull) = rig.Engine.Sync();

        Assert.Equal(pushes, rig.Net.Pushes);                              // the cursor could not be checked: nothing authorizes the push
        Assert.True(push.Interrupted);                                      // the cycle is interrupted, so the host never says "synced"
        Assert.True(pull is { Interrupted: true });
        Assert.False(rig.Engine.NeedsReview);                               // a connection failure is not a review
        Assert.Equal(1, push.Remaining);
        Assert.Equal(op, Assert.Single(rig.Engine.Operations, o => o.Status == SyncOperationStatus.Pending));   // same op, same Attempts: it was never "possibly sent"
        Assert.Equal("v2 na fila", rig.Vault.Find("doc_1")!.Content);

        rig.Net.FailPull = false;                                           // the connection is back: the normal cycle sends it
        var (again, _) = rig.Engine.Sync();
        Assert.Equal(1, again.Accepted);
        Assert.False(rig.Engine.NeedsReview);
    }

    [Fact]
    public void AHealthyCycle_KeepsTheNormalOrder_ChecksTheCursorWithOneItem_AndAppliesWhatArrivesOnce()
    {
        var rig = SyncedWithOneNote();
        // another replica wrote a note meanwhile; this one has an edit queued
        rig.Server.Push(new SyncPushRequest("outra-replica", Guid.NewGuid(), "doc_9", SyncOperationKind.Edit, null, "Outra.md", SyncRevision.HashContent("de fora"), "de fora"));
        rig.Edit("doc_1", "Nota.md", "v2 local");
        rig.Net.Limits.Clear();

        var (push, pull) = rig.Engine.Sync(50);

        Assert.Equal(1, push.Accepted);                                     // push before pull, as always
        Assert.Equal(1, pull!.Applied);                                     // the arriving note applied exactly once
        Assert.Equal("de fora", rig.Vault.Find("doc_9")!.Content);
        Assert.Equal(new[] { 1, 50 }, rig.Net.Limits.Take(2));              // one-item cursor check, then the one real pull: no second full read
        Assert.Equal(2, rig.Net.Limits.Count);
        Assert.False(rig.Engine.NeedsReview);
    }
}
