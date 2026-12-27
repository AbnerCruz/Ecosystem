using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Ecosystem.Sync.MiniClient;

namespace Ecosystem.Sync.Tests;

public sealed class ProvaDDeliveryTests
{
    private const string Body = "Revisão · privada";
    private static readonly byte[] Bytes = Encoding.UTF8.GetBytes(Body);
    private static readonly string Digest = Convert.ToHexStringLower(SHA256.HashData(Bytes));

    private static JsonObject Input() => JsonSerializerNode(new
    {
        instance = "lab", principal = "person",
        expected = new { agent_id = "writer", execution_id = "run" },
        request = new { conversation_id = "room", id = "question", seq = 4 },
        message = new { conversation_id = "room", id = "reply", seq = 7 },
        artifact = new { id = "art_note", version = 2, sha256 = Digest, size = Bytes.Length }
    });

    private static JsonObject JsonSerializerNode(object value) =>
        System.Text.Json.JsonSerializer.SerializeToNode(value)!.AsObject();

    private sealed class Service(string scenario) : HttpMessageHandler
    {
        private static readonly string[] Queries = ["messages.list", "artifacts.read", "executions.list"];
        public int Reads { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            static HttpResponseMessage Ok(object result) => new(HttpStatusCode.OK) { Content = JsonContent.Create(result) };
            static HttpResponseMessage Data(object data) => Ok(new { data });
            var path = request.RequestUri!.AbsolutePath;
            if (request.Method == HttpMethod.Get)
                return path switch
                {
                    "/api/v1/openapi.json" => Ok(new { info = new { version = "1" }, paths = Queries.ToDictionary(
                        q => "/api/v1/commands/" + q, q => new { post = new { operationId = q.Replace('.', '_') } }) }),
                    "/api/v1/catalog" => Data(Queries.Select(name => new { name, auth = "self",
                        mode = scenario == "mutation" && name == "executions.list" ? "mutate" : "query" })),
                    "/api/v1/whoami" => Data(new { you = "person", instance_id = "lab", is_owner = false }),
                    _ => throw new InvalidOperationException()
                };
            Assert.Equal(HttpMethod.Post, request.Method);
            var args = (await request.Content!.ReadFromJsonAsync<JsonObject>(ct))!;
            Reads++;
            switch (path)
            {
                case "/api/v1/commands/messages.list":
                    Assert.Equal("room", (string?)args["conversation_id"]);
                    Assert.Equal(1, (int)args["limit"]!);
                    if ((long)args["after_seq"]! == 3)
                        return Data(new { items = new[] { new { conversation_id = "room", id = "question",
                            seq = 4, sender_kind = "human", sender_id = scenario == "peer" ? "peer" : "person" } } });
                    Assert.Equal(6, (long)args["after_seq"]!);
                    return Data(new { items = new[] { new { conversation_id = "room", id = "reply", seq = 7,
                        sender_kind = "agent", sender_id = "writer", refs = new[] { "art_note" } } } });
                case "/api/v1/commands/artifacts.read":
                    Assert.Equal("art_note", (string?)args["id"]);
                    return Data(new { id = "art_note", owner_id = "writer", version = 2, size = Bytes.Length,
                        source = scenario == "other-source" ? "principal:writer/exec:other" : "principal:writer/exec:run",
                        content = Body, sha256 = Digest, truncated = false, hash_verified = true });
                case "/api/v1/commands/executions.list":
                    Assert.Equal("writer", (string?)args["agent_id"]);
                    Assert.Equal(100, (int)args["limit"]!);
                    var run = new { id = "run", agent_id = scenario == "other-agent" ? "other" : "writer",
                        trigger = scenario == "other-request" ? "message:other" : "message:question",
                        state = scenario == "pending" ? "running" : "completed" };
                    return Data(Enumerable.Repeat(run, scenario switch { "hidden" => 0, "duplicate" => 2, _ => 1 }));
                default: throw new InvalidOperationException();
            }
        }
    }

    [Fact]
    public async Task CompletedRunBindsOwnRequestToVerifiedArtifactWithoutReturningText()
    {
        using var client = new HttpClient(new Service("ok")) { BaseAddress = new Uri("http://127.0.0.1/") };
        var result = await ReceiptReader.ReadDeliveryAsync(client, Input(), TestContext.Current.CancellationToken);
        Assert.Equal("question", result.RequestId);
        Assert.Equal("run", result.ExecutionId);
        Assert.Equal(Digest, result.Receipt.ArtifactSha256);
        Assert.DoesNotContain("privada", JsonSerializerNode(result).ToJsonString());
    }

    [Theory]
    [InlineData("peer")]
    [InlineData("other-request")]
    [InlineData("other-agent")]
    [InlineData("other-source")]
    [InlineData("pending")]
    [InlineData("duplicate")]
    [InlineData("hidden")]
    [InlineData("mutation")]
    public async Task ProvenanceAloneCannotProveDelivery(string scenario)
    {
        var service = new Service(scenario);
        using var client = new HttpClient(service) { BaseAddress = new Uri("http://127.0.0.1/") };
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            ReceiptReader.ReadDeliveryAsync(client, Input(), TestContext.Current.CancellationToken));
        if (scenario == "mutation") Assert.Equal(0, service.Reads);
    }
}
