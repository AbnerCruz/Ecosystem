using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Ecosystem.Sync.Tests;

[Collection("mai-process")]
public sealed class ConversationHttpTests
{
    [Fact]
    public async Task TwoHttpClientsKeepOneConversationAndOneReceiptAcrossAServerRestart()
    {
        var directory = Directory.CreateTempSubdirectory("eco-messages-http-");
        try
        {
            await using var server = new CourseEndToEndTests.MaiProcess(directory.FullName);
            using var scope = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            var ct = scope.Token;
            await server.StartAsync(ct);
            var reader = await server.Cmd("principals.create_human", new() { ["name"] = "Leitora" });
            var writer = await server.Cmd("principals.create_human", new() { ["name"] = "Autora" });
            var readerId = reader["id"]!.GetValue<string>();
            var writerId = writer["id"]!.GetValue<string>();
            using var readClient = Client(server.BaseAddress, reader["token"]!.GetValue<string>());
            using var writeClient = Client(server.BaseAddress, writer["token"]!.GetValue<string>());
            var conv = (await Post(writeClient, "conversations.create", new
            {
                title = "Notas de estudo", participants = new[] { readerId }
            }, ct))["id"]!.GetValue<string>();
            var request = new { conversation_id = conv, body = "Leia o primeiro rascunho.", client_request_id = "draft-send-1" };
            var first = await Post(writeClient, "messages.send", request, ct);

            server.Kill();
            await server.StartAsync(ct);
            Assert.True(JsonNode.DeepEquals(first, await Post(writeClient, "messages.send", request, ct)));
            var items = Assert.IsType<JsonArray>((await Post(readClient, "messages.list", new { conversation_id = conv }, ct))["items"]);
            var message = Assert.Single(items)!;
            Assert.Equal(writerId, message["sender_id"]!.GetValue<string>());
            Assert.Equal(first["id"]!.GetValue<string>(), message["id"]!.GetValue<string>());
            var reply = await Post(readClient, "messages.send", new
            {
                conversation_id = conv, body = "Recebi.", client_request_id = "reader-reply-1"
            }, ct);
            var after = await Post(writeClient, "messages.list", new { conversation_id = conv, after_seq = 1 }, ct);
            var observedReply = Assert.Single(Assert.IsType<JsonArray>(after["items"]))!;
            Assert.Equal(readerId, observedReply["sender_id"]!.GetValue<string>());
            Assert.Equal(reply["id"]!.GetValue<string>(), observedReply["id"]!.GetValue<string>());
            Assert.Equal(2L, observedReply["seq"]!.GetValue<long>());

            using var conflict = await writeClient.PostAsJsonAsync("api/v1/commands/messages.send",
                new { conversation_id = conv, body = "Outro rascunho", client_request_id = "draft-send-1" }, ct);
            Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
            Assert.Equal("idempotency_conflict", (await conflict.Content.ReadFromJsonAsync<JsonNode>(cancellationToken: ct))!["error"]!["code"]!.GetValue<string>());
        }
        finally { directory.Delete(recursive: true); }
    }

    private static HttpClient Client(Uri address, string token)
    {
        var client = new HttpClient { BaseAddress = address, Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static async Task<JsonNode> Post(HttpClient client, string name, object args, CancellationToken ct)
    {
        using var response = await client.PostAsJsonAsync("api/v1/commands/" + name, args, ct);
        var result = await response.Content.ReadFromJsonAsync<JsonNode>(cancellationToken: ct);
        Assert.True(response.IsSuccessStatusCode, $"{name}: HTTP {(int)response.StatusCode} ({result?["error"]?["code"]})");
        return result!["data"]!;
    }
}
