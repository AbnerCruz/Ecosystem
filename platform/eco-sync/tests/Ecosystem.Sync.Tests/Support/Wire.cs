using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Ecosystem.Sync.Tests;

/// <summary>Raw wire helpers: the tests speak the JSON contract directly, not through the server's own types.</summary>
public static class W
{
    public static string Hash(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s))).ToLowerInvariant();

    public static JsonObject Put(string op, string id, string text, string? expected, string? revision = null, string? key = null, string type = "test.rec", string replica = "r1") => new()
    {
        ["replicaId"] = replica, ["opId"] = op, ["recordType"] = type, ["recordId"] = id, ["kind"] = "put",
        ["expectedRevision"] = expected, ["revision"] = revision ?? "rev-" + Hash(text)[..12], ["key"] = key, ["body"] = text, ["bodyHash"] = Hash(text),
    };

    public static JsonObject Delete(string op, string id, string? expected, string type = "test.rec", string replica = "r1") => new()
    {
        ["replicaId"] = replica, ["opId"] = op, ["recordType"] = type, ["recordId"] = id, ["kind"] = "delete",
        ["expectedRevision"] = expected, ["revision"] = "tomb-" + id,
    };

    public static async Task<(HttpStatusCode Status, JsonObject? Json)> Push(HttpClient h, string? token, string space, JsonNode body) =>
        await Send(h, token, HttpMethod.Post, $"eco-sync/v1/spaces/{space}/push", body.ToJsonString());

    public static async Task<(HttpStatusCode Status, JsonObject? Json)> PushRaw(HttpClient h, string? token, string space, string rawJson) =>
        await Send(h, token, HttpMethod.Post, $"eco-sync/v1/spaces/{space}/push", rawJson);

    public static async Task<(HttpStatusCode Status, JsonObject? Json)> Pull(HttpClient h, string? token, string space, string query = "") =>
        await Send(h, token, HttpMethod.Get, $"eco-sync/v1/spaces/{space}/pull{query}", null);

    private static async Task<(HttpStatusCode, JsonObject?)> Send(HttpClient h, string? token, HttpMethod method, string url, string? content)
    {
        using var req = new HttpRequestMessage(method, url);
        if (token is not null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (content is not null) req.Content = new StringContent(content, Encoding.UTF8, "application/json");
        using var res = await h.SendAsync(req, TestContext.Current.CancellationToken);
        var text = await res.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        return (res.StatusCode, string.IsNullOrEmpty(text) ? null : JsonNode.Parse(text) as JsonObject);
    }
}
