using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Urbe.Core.Sync;

/// <summary>
/// <see cref="ISyncAuthority"/> over HTTP, speaking the eco-sync wire contract v1 (JSON; schema at
/// <c>platform/eco-sync/contract/eco-sync-wire.v1.schema.json</c>). The contract is followed from the schema alone: there is no
/// project or code reference to the server (NN-002, NN-007). A note is the record type <see cref="RecordType"/>, its path is
/// the record key and its revision is the content-addressed one the engine already predicts.
/// Transport trouble (no answer, timeout, 5xx, 429, and 401/403/404 until the person fixes the grant) is signalled with the
/// exceptions the engine treats as "try again later"; a request the server refuses as malformed or too large becomes a
/// visible <see cref="SyncPushResult.Rejected"/> of the operation.
/// </summary>
public sealed class HttpSyncAuthority : ISyncAuthority, ISyncRecordAuthority
{
    public const string RecordType = "numa.note";
    /// <summary>Largest answer buffered: a page of the default limit (100 records) at the server's largest body (1 MiB) fits.</summary>
    public const long MaxAnswerBytes = 128L << 20;

    private readonly HttpClient _http;
    private readonly string _space;
    private readonly Func<string?> _token;

    /// <param name="http">Its <c>BaseAddress</c> is the server root. The caller owns the client and its timeout.</param>
    /// <param name="spaceId">The space of this vault at the server.</param>
    /// <param name="bearerToken">Read on every request, so a renewed token takes effect at once.</param>
    public HttpSyncAuthority(HttpClient http, string spaceId, Func<string?> bearerToken)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(bearerToken);
        if (http.BaseAddress is null) throw new ArgumentException("O HttpClient precisa de BaseAddress.", nameof(http));
        if (string.IsNullOrWhiteSpace(spaceId)) throw new ArgumentException("Espaço vazio.", nameof(spaceId));
        _http = http;
        // an answer is buffered whole: never more than this (the default is 2 GB, a hostile or broken server could exhaust a phone); beyond it the call fails as transport trouble
        try { if (http.MaxResponseContentBufferSize > MaxAnswerBytes) http.MaxResponseContentBufferSize = MaxAnswerBytes; }
        catch (InvalidOperationException) { /* the caller already used this client: its own limit stands */ }
        _space = Uri.EscapeDataString(spaceId);
        _token = bearerToken;
    }

    public SyncPushResult Push(SyncPushRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var kind = request.Kind switch { SyncOperationKind.Edit => "put", SyncOperationKind.Rename => "rekey", _ => "delete" };
        var revision = request.Kind == SyncOperationKind.Delete
            ? SyncRevision.Tombstone(request.NoteId)
            : SyncRevision.OfHash(request.Path, request.ContentHash ?? throw new InvalidDataException("Operação sem conteúdo."));
        var wire = new JsonObject
        {
            ["replicaId"] = request.ReplicaId,
            ["opId"] = request.OpId.ToString("D"),
            ["recordType"] = RecordType,
            ["recordId"] = request.NoteId,
            ["kind"] = kind,
            ["expectedRevision"] = request.BaseRevision,
            ["revision"] = revision,
        };
        if (request.Kind != SyncOperationKind.Delete) wire["key"] = request.Path;
        if (request.Kind == SyncOperationKind.Edit) { wire["body"] = request.Content; wire["bodyHash"] = request.ContentHash; }
        else if (request.Kind == SyncOperationKind.Rename) wire["bodyHash"] = request.ContentHash;

        using var message = new HttpRequestMessage(HttpMethod.Post, $"eco-sync/v1/spaces/{_space}/push")
        {
            Content = new StringContent(wire.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        using var response = Send(message);
        var status = response.StatusCode;
        if (status is HttpStatusCode.BadRequest or HttpStatusCode.RequestEntityTooLarge)
            return new SyncPushResult.Rejected(SyncRejection.Invalid, "o servidor recusou a requisição (" + (int)status + "): " + ErrorMessage(response));
        Require200(response);
        var json = ReadJson(response);
        var outcome = Str(json, "outcome");
        switch (outcome)
        {
            case "accepted": return new SyncPushResult.Accepted(Receipt(json, request, SyncReceiptOutcome.Accepted));
            case "duplicate": return new SyncPushResult.Duplicate(Receipt(json, request, SyncReceiptOutcome.Accepted));
            case "conflict":
                return new SyncPushResult.Conflict(Receipt(json, request, SyncReceiptOutcome.Conflict), Str(json, "canonicalRevision"));
            case "rejected":
                var reason = Str(json, "reason") switch
                {
                    "keyMismatch" => SyncRejection.KeyMismatch,
                    "tombstoned" => SyncRejection.Tombstoned,
                    "keyCollision" => SyncRejection.PathCollision,
                    _ => SyncRejection.Invalid,
                };
                return new SyncPushResult.Rejected(reason, json["message"]?.GetValue<string>() ?? "recusada");
            default: throw new SyncProtocolException("Resposta desconhecida do servidor de sincronização.");
        }
    }

    public SyncPullPage Pull(string? cursor, int limit)
    {
        var url = $"eco-sync/v1/spaces/{_space}/pull?limit={limit}&type={RecordType}";
        if (cursor is not null) url += "&cursor=" + Uri.EscapeDataString(cursor);
        using var message = new HttpRequestMessage(HttpMethod.Get, url);
        using var response = Send(message);
        // a 400 on a pull that carried a cursor and whose error names the cursor is the server refusing that cursor; any other failure stays what it was
        if (cursor is not null && response.StatusCode == HttpStatusCode.BadRequest
            && ErrorMessage(response) is var refusal && refusal.Contains("cursor", StringComparison.OrdinalIgnoreCase))
            throw new SyncCursorRejectedException(refusal);
        Require200(response);
        var json = ReadJson(response);
        if (json["deltas"] is not JsonArray array) throw new SyncProtocolException("Página sem deltas.");
        var deltas = new List<SyncDelta>(array.Count);
        foreach (var node in array)
        {
            if (node is not JsonObject d) throw new SyncProtocolException("Delta inválido.");
            var deleted = d["deleted"]?.GetValue<bool>() ?? throw new SyncProtocolException("Delta sem 'deleted'.");
            deltas.Add(new SyncDelta(d["seq"]?.GetValue<long>() ?? throw new SyncProtocolException("Delta sem 'seq'."),
                Str(d, "recordId"), Str(d, "revision"), d["key"]?.GetValue<string>() ?? "", deleted, d["body"]?.GetValue<string>()));
        }
        return new SyncPullPage(deltas, json["nextCursor"]?.GetValue<string>(), json["hasMore"]?.GetValue<bool>() ?? false);
    }

    // ---- generic records (folders, attachments and their chunks), the same wire calls with another record type

    private long? _maxBody;

    /// <summary>The server's largest record body, from GET /info (asked once, then remembered).</summary>
    public long MaxBodyBytes()
    {
        if (_maxBody is { } known) return known;
        using var message = new HttpRequestMessage(HttpMethod.Get, "eco-sync/v1/info");
        using var response = Send(message);
        Require200(response);
        var json = ReadJson(response);
        var max = json["maxBodyBytes"]?.GetValue<long>() ?? throw new SyncProtocolException("Resposta de /info sem 'maxBodyBytes'.");
        if (max < 1024) throw new SyncProtocolException("Limite de corpo do servidor inválido.");
        return (_maxBody = max).Value;
    }

    public RecordPushResult PushRecord(RecordPush push)
    {
        ArgumentNullException.ThrowIfNull(push);
        var wire = new JsonObject
        {
            ["replicaId"] = push.ReplicaId,
            ["opId"] = push.OpId.ToString("D"),
            ["recordType"] = push.RecordType,
            ["recordId"] = push.RecordId,
            ["kind"] = push.Kind switch { RecordPushKind.Put => "put", RecordPushKind.Rekey => "rekey", _ => "delete" },
            ["expectedRevision"] = push.ExpectedRevision,
            ["revision"] = push.Revision,
        };
        if (push.Key is not null) wire["key"] = push.Key;
        if (push.Body is not null) wire["body"] = push.Body;
        if (push.BodyHash is not null) wire["bodyHash"] = push.BodyHash;
        using var message = new HttpRequestMessage(HttpMethod.Post, $"eco-sync/v1/spaces/{_space}/push")
        {
            Content = new StringContent(wire.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        using var response = Send(message);
        var status = response.StatusCode;
        if (status is HttpStatusCode.BadRequest or HttpStatusCode.RequestEntityTooLarge)
            return new RecordPushResult.Rejected(SyncRejection.Invalid, "o servidor recusou a requisição (" + (int)status + "): " + ErrorMessage(response));
        Require200(response);
        var json = ReadJson(response);
        (long Seq, string Revision) Receipt()
        {
            if (json["receipt"] is not JsonObject r) throw new SyncProtocolException("Resposta sem recibo.");
            return (r["seq"]?.GetValue<long>() ?? throw new SyncProtocolException("Recibo sem 'seq'."), Str(r, "revision"));
        }
        switch (Str(json, "outcome"))
        {
            case "accepted": { var (seq, rev) = Receipt(); return new RecordPushResult.Accepted(seq, rev); }
            case "duplicate": { var (seq, rev) = Receipt(); return new RecordPushResult.Duplicate(seq, rev); }
            case "conflict": return new RecordPushResult.Conflict(Str(json, "canonicalRevision"));
            case "rejected":
                var reason = Str(json, "reason") switch
                {
                    "keyMismatch" => SyncRejection.KeyMismatch,
                    "tombstoned" => SyncRejection.Tombstoned,
                    "keyCollision" => SyncRejection.PathCollision,
                    _ => SyncRejection.Invalid,
                };
                return new RecordPushResult.Rejected(reason, json["message"]?.GetValue<string>() ?? "recusada");
            default: throw new SyncProtocolException("Resposta desconhecida do servidor de sincronização.");
        }
    }

    public RecordPage PullRecords(string recordType, string? cursor, int limit)
    {
        var url = $"eco-sync/v1/spaces/{_space}/pull?limit={limit}&type={Uri.EscapeDataString(recordType)}";
        if (cursor is not null) url += "&cursor=" + Uri.EscapeDataString(cursor);
        using var message = new HttpRequestMessage(HttpMethod.Get, url);
        using var response = Send(message);
        Require200(response);
        var json = ReadJson(response);
        if (json["deltas"] is not JsonArray array) throw new SyncProtocolException("Página sem deltas.");
        var deltas = new List<RecordDelta>(array.Count);
        foreach (var node in array)
        {
            if (node is not JsonObject d) throw new SyncProtocolException("Delta inválido.");
            deltas.Add(new RecordDelta(d["seq"]?.GetValue<long>() ?? throw new SyncProtocolException("Delta sem 'seq'."), Str(d, "recordType"), Str(d, "recordId"), Str(d, "revision"),
                d["key"]?.GetValue<string>(), d["deleted"]?.GetValue<bool>() ?? throw new SyncProtocolException("Delta sem 'deleted'."), d["body"]?.GetValue<string>()));
        }
        return new RecordPage(deltas, json["nextCursor"]?.GetValue<string>(), json["hasMore"]?.GetValue<bool>() ?? false);
    }

    private HttpResponseMessage Send(HttpRequestMessage message)
    {
        if (_token() is { Length: > 0 } token) message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        // The native mobile handler only supports SendAsync. The sync coordinator's worker owns this
        // synchronous authority; waiting here keeps the engine contract without blocking the UI thread.
        try { return _http.SendAsync(message, HttpCompletionOption.ResponseContentRead).GetAwaiter().GetResult(); }
        catch (TaskCanceledException e) { throw new TimeoutException("O servidor de sincronização não respondeu a tempo.", e); }
    }

    private static void Require200(HttpResponseMessage response)
    {
        if (response.StatusCode == HttpStatusCode.OK) return;
        throw new HttpRequestException("Servidor de sincronização respondeu " + (int)response.StatusCode + ": " + ErrorMessage(response), null, response.StatusCode);
    }

    private static string ErrorMessage(HttpResponseMessage response)
    {
        try { return JsonNode.Parse(response.Content.ReadAsStream())?["error"]?["message"]?.GetValue<string>() ?? response.ReasonPhrase ?? ""; }
        catch (Exception e) when (e is JsonException or InvalidOperationException or IOException) { return response.ReasonPhrase ?? ""; }
    }

    private static JsonObject ReadJson(HttpResponseMessage response)
    {
        try { return JsonNode.Parse(response.Content.ReadAsStream()) as JsonObject ?? throw new SyncProtocolException("Resposta não é um objeto JSON."); }
        catch (JsonException e) { throw new SyncProtocolException("Resposta com JSON inválido: " + e.Message); }
    }

    private static string Str(JsonObject o, string name) =>
        o[name] is JsonValue v && v.TryGetValue<string>(out var s) ? s : throw new SyncProtocolException("Resposta sem '" + name + "'.");

    private static SyncReceipt Receipt(JsonObject json, SyncPushRequest request, SyncReceiptOutcome outcome)
    {
        if (json["receipt"] is not JsonObject r) throw new SyncProtocolException("Resposta sem recibo.");
        return new SyncReceipt(request.OpId, request.NoteId, outcome, Str(r, "revision"), r["seq"]?.GetValue<long>() ?? throw new SyncProtocolException("Recibo sem 'seq'."));
    }
}
