using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Urbe.Core.Mai;

/// <summary>The executor answered with a refusal: its code and message are the person's to read.</summary>
public sealed class MaiRefusedException(string code, string message, int status) : Exception(message)
{
    public string Code { get; } = code;
    public int Status { get; } = status;
}

/// <summary>No answer: the executor is off, away or the network is down. The Numa keeps working; the request waits for the person.</summary>
public sealed class MaiUnreachableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>What "Testar conexão" learned.</summary>
public sealed record MaiProbe(string Folder, string Space, int Links);

public interface IMaiClient
{
    /// <summary>Sends the request. The same request (same key and content) answered twice is the same job.</summary>
    Task<MaiJob> SubmitAsync(MaiCourseRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<MaiJob>> ListAsync(CancellationToken ct = default);
    Task<MaiJob> GetAsync(string jobId, CancellationToken ct = default);
    /// <summary>Approves one pending action (the person's decision, bound by the executor to the exact action).</summary>
    Task ApproveAsync(string approvalId, bool approve, CancellationToken ct = default);
    Task CancelAsync(string executionId, CancellationToken ct = default);
    /// <summary>Checks token and link; returns the designated folder of the link.</summary>
    Task<MaiProbe> ProbeAsync(CancellationToken ct = default);
}

/// <summary>
/// <see cref="IMaiClient"/> over HTTP: <c>POST api/v1/commands/{name}</c> with a JSON body and a bearer token, answers
/// <c>{"data":…}</c> or <c>{"error":{"code","message"}}</c>. Like <see cref="Sync.HttpSyncAuthority"/> it follows the published contract only.
/// </summary>
public sealed class HttpMaiClient : IMaiClient
{
    public const long MaxAnswerBytes = 16L << 20;
    private readonly HttpClient _http;
    private readonly Func<MaiConnection> _connection;

    /// <param name="http">Its <c>BaseAddress</c> is the executor's root. The caller owns the client and its timeout.</param>
    public HttpMaiClient(HttpClient http, Func<MaiConnection> connection)
    {
        ArgumentNullException.ThrowIfNull(http);
        _http = http;
        // answers are buffered whole: a job list is small, so a hostile or broken executor cannot exhaust memory (the default limit is 2 GB)
        try { if (http.MaxResponseContentBufferSize > MaxAnswerBytes) http.MaxResponseContentBufferSize = MaxAnswerBytes; }
        catch (InvalidOperationException) { /* the caller already used this client: its own limit stands */ }
        _connection = connection ?? throw new ArgumentNullException(nameof(connection));
        if (http.BaseAddress is null) throw new ArgumentException("O HttpClient precisa de BaseAddress.", nameof(http));
    }

    public async Task<MaiJob> SubmitAsync(MaiCourseRequest request, CancellationToken ct = default)
    {
        if (request.Problem() is { } problem) throw new ArgumentException(problem, nameof(request));
        var c = _connection();
        var args = new JsonObject
        {
            ["job_key"] = request.Key, ["link_id"] = c.LinkId, ["agent_id"] = c.AgentId, ["brief"] = request.Brief(c.Folder),
            ["expected_paths"] = new JsonArray(request.ExpectedPaths(c.Folder).Select(p => (JsonNode)p).ToArray()),
        };
        if (request.Budget.Count > 0)
            args["budget"] = new JsonArray(request.Budget.Select(b => (JsonNode)new JsonObject { ["unit"] = b.Unit, ["amount"] = b.Limit }).ToArray());
        return MaiJob.Parse(Object(await Call(MaiJobContract.Submit, args, ct)));
    }

    public async Task<IReadOnlyList<MaiJob>> ListAsync(CancellationToken ct = default)
    {
        var data = await Call(MaiJobContract.List, new JsonObject { ["link_id"] = _connection().LinkId }, ct);
        return (data as JsonArray)?.OfType<JsonObject>().Select(MaiJob.Parse).ToList() ?? throw new MaiRefusedException("invalid_response", "A Mai respondeu de um jeito que o Numa não entende.", 0);
    }

    public async Task<MaiJob> GetAsync(string jobId, CancellationToken ct = default) => MaiJob.Parse(Object(await Call(MaiJobContract.Get, new JsonObject { ["id"] = jobId }, ct)));

    public async Task ApproveAsync(string approvalId, bool approve, CancellationToken ct = default)
    {
        var decision = approve ? "approved" : "rejected";
        var data = await Call(MaiJobContract.Decide, new JsonObject { ["id"] = approvalId, ["decision"] = decision }, ct).ConfigureAwait(false);
        if (data is not JsonObject receipt || receipt["state"]?.ToString() != decision)
            throw new MaiRefusedException("invalid_response", "A Mai não confirmou sua decisão.", 0);
    }

    public Task CancelAsync(string executionId, CancellationToken ct = default) => Call(MaiJobContract.Cancel, new JsonObject { ["id"] = executionId }, ct);

    public async Task<MaiProbe> ProbeAsync(CancellationToken ct = default)
    {
        var links = (await Call(MaiJobContract.Links, new JsonObject(), ct) as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
        var mine = links.FirstOrDefault(l => l["id"]?.ToString() == _connection().LinkId)
            ?? throw new MaiRefusedException("link_not_found", "A Mai não mostra este vínculo para o seu token. Confira o vínculo e o token.", 404);
        if (mine["state"]?.ToString() != "active") throw new MaiRefusedException("link_revoked", "Este vínculo foi desligado na Mai.", 409);
        return new MaiProbe(mine["path_prefix"]?.ToString() ?? "Mai/", mine["space"]?.ToString() ?? "", links.Count);
    }

    private static JsonObject Object(JsonNode? n) => n as JsonObject ?? throw new MaiRefusedException("invalid_response", "A Mai respondeu de um jeito que o Numa não entende.", 0);

    private async Task<JsonNode?> Call(string command, JsonObject args, CancellationToken ct)
    {
        var c = _connection();
        using var message = new HttpRequestMessage(HttpMethod.Post, "api/v1/commands/" + Uri.EscapeDataString(command))
        {
            Content = new StringContent(args.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", c.Token);
        HttpResponseMessage response;
        try { response = await _http.SendAsync(message, ct).ConfigureAwait(false); }
        catch (TaskCanceledException e) when (!ct.IsCancellationRequested) { throw new MaiUnreachableException("A Mai não respondeu a tempo.", e); }
        catch (HttpRequestException e) { throw new MaiUnreachableException("Não foi possível falar com a Mai: " + e.Message, e); }
        using (response)
        {
            JsonObject? body = null;
            try { body = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false)) as JsonObject; }
            catch (JsonException) { }
            if (body?["error"] is JsonObject err)
                throw new MaiRefusedException(err["code"]?.ToString() ?? "error", Words(err["code"]?.ToString(), err["message"]?.ToString(), (int)response.StatusCode), (int)response.StatusCode);
            if ((int)response.StatusCode >= 500 || response.StatusCode == HttpStatusCode.TooManyRequests) throw new MaiUnreachableException("A Mai está com problema agora (" + (int)response.StatusCode + ").");
            if (!response.IsSuccessStatusCode || body is null) throw new MaiRefusedException("http_" + (int)response.StatusCode, "A Mai respondeu " + (int)response.StatusCode + ".", (int)response.StatusCode);
            return body["data"];
        }
    }

    /// <summary>A refusal in the person's words; the executor's own message follows when we have no better one.</summary>
    private static string Words(string? code, string? message, int status) => code switch
    {
        "unauthenticated" => "A Mai não aceitou o token. Confira o token em Pedir à Mai > Conexão.",
        "forbidden" when status == 403 => "Este acesso não permite essa ação na Mai" + (message is null ? "." : " (" + message + ")."),
        "link_revoked" => "O vínculo com a pasta do Numa foi desligado na Mai.",
        "agent_not_authorized" => "O agente escolhido não tem permissão para escrever notas aqui.",
        "idempotency_conflict" => "Este pedido já existe com outro conteúdo. Refaça o pedido.",
        _ => message ?? "A Mai recusou o pedido (" + code + ")."
    };
}
