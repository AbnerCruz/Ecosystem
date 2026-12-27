using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Ecosystem.Sync.MiniClient;

// Read only the text identified by both receipts. A conversation reference never grants artifact access.
public static class ReceiptReader
{
    public sealed record ExpectedProvenance(string SenderId, string SenderKind, string OwnerId, string Source);

    public sealed record Provenance(string ConversationId, string MessageId, long Sequence, string SenderId,
        string SenderKind, string ArtifactId, long ArtifactVersion, string ArtifactSha256, string OwnerId,
        bool SourceVerified);

    private sealed record VerifiedReceipt(string Body, JsonObject Message, JsonNode Artifact, string ArtifactSha256);

    public static async Task<string> ReadAsync(HttpClient http, string instance, string principal,
        JsonObject message, JsonObject artifact, CancellationToken ct) =>
        (await ReadVerifiedAsync(http, instance, principal, message, artifact, ct)).Body;

    public static async Task<Provenance> ReadProvenanceAsync(HttpClient http, string instance, string principal,
        JsonObject message, JsonObject artifact, ExpectedProvenance expected, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(expected.SenderId) || string.IsNullOrWhiteSpace(expected.OwnerId) ||
            string.IsNullOrWhiteSpace(expected.Source) || expected.SenderKind is not ("human" or "agent" or "service"))
            throw new InvalidDataException();

        var verified = await ReadVerifiedAsync(http, instance, principal, message, artifact, ct);
        if ((string?)verified.Message["sender_id"] != expected.SenderId ||
            (string?)verified.Message["sender_kind"] != expected.SenderKind ||
            (string?)verified.Artifact["owner_id"] != expected.OwnerId ||
            (string?)verified.Artifact["source"] != expected.Source)
            throw new InvalidDataException();

        // A source string is compared literally. It does not establish execution or authorship of the content.
        return new((string)verified.Message["conversation_id"]!, (string)verified.Message["id"]!,
            (long)verified.Message["seq"]!, expected.SenderId, expected.SenderKind,
            (string)verified.Artifact["id"]!, (long)verified.Artifact["version"]!, verified.ArtifactSha256,
            expected.OwnerId, SourceVerified: true);
    }

    public sealed record Delivery(string RequestId, string ExecutionId, Provenance Receipt);

    public static async Task<Delivery> ReadDeliveryAsync(HttpClient http, JsonObject input, CancellationToken ct)
    {
        var expected = input["expected"];
        var agent = (string?)expected?["agent_id"];
        var execution = (string?)expected?["execution_id"];
        var principal = (string?)input["principal"];
        if (string.IsNullOrWhiteSpace(agent) || string.IsNullOrWhiteSpace(execution) || agent == principal ||
            string.IsNullOrWhiteSpace(principal) || (string?)input["instance"] is not string instance ||
            input["request"] is not JsonObject request || input["message"] is not JsonObject reply ||
            input["artifact"] is not JsonObject artifact)
            throw new InvalidDataException();

        // Discovery describes the queries, never the caller's rights to individual records.
        var api = await http.GetFromJsonAsync<JsonObject>("api/v1/openapi.json", ct);
        if ((string?)api?["info"]?["version"] != "1" || api?["paths"] is not JsonObject paths ||
            await Data(http, "catalog", null, ct) is not JsonArray catalog) throw new InvalidDataException();
        foreach (var command in new[] { "messages.list", "artifacts.read", "executions.list" })
        {
            var matches = catalog.Where(c => (string?)c?["name"] == command).ToArray();
            if ((string?)paths["/api/v1/commands/" + command]?["post"]?["operationId"] != command.Replace('.', '_') ||
                matches.Length != 1 || (string?)matches[0]?["mode"] != "query" || (string?)matches[0]?["auth"] != "self")
                throw new InvalidDataException();
        }

        var receipt = await ReadProvenanceAsync(http, instance, principal, reply, artifact,
            new(agent, "agent", agent, $"principal:{agent}/exec:{execution}"), ct);
        if ((string?)request["conversation_id"] != receipt.ConversationId ||
            (long?)request["seq"] is not long seq || seq >= receipt.Sequence ||
            (string?)request["id"] is not string requestId || requestId == receipt.MessageId)
            throw new InvalidDataException();
        var original = await MessageAsync(http, request, ct);
        if ((string?)original["sender_id"] != principal || (string?)original["sender_kind"] != "human")
            throw new InvalidDataException();

        // The server filters by grant. Hidden, absent or older runs are unverified, never inferred.
        var runs = await Data(http, "executions.list", new { agent_id = agent, limit = 100 }, ct);
        if (runs is not JsonArray rows ||
            rows.Where(r => (string?)r?["id"] == execution).ToArray() is not [JsonObject run] ||
            (string?)run["agent_id"] != agent || (string?)run["state"] != "completed" ||
            (string?)run["trigger"] != "message:" + requestId) throw new InvalidDataException();
        return new(requestId, execution, receipt);
    }

    private static async Task<JsonNode> Data(HttpClient http, string path, object? args, CancellationToken ct)
    {
        using var response = args == null ? await http.GetAsync("api/v1/" + path, ct)
            : await http.PostAsJsonAsync("api/v1/commands/" + path, args, ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonObject>(ct))?["data"] ?? throw new InvalidDataException();
    }

    private static async Task<JsonObject> MessageAsync(HttpClient http, JsonObject message, CancellationToken ct)
    {
        var conversation = (string?)message["conversation_id"];
        var seq = (long?)message["seq"];
        if (string.IsNullOrWhiteSpace(conversation) || seq is null or <= 0 ||
            string.IsNullOrWhiteSpace((string?)message["id"])) throw new InvalidDataException();
        var page = await Data(http, "messages.list", new { conversation_id = conversation, after_seq = seq - 1, limit = 1 }, ct);
        if (page["items"] is not JsonArray { Count: 1 } items || items[0] is not JsonObject row ||
            (string?)row["conversation_id"] != conversation || (long?)row["seq"] != seq ||
            (string?)row["id"] != (string?)message["id"]) throw new InvalidDataException();
        return row;
    }

    private static async Task<VerifiedReceipt> ReadVerifiedAsync(HttpClient http, string instance, string principal,
        JsonObject message, JsonObject artifact, CancellationToken ct)
    {
        var account = await Data(http, "whoami", null, ct);
        if (string.IsNullOrWhiteSpace(instance) || string.IsNullOrWhiteSpace(principal) ||
            (string?)account["instance_id"] != instance || (string?)account["you"] != principal ||
            (bool?)account["is_owner"] != false) throw new InvalidDataException();

        var id = (string?)artifact["id"];
        if (string.IsNullOrWhiteSpace(id)) throw new InvalidDataException();
        var row = await MessageAsync(http, message, ct);
        if (row["refs"] is not JsonArray refs ||
            !refs.Any(reference => (string?)reference == id)) throw new InvalidDataException();

        var file = await Data(http, "artifacts.read", new { id }, ct);
        if ((string?)file["id"] != id || (bool?)file["truncated"] != false || (bool?)file["hash_verified"] != true ||
            (long?)artifact["version"] is not > 0 || (long?)file["version"] != (long?)artifact["version"] ||
            (string?)file["content"] is not string text) throw new InvalidDataException();
        var bytes = Encoding.UTF8.GetBytes(text);
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        if ((long?)artifact["size"] != bytes.Length || (long?)file["size"] != bytes.Length ||
            (string?)artifact["sha256"] != hash || (string?)file["sha256"] != hash) throw new InvalidDataException();
        return new(text, row, file, hash);
    }
}
