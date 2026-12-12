using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ecosystem.Sync.MiniClient;

/// <summary>
/// A deliberately tiny client of the eco-sync wire contract for a record type that is not a note: <c>tasks.item</c>
/// (a checklist entry with a text). Written from the JSON schema alone, with its own revision scheme (not the one Numa
/// uses) to show that the server treats revisions and bodies as opaque. It is an outbox plus a replica, nothing more.
/// </summary>
public sealed class MiniClient(HttpClient http, string space, Func<string?> token, string replicaId)
{
    public const string RecordType = "tasks.item";

    public sealed record Item(string Id, string Text, string Revision, bool Deleted);
    private sealed record Op(string OpId, string Id, string Kind, string? Expected, string Revision, string? Text);

    private readonly Dictionary<string, Item> _replica = [];
    private readonly List<Op> _outbox = [];
    private string? _cursor;

    public IReadOnlyDictionary<string, Item> Replica => _replica;
    public int Pending => _outbox.Count;
    public List<string> Outcomes { get; } = [];

    /// <summary>
    /// Test support: the replica, the cursor and the unsent operations as JSON, for a test to keep in a file and give back to a new
    /// instance (a restart of the process of a second consumer). Not a store: nothing here is saved by itself.
    /// </summary>
    public string ExportState() => new JsonObject
    {
        ["cursor"] = _cursor,
        ["replica"] = new JsonArray(_replica.Values.Select(i => (JsonNode)new JsonObject { ["id"] = i.Id, ["text"] = i.Text, ["revision"] = i.Revision, ["deleted"] = i.Deleted }).ToArray()),
        ["outbox"] = new JsonArray(_outbox.Select(o => (JsonNode)new JsonObject { ["opId"] = o.OpId, ["id"] = o.Id, ["kind"] = o.Kind, ["expected"] = o.Expected, ["revision"] = o.Revision, ["text"] = o.Text }).ToArray()),
    }.ToJsonString();

    public void ImportState(string json)
    {
        var o = JsonNode.Parse(json)!.AsObject();
        _cursor = (string?)o["cursor"];
        _replica.Clear(); _outbox.Clear();
        foreach (var i in o["replica"]!.AsArray()) _replica[(string)i!["id"]!] = new Item((string)i["id"]!, (string)i["text"]!, (string)i["revision"]!, (bool)i["deleted"]!);
        foreach (var x in o["outbox"]!.AsArray()) _outbox.Add(new Op((string)x!["opId"]!, (string)x["id"]!, (string)x["kind"]!, (string?)x["expected"], (string)x["revision"]!, (string?)x["text"]));
    }

    public static string RevisionOf(string text) => "t1-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant()[..16];

    public void Set(string id, string text)
    {
        var expected = LastRevision(id);
        _outbox.Add(new Op(Guid.NewGuid().ToString("N"), id, "put", expected, RevisionOf(text), text));
    }

    public void Remove(string id) =>
        _outbox.Add(new Op(Guid.NewGuid().ToString("N"), id, "delete", LastRevision(id), "tomb-" + id, null));

    private string? LastRevision(string id) => _outbox.LastOrDefault(o => o.Id == id)?.Revision ?? _replica.GetValueOrDefault(id)?.Revision;

    /// <summary>Sends the outbox in order. A network failure leaves everything pending (and the op id is kept for the retry).</summary>
    public async Task<int> PushAsync(CancellationToken ct = default)
    {
        var sent = 0;
        while (_outbox.Count > 0)
        {
            var op = _outbox[0];
            var body = new JsonObject
            {
                ["replicaId"] = replicaId, ["opId"] = op.OpId, ["recordType"] = RecordType, ["recordId"] = op.Id,
                ["kind"] = op.Kind, ["expectedRevision"] = op.Expected, ["revision"] = op.Revision,
            };
            if (op.Text is not null)
            {
                body["body"] = op.Text;
                body["bodyHash"] = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(op.Text))).ToLowerInvariant();
            }
            using var req = new HttpRequestMessage(HttpMethod.Post, $"eco-sync/v1/spaces/{space}/push") { Content = JsonContent.Create(body) };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token());
            using var res = await http.SendAsync(req, ct); // HttpRequestException here: stays pending
            res.EnsureSuccessStatusCode();
            var json = (await res.Content.ReadFromJsonAsync<JsonObject>(ct))!;
            var outcome = (string)json["outcome"]!;
            Outcomes.Add(outcome);
            _outbox.RemoveAt(0);
            sent++;
            if (outcome is "accepted" or "duplicate")
                _replica[op.Id] = new Item(op.Id, op.Text ?? "", op.Revision, op.Kind == "delete");
            else
            {
                // conflict / rejected: drop the dependent chain; a later pull brings the canonical state
                _outbox.RemoveAll(o => o.Id == op.Id);
            }
        }
        return sent;
    }

    public async Task<int> PullAsync(CancellationToken ct = default)
    {
        var applied = 0;
        while (true)
        {
            var url = $"eco-sync/v1/spaces/{space}/pull?limit=50&type={RecordType}" + (_cursor is null ? "" : "&cursor=" + Uri.EscapeDataString(_cursor));
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token());
            using var res = await http.SendAsync(req, ct);
            res.EnsureSuccessStatusCode();
            var page = (await res.Content.ReadFromJsonAsync<JsonObject>(ct))!;
            foreach (var d in page["deltas"]!.AsArray())
            {
                var id = (string)d!["recordId"]!;
                if (_replica.GetValueOrDefault(id) is { Deleted: true }) continue;
                _replica[id] = new Item(id, (string?)d["body"] ?? "", (string)d["revision"]!, (bool)d["deleted"]!);
                applied++;
            }
            _cursor = (string?)page["nextCursor"];
            if (!(bool)page["hasMore"]!) return applied;
        }
    }
}
