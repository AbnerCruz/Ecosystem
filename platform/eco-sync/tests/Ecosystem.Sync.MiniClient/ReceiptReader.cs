using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Ecosystem.Sync.MiniClient;

// Read only the text identified by both receipts. A conversation reference never grants artifact access.
public static class ReceiptReader
{
    public static async Task<string> ReadAsync(HttpClient http, string instance, string principal,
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
        return text;
    }
}
