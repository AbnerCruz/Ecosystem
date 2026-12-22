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

    private static async Task<VerifiedReceipt> ReadVerifiedAsync(HttpClient http, string instance, string principal,
        JsonObject message, JsonObject artifact, CancellationToken ct)
    {
        async Task<JsonNode> Data(string path, object? args = null)
        {
            using var response = args == null ? await http.GetAsync("api/v1/" + path, ct)
                : await http.PostAsJsonAsync("api/v1/commands/" + path, args, ct);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<JsonObject>(ct))?["data"] ?? throw new InvalidDataException();
        }

        var account = await Data("whoami");
        if (string.IsNullOrWhiteSpace(instance) || string.IsNullOrWhiteSpace(principal) ||
            (string?)account["instance_id"] != instance || (string?)account["you"] != principal ||
            (bool?)account["is_owner"] != false) throw new InvalidDataException();

        var conversation = (string?)message["conversation_id"];
        var seq = (long?)message["seq"];
        var id = (string?)artifact["id"];
        if (string.IsNullOrWhiteSpace(conversation) || seq is null or <= 0 || string.IsNullOrWhiteSpace(id) ||
            string.IsNullOrWhiteSpace((string?)message["id"])) throw new InvalidDataException();
        var page = await Data("messages.list", new { conversation_id = conversation, after_seq = seq - 1, limit = 1 });
        if (page["items"] is not JsonArray { Count: 1 } items || items[0] is not JsonObject row ||
            (string?)row["conversation_id"] != conversation || (long?)row["seq"] != seq ||
            (string?)row["id"] != (string?)message["id"] || row["refs"] is not JsonArray refs ||
            !refs.Any(reference => (string?)reference == id)) throw new InvalidDataException();

        var file = await Data("artifacts.read", new { id });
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
