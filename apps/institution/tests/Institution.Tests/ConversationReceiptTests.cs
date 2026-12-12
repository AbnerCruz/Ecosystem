using System.Text.Json.Nodes;
using Institution.Core;
using Institution.Core.Application;
using Institution.Core.Storage;
using Microsoft.Data.Sqlite;

namespace Institution.Tests;

public sealed class ConversationReceiptTests
{
    private static JsonObject Message(string conversation, string key, string body) => new()
    {
        ["conversation_id"] = conversation, ["body"] = body, ["client_request_id"] = key,
    };

    [Fact]
    public async Task TwoClients_SeeOneHistory_AndRetryReturnsOneReceiptAfterReopening()
    {
        using var t = new Inst();
        var agentId = t.Agent("Leitora", null, "messages.*");
        var conv = t.Id("conversations.create", new() { ["title"] = "Estudo", ["participants"] = new JsonArray(agentId) });
        var first = t.P.Execute(t.Owner, "messages.send", Message(conv, "send-001", "Bons estudos"))!;
        var reopened = new Platform(new PlatformOptions { DataDir = t.Dir }, t.Clock);
        var secondClient = reopened.ActorFor(agentId);
        var calls = Enumerable.Range(0, 6).Select(_ => Task.Run(() =>
            reopened.Execute(reopened.Authenticate(t.OwnerToken)!, "messages.send", Message(conv, "send-001", "Bons estudos"))!));
        foreach (var retry in await Task.WhenAll(calls)) Assert.True(JsonNode.DeepEquals(first, retry));

        var received = Assert.IsType<JsonObject>(reopened.Execute(secondClient, "messages.list", new() { ["conversation_id"] = conv }));
        var row = Assert.Single(Assert.IsType<JsonArray>(received["items"]))!;
        Assert.Equal(first["id"]!.ToString(), row["id"]!.ToString());
        Assert.Equal(t.Owner.PrincipalId, row["sender_id"]!.ToString());
        Assert.Equal("Bons estudos", row["body"]!.ToString());
        Assert.False(Assert.IsType<JsonObject>(row).ContainsKey("client_request_id"));
        Assert.Equal(1L, reopened.Db.Read(c => (long)Db.Scalar(c, null, "SELECT COUNT(*) FROM jobs")!));

        var reply = reopened.Execute(secondClient, "messages.send", Message(conv, "send-001", "Recebi"))!;
        Assert.Equal(2L, reply["seq"]!.GetValue<long>());
        var ownerHistory = t.P.Execute(t.Owner, "messages.list", new() { ["conversation_id"] = conv, ["after_seq"] = 1 });
        Assert.Equal(agentId, Assert.Single(Assert.IsType<JsonArray>(ownerHistory!["items"]))!["sender_id"]!.ToString());
    }

    [Fact]
    public void AKeyCannotAcknowledgeADifferentDraft()
    {
        using var t = new Inst();
        var conv = t.Id("conversations.create", new() { ["title"] = "Estudo", ["participants"] = new JsonArray() });
        var args = Message(conv, "draft-1", "Original");
        args["refs"] = new JsonArray("ref-one");
        t.P.Execute(t.Owner, "messages.send", args);
        var changed = Message(conv, "draft-1", "Original");
        changed["refs"] = new JsonArray("ref-two");
        Ex.Throws(() => t.P.Execute(t.Owner, "messages.send", changed), "idempotency_conflict");
        Ex.Throws(() => t.P.Execute(t.Owner, "messages.send", Message(conv, "draft-1", "Mudou")), "idempotency_conflict");
        var items = t.P.Execute(t.Owner, "messages.list", new() { ["conversation_id"] = conv });
        Assert.Single(Assert.IsType<JsonArray>(items!["items"]));
    }
    [Fact]
    public void EachClientUsesExactlyOneReceiptModeAndLegacyStillReadsTheOriginal()
    {
        using var t = new Inst();
        var recipient = t.Id("principals.create_human", new() { ["name"] = "Leitora" });
        var direct = new JsonObject { ["to_principal_id"] = recipient, ["body"] = "Bons estudos." };
        var first = t.P.Execute(t.Owner, "messages.send", direct, "legacy-sent")!;
        Assert.True(JsonNode.DeepEquals(first, t.P.Execute(t.Owner, "messages.send", direct, "legacy-sent")));
        var conv = first["conversation_id"]!.ToString();
        var unsupported = Message(conv, "new-client", "Valide a configuração.");
        Ex.Throws(() => t.P.Execute(t.Owner, "messages.send", unsupported, "new-legacy"), "invalid_argument");
        var history = t.P.Execute(t.Owner, "messages.list", new() { ["conversation_id"] = conv });
        Assert.Single(Assert.IsType<JsonArray>(history!["items"]));
    }

    [Fact]
    public void TheCommandAuditDoesNotCopyMessageContentOrIdentifiersForRetry()
    {
        using var t = new Inst();
        var conv = t.Id("conversations.create", new() { ["title"] = "Estudo", ["participants"] = new JsonArray() });
        var args = Message(conv, "audit-test-1", "Conteúdo privado da conversa");
        args["refs"] = new JsonArray("ref-test-01");
        t.P.Execute(t.Owner, "messages.send", args);
        var metadata = t.P.Db.Read(c => (string)Db.Scalar(c, null, "SELECT params FROM audit WHERE action='messages.send'")!);
        var audit = Assert.IsType<JsonObject>(JsonNode.Parse(metadata));
        Assert.Equal(conv, audit["conversation_id"]!.ToString());
        Assert.True(audit["has_references"]!.GetValue<bool>());
        Assert.DoesNotContain("Conteúdo privado", metadata);
        Assert.DoesNotContain("audit-test-1", metadata);
        Assert.DoesNotContain("ref-test-01", metadata);
    }

    [Fact]
    public void SchemaFourHistoryRemainsReadableAfterTheAdditiveUpgrade()
    {
        var dir = Directory.CreateTempSubdirectory("inst-messages-v4-");
        var path = System.IO.Path.Combine(dir.FullName, "fixture.db");
        try
        {
            using (var c = new SqliteConnection("Data Source=" + path + ";Pooling=False"))
            {
                c.Open();
                Db.Exec(c, null, """
                    CREATE TABLE schema_version(version INTEGER NOT NULL);
                    INSERT INTO schema_version VALUES (4);
                    CREATE TABLE messages(
                         id TEXT PRIMARY KEY, conversation_id TEXT NOT NULL, seq INTEGER NOT NULL, sender_id TEXT NOT NULL,
                         body TEXT NOT NULL, refs TEXT NOT NULL DEFAULT '[]', correlation_id TEXT, created_at TEXT NOT NULL,
                         UNIQUE(conversation_id, seq));
                    INSERT INTO messages(id, conversation_id, seq, sender_id, body, created_at)
                        VALUES('msg-before','cnv-01',7,'actor-before','histórico preservado','2026-12-12');
                    """);
                Migrations.Apply(c);
                Migrations.Apply(c);
                var row = Db.Row(c, null, "SELECT id,seq,sender_id,body,client_request_id FROM messages")!;
                Assert.Equal("msg-before", row["id"]);
                Assert.Equal(7L, row["seq"]);
                Assert.Equal("actor-before", row["sender_id"]);
                Assert.Equal("histórico preservado", row["body"]);
                Assert.Null(row["client_request_id"]);
                Assert.Equal(5L, Db.Scalar(c, null, "SELECT MAX(version) FROM schema_version"));
            }
        }
        finally { dir.Delete(true); }
    }

}
