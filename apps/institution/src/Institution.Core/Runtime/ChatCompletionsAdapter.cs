using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Institution.Core.Application;
using Institution.Core.Execution;

namespace Institution.Core.Runtime;

public enum ProviderFailure { Auth, NoCredits, RateLimited, Transient, BadRequest, UnknownOutcome, NotConfigured, CostUnverified }

public sealed class ProviderException(ProviderFailure kind, string message, TimeSpan? retryAfter = null) : Exception(message)
{
    public ProviderFailure Kind { get; } = kind;
    public TimeSpan? RetryAfter { get; } = retryAfter;
}

public sealed record ModelReply(JsonObject Message, long? InputTokens, long? OutputTokens, decimal? ReportedCost, string? FinishReason, string? ServedModel, long LatencyMs);

/// <summary>Declared capabilities of a cognitive adapter; the loop adapts instead of assuming.</summary>
public sealed record AdapterCapabilities(bool SupportsTools, bool Streaming, bool StructuredOutput, int? ContextTokens, bool ReportsCost);

public interface IModelAdapter
{
    AdapterCapabilities Capabilities { get; }
    Task<ModelReply> CompleteAsync(string model, JsonArray messages, JsonArray? tools, int maxTokens, CancellationToken ct);
}

/// <summary>
/// OpenAI-compatible /chat/completions adapter (OpenRouter, OpenAI, local llama.cpp/Ollama servers, others).
/// Endpoint, model and secret come from configuration; nothing is hard-coded.
/// </summary>
public sealed class ChatCompletionsAdapter : IModelAdapter
{
    internal bool DirectLocal { get; init; }
    private readonly HttpClient _http;
    private readonly string _base;
    private readonly string? _key;
    private readonly bool _openRouter;
    public AdapterCapabilities Capabilities { get; }

    public ChatCompletionsAdapter(HttpClient http, string baseUrl, string? key, bool supportsTools)
    {
        _http = http; _base = baseUrl.TrimEnd('/'); _key = key;
        _openRouter = Uri.TryCreate(_base, UriKind.Absolute, out var u) && u.Host.EndsWith("openrouter.ai");
        Capabilities = new(supportsTools, false, false, null, _openRouter);
    }

    public static ChatCompletionsAdapter For(Platform p, Dictionary<string, object?> provider)
    {
        var key = provider["secret_ref"] is string s ? p.Secrets.Get(s) : null;
        var http = p.HttpHandlerFactory != null ? new HttpClient(p.HttpHandlerFactory()) : new HttpClient();
        http.Timeout = TimeSpan.FromSeconds(180);
        return new ChatCompletionsAdapter(http, (string)provider["base_url"]!, key, (long)provider["supports_tools"]! == 1);
    }

    public static IModelAdapter Resolve(Platform p, Dictionary<string, object?> provider) => p.ModelAdapterFactory?.Invoke(provider) ?? For(p, provider);

    private HttpRequestMessage Req(HttpMethod m, string path, JsonNode? body = null)
    {
        var r = new HttpRequestMessage(m, _base + path);
        if (_key != null) r.Headers.Authorization = new("Bearer", _key);
        if (_openRouter) { r.Headers.Add("X-Title", "Institution Platform (self-hosted)"); }
        if (body != null) r.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        return r;
    }

    public async Task<JsonObject> ListModels(CancellationToken ct)
    {
        using var resp = await Send(Req(HttpMethod.Get, "/models"), ct, sent: false);
        var j = JsonNode.Parse(await resp.Content.ReadAsStringAsync(ct)) as JsonObject ?? new();
        var data = j["data"] as JsonArray ?? new JsonArray();
        var models = new JsonArray(data.Take(400).Select(m => (JsonNode)new JsonObject
        {
            ["id"] = m?["id"]?.ToString(),
            ["tools"] = m?["supported_parameters"] is JsonArray sp ? sp.Any(x => x?.ToString() == "tools") : null,
            ["prompt_price"] = m?["pricing"]?["prompt"]?.ToString(), ["completion_price"] = m?["pricing"]?["completion"]?.ToString(),
            ["context"] = m?["context_length"]?.DeepClone(),
        }).ToArray());
        return new JsonObject { ["ok"] = true, ["count"] = data.Count, ["models"] = models, ["key_configured"] = _key != null };
    }

    internal static JsonArray ReplyTurns(string body) => new(
        new JsonObject { ["role"] = "system", ["content"] = "Answer the current message directly in plain text. No tools or external actions." },
        new JsonObject { ["role"] = "user", ["content"] = body });

    private static JsonObject Envelope(string model, JsonArray messages, int maxTokens) =>
        new() { ["model"] = model, ["messages"] = messages.DeepClone(), ["max_tokens"] = maxTokens };

    // The reviewed Qwen engine bounds both UTF-16 input and the encoded JSON.
    // Its tokenizer still makes the final context-length decision.
    internal static bool FitsUnixReply(string model, string body, int maxTokens) =>
        body.Length <= 6000 && !string.IsNullOrWhiteSpace(body) && !body.Contains('\0') && !body.Contains("<|") &&
        !body.Contains("<think", StringComparison.OrdinalIgnoreCase) &&
        !body.Contains("</think", StringComparison.OrdinalIgnoreCase) &&
        Encoding.UTF8.GetByteCount(Envelope(model, ReplyTurns(body), maxTokens).ToJsonString()) <= 24576;

    public async Task<ModelReply> CompleteAsync(string model, JsonArray messages, JsonArray? tools, int maxTokens, CancellationToken ct)
    {
        var body = Envelope(model, messages, maxTokens);
        if (tools is { Count: > 0 } && Capabilities.SupportsTools) { body["tools"] = tools.DeepClone(); body["tool_choice"] = "auto"; }
        if (_openRouter) body["usage"] = new JsonObject { ["include"] = true };
        var sw = Stopwatch.StartNew();
        using var resp = await Send(Req(HttpMethod.Post, "/chat/completions", body), ct, sent: true);
        string text;
        if (DirectLocal) text = await ReadLocalBody(resp.Content, ct);
        else
        {
            try { text = await resp.Content.ReadAsStringAsync(ct); }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            { throw new ProviderException(ProviderFailure.UnknownOutcome, "Response lost after the request was sent: " + ex.Message); }
        }
        JsonObject j;
        try
        {
            j = JsonNode.Parse(text,documentOptions:new() { AllowDuplicateProperties = !DirectLocal })
                as JsonObject ?? throw new FormatException();
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or FormatException)
        {
            throw new ProviderException(DirectLocal ? ProviderFailure.CostUnverified : ProviderFailure.UnknownOutcome,
                "Unparseable provider response");
        }
        var usage = j["usage"] as JsonObject;
        decimal? cost = usage?["cost"] is JsonValue cv && decimal.TryParse(cv.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var cd) ? cd : null;
        if (DirectLocal)
        {
            // A positive amount can round to decimal zero. Only a literal numeric
            // zero is accepted. Never expose a paid answer, even on a malformed reply.
            if (usage?["cost"] is not JsonValue amount || amount.GetValueKind()!=System.Text.Json.JsonValueKind.Number ||
                cost == null || cost < 0 || (cost == 0 && !Platform.NoTariff(amount.ToJsonString())))
                throw new ProviderException(ProviderFailure.CostUnverified, "Unverified local cost");
            if (cost > 0)
            {
                static long? Measured(JsonNode? n) => n is JsonValue v && v.TryGetValue<long>(out var k) && k>=0 ? k : null;
                var input=Measured(usage["prompt_tokens"]);
                var output=Measured(usage["completion_tokens"]);
                if (input > long.MaxValue-output) input=output=null;
                return new ModelReply(new(), input, output, cost, null, null, sw.ElapsedMilliseconds);
            }
        }
        if (DirectLocal && j["error"] != null)
            throw new ProviderException(ProviderFailure.UnknownOutcome, "Local reply unavailable");
        if (j["error"] is JsonObject err) throw new ProviderException(ProviderFailure.Transient, "Provider error: " + (err["message"]?.ToString() ?? err.ToJsonString()));
        var choice = (j["choices"] as JsonArray)?.FirstOrDefault() as JsonObject ?? throw new ProviderException(ProviderFailure.UnknownOutcome, "No choices in response");
        var msg = (choice["message"] as JsonObject)?.DeepClone() as JsonObject ?? new JsonObject();
        msg.Remove("reasoning"); msg.Remove("reasoning_details"); msg.Remove("refusal"); // never persist hidden reasoning
        if (DirectLocal)
        {
            static long Count(JsonNode? node) => node == null ? 0 :
                node is JsonValue n && n.TryGetValue<long>(out var count) && count >= 0 ? count :
                throw new ProviderException(ProviderFailure.UnknownOutcome, "Invalid token count");
            if (Count(usage?["prompt_tokens"]) > long.MaxValue - Count(usage?["completion_tokens"]))
                throw new ProviderException(ProviderFailure.UnknownOutcome, "Invalid local usage");
            // Only the visible answer belongs in this conversation's checkpoint.
            if (msg["tool_calls"] != null || msg["function_call"] != null) msg.Clear();
            else msg = new JsonObject { ["role"]=msg["role"]?.DeepClone(), ["content"]=msg["content"]?.DeepClone() };
        }
        return new ModelReply(msg, usage?["prompt_tokens"]?.GetValue<long>(), usage?["completion_tokens"]?.GetValue<long>(), cost, choice["finish_reason"]?.ToString(), j["model"]?.ToString(), sw.ElapsedMilliseconds);
    }

    // ResponseHeadersRead ends the HttpClient timeout at the headers. Bound
    // the remaining read independently, also for chunked or truncated replies.
    private async Task<string> ReadLocalBody(HttpContent content, CancellationToken ct, bool emptyOnly = false)
    {
        int limit = emptyOnly ? 1 : _base == Platform.UnixReplyOrigin ? 64 * 1024 : 640 * 1024;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var timeout = TimeSpan.FromSeconds(5);
        deadline.CancelAfter(_http.Timeout > TimeSpan.Zero && _http.Timeout < timeout ? _http.Timeout : timeout);
        try
        {
            var length = content.Headers.ContentLength;
            if (length > limit || content.Headers.ContentEncoding.Count != 0) throw new InvalidDataException();
            await content.LoadIntoBufferAsync(limit, deadline.Token);
            var bytes = await content.ReadAsByteArrayAsync(deadline.Token);
            if (bytes.Length > limit || (length != null && length != bytes.Length) || (emptyOnly && bytes.Length != 0))
                throw new InvalidDataException();
            return new UTF8Encoding(false, true).GetString(bytes);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        { throw new ProviderException(ProviderFailure.CostUnverified, "Unverified local response"); }
    }

    private async Task<HttpResponseMessage> Send(HttpRequestMessage req, CancellationToken ct, bool sent)
    {
        HttpResponseMessage resp;
        var completion = DirectLocal && sent ? HttpCompletionOption.ResponseHeadersRead : HttpCompletionOption.ResponseContentRead;
        try { resp = await _http.SendAsync(req, completion, ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (TaskCanceledException) { throw new ProviderException(sent ? ProviderFailure.UnknownOutcome : ProviderFailure.Transient, "Provider timeout"); }
        catch (HttpRequestException ex) when (DirectLocal)
        {
            var refused = ex.InnerException is System.Net.Sockets.SocketException
                { SocketErrorCode: System.Net.Sockets.SocketError.ConnectionRefused };
            throw new ProviderException(refused ? ProviderFailure.Transient : ProviderFailure.UnknownOutcome, "Local connection interrupted");
        }
        catch (HttpRequestException ex) { throw new ProviderException(ProviderFailure.Transient, "Network error: " + ex.Message); }
        if (resp.IsSuccessStatusCode) return resp;
        if (DirectLocal)
        {
            using (resp)
            {
                // PaymentRequired is definitive even if the body never arrives.
                if (resp.StatusCode == HttpStatusCode.PaymentRequired)
                    throw new ProviderException(ProviderFailure.NoCredits, "Local HTTP 402");
                if (sent) await ReadLocalBody(resp.Content, ct, emptyOnly: true);
                // The reviewed Unix engine rejects a full queue before inference
                // with an empty 429 and exactly Retry-After: 5. It never emits 503.
                bool unix = _base == Platform.UnixReplyOrigin;
                var failure = resp.StatusCode switch
                {
                    HttpStatusCode.TooManyRequests when !unix ||
                        (resp.Headers.NonValidated.TryGetValues("Retry-After", out var delays) && delays.SequenceEqual(["5"]))
                        => ProviderFailure.RateLimited,
                    HttpStatusCode.ServiceUnavailable when !unix => ProviderFailure.Transient,
                    HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => ProviderFailure.Auth,
                    _ => ProviderFailure.UnknownOutcome
                };
                var retryHeader = resp.Headers.RetryAfter;
                throw new ProviderException(failure, $"Local HTTP {(int)resp.StatusCode}",
                    retryHeader?.Delta ?? (retryHeader?.Date - DateTimeOffset.UtcNow));
            }
        }
        var body = Platform.Truncate(await resp.Content.ReadAsStringAsync(ct), 600);
        var retry = resp.Headers.RetryAfter?.Delta;
        var kind = resp.StatusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => ProviderFailure.Auth,
            HttpStatusCode.PaymentRequired => ProviderFailure.NoCredits,
            HttpStatusCode.TooManyRequests => ProviderFailure.RateLimited,
            // Some providers (e.g. Groq) answer 400 "tool_use_failed" when the model emitted a malformed tool call:
            // sampling again usually succeeds, so it is retried with bounded backoff instead of failing the run.
            HttpStatusCode.BadRequest when body.Contains("tool_use_failed") => ProviderFailure.Transient,
            // 413: the request exceeds what the provider accepts (e.g. a per-minute token limit); retrying cannot help.
            HttpStatusCode.BadRequest or HttpStatusCode.NotFound or HttpStatusCode.UnprocessableEntity or HttpStatusCode.RequestEntityTooLarge => ProviderFailure.BadRequest,
            _ => ProviderFailure.Transient,
        };
        resp.Dispose();
        throw new ProviderException(kind, $"HTTP {(int)resp.StatusCode}: {body}", retry);
    }
}
