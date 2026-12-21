using System.Net;
using System.Text.Json.Nodes;
using Urbe.Core.Data.Typed;
using Urbe.Core.Sync;

namespace Urbe.Core.Tests;

public sealed class HttpSyncReceiptTests
{
    private static readonly SyncPushRequest Note = new("local", Guid.NewGuid(), "note", SyncOperationKind.Delete,
        "base", "note.md", null, null);
    private static readonly RecordPush Record = new("local", Guid.NewGuid(), "numa.data", "row",
        RecordPushKind.Delete, "base", "removed", null, null, null);

    [Theory]
    [InlineData("accepted", "opId")]
    [InlineData("accepted", "recordId")]
    [InlineData("accepted", "revision")]
    [InlineData("accepted", "negative")]
    [InlineData("accepted", "text")]
    [InlineData("duplicate", "missing-opId")]
    [InlineData("duplicate", "recordId")]
    [InlineData("duplicate", "revision")]
    [InlineData("duplicate", "negative")]
    [InlineData("duplicate", "missing-seq")]
    [InlineData("conflict", "recordId")]
    [InlineData("conflict", "revision")]
    public void MismatchedReceiptCannotConfirmANoteOrRecord(string outcome, string damage)
    {
        using var http = Client(new Wire(outcome, damage));
        var authority = new HttpSyncAuthority(http, "work", () => null);
        Assert.Throws<SyncProtocolException>(() => authority.Push(Note));
        Assert.Throws<SyncProtocolException>(() => authority.PushRecord(Record));
    }

    [Fact]
    public void ConflictUsesCanonicalRevisionInsteadOfSubmittedRevision()
    {
        using var http = Client(new Wire("conflict"));
        var authority = new HttpSyncAuthority(http, "work", () => null);
        var note = Assert.IsType<SyncPushResult.Conflict>(authority.Push(Note));
        Assert.Equal("remote", note.CanonicalRevision);
        Assert.Equal("remote", note.Receipt.Revision);
        Assert.Equal("remote", Assert.IsType<RecordPushResult.Conflict>(authority.PushRecord(Record)).CanonicalRevision);
    }

    [Theory]
    [InlineData("accepted")]
    [InlineData("duplicate")]
    public void ValidOriginalReceiptStillConfirmsBothPushes(string outcome)
    {
        using var http = Client(new Wire(outcome));
        var authority = new HttpSyncAuthority(http, "work", () => null);
        var note = authority.Push(Note);
        var record = authority.PushRecord(Record);
        Assert.Equal(Note.OpId, outcome == "accepted" ? Assert.IsType<SyncPushResult.Accepted>(note).Receipt.OpId
            : Assert.IsType<SyncPushResult.Duplicate>(note).Receipt.OpId);
        Assert.Equal(Record.Revision, outcome == "accepted" ? Assert.IsType<RecordPushResult.Accepted>(record).Revision
            : Assert.IsType<RecordPushResult.Duplicate>(record).Revision);
    }

    [Fact]
    public void WrongReceiptAfterUploadKeepsOfflineEditRetryableAcrossRestart()
    {
        var path = Directory.CreateTempSubdirectory();
        try
        {
            var wire = new Wire("accepted", "opId");
            using var http = Client(wire);
            var authority = new HttpSyncAuthority(http, "work", () => null);
            using (var store = SyncedTypedDataStore.Open(path.FullName))
            {
                store.Commit([DataOp.CreateType(new TypeDef("Item", 1, [new FieldDef("amount", FieldKind.Number)]))]);
                var first = store.Sync(authority, "space");
                Assert.True(first.Interrupted);
                Assert.Equal(0, first.Pushed);
                Assert.Equal(1, first.Pending);
                Assert.Empty(store.Notices);
            }

            wire.Damage = null;
            wire.Outcome = "duplicate";
            using var reopened = SyncedTypedDataStore.Open(path.FullName);
            var retry = reopened.Sync(authority, "space");
            Assert.False(retry.Interrupted);
            Assert.Equal(1, retry.Pushed);
            Assert.Equal(1, retry.Pulled);
            Assert.Equal(0, retry.Pending);
            Assert.NotNull(reopened.GetType("Item"));
            Assert.Equal(2, wire.Uploads.Count);
            Assert.Equal(wire.Uploads[0], wire.Uploads[1]);
        }
        finally { path.Delete(true); }
    }

    private static HttpClient Client(Wire wire) => new(wire) { BaseAddress = new("https://sync.invalid/") };

    private sealed class Wire(string outcome, string? damage = null) : HttpMessageHandler
    {
        internal string Outcome = outcome;
        internal string? Damage = damage;
        internal List<string> Uploads { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/info", StringComparison.Ordinal))
                return Reply(new { maxBodyBytes = 1048576 });
            if (request.Method == HttpMethod.Get)
            {
                var original = JsonNode.Parse(Uploads[0])!;
                var delta = new { seq = 1, recordType = original["recordType"], recordId = original["recordId"],
                    revision = original["revision"], deleted = false, body = original["body"] };
                return Reply(new { deltas = new[] { delta }, nextCursor = "one", hasMore = false });
            }
            Uploads.Add(await request.Content!.ReadAsStringAsync(ct));
            var push = JsonNode.Parse(Uploads[^1])!;
            var receipt = new JsonObject { ["opId"] = push["opId"]!.DeepClone(), ["recordId"] = push["recordId"]!.DeepClone(),
                ["revision"] = Outcome == "conflict" ? "remote" : push["revision"]!.GetValue<string>(), ["seq"] = 1 };
            switch (Damage)
            {
                case "negative": receipt["seq"] = -1; break;
                case "text": receipt["seq"] = "1"; break;
                case "missing-opId": receipt.Remove("opId"); break;
                case "missing-seq": receipt.Remove("seq"); break;
                case not null: receipt[Damage] = "unrelated"; break;
            }
            return Outcome == "conflict" ? Reply(new { outcome = Outcome, receipt, canonicalRevision = "remote" })
                : Reply(new { outcome = Outcome, receipt });
        }

        private static HttpResponseMessage Reply(object payload) => new(HttpStatusCode.OK)
            { Content = new StringContent(System.Text.Json.JsonSerializer.Serialize(payload)) };
    }
}
