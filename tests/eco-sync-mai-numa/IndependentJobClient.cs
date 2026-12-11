using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;

namespace Ecosystem.Sync.Tests;

/// <summary>
/// A second consumer of the shared job API, written from the published command catalog and the job contract alone: it names no
/// Numa class and no Mai class (a test guards that), and holds only a token that was granted to submit and read jobs. It is not
/// the Numa client (Urbe.Core.Mai.HttpMaiClient); it exists to show the contract is enough for a consumer that is not Numa.
/// </summary>
public sealed class IndependentJobClient(HttpClient http, string token)
{
    public const string Contract = "eco-job.numa-artifacts.v1";

    public sealed class Failure(string code, string message) : Exception(code + ": " + message)
    {
        public string Code { get; } = code;
    }

    public async Task<JsonObject> SubmitAsync(string linkId, string agentId, string jobKey, string brief, IEnumerable<string>? expectedPaths, CancellationToken ct)
    {
        var args = new JsonObject { ["job_key"] = jobKey, ["link_id"] = linkId, ["agent_id"] = agentId, ["brief"] = brief };
        if (expectedPaths is not null) args["expected_paths"] = new JsonArray(expectedPaths.Select(p => (JsonNode)p).ToArray());   // optional in the contract
        return await CommandAsync("numa.jobs.submit", args, ct);
    }

    public Task<JsonObject> GetAsync(string jobId, CancellationToken ct) => CommandAsync("numa.jobs.get", new JsonObject { ["id"] = jobId }, ct);

    public async Task<JsonObject> CommandAsync(string name, JsonObject args, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "api/v1/commands/" + name) { Content = new StringContent(args.ToJsonString(), Encoding.UTF8, "application/json") };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var res = await http.SendAsync(req, ct);
        var json = JsonNode.Parse(await res.Content.ReadAsStringAsync(ct))!.AsObject();
        if (json["error"] is { } e) throw new Failure((string)e["code"]!, (string)e["message"]!);
        return json["data"]!.AsObject();
    }
}
