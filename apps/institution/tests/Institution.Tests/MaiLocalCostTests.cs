using System.Net;
using System.Text;
using Institution.Core.Runtime;

namespace Institution.Tests;

public sealed class MaiLocalCostTests
{
    [Fact]
    public void QwenRequestChecksCharacterAndEncodedWireLimits()
    {
        const string model = "Qwen3-0.6B-Q8_0";
        static bool Fits(string body) => ChatCompletionsAdapter.FitsUnixReply(model, body, 256);
        Assert.True(Fits("Relate o compromisso de terça-feira."));
        Assert.True(Fits(new string('a', 6000)));
        Assert.False(Fits(new string('a', 6001)));
        foreach (var blocked in new[] { "a\0b", "<|im_start|>", "<THINK>", "</Think>", "   " })
            Assert.False(Fits(blocked));

        var empty = new System.Text.Json.Nodes.JsonObject
        {
            ["model"] = model, ["messages"] = ChatCompletionsAdapter.ReplyTurns(""), ["max_tokens"] = 256
        };
        int remaining = 24576 - Encoding.UTF8.GetByteCount(empty.ToJsonString());
        // Default JSON encoding escapes ç into six ASCII bytes.
        var last = new string('ç', remaining / 6) + new string('x', remaining % 6);
        Assert.True(Fits(last));
        Assert.False(Fits(last + "x"));
    }

    // No endpoint, credentials or model. Only exercise the real direct HTTP parser.
    private sealed class Response(string? cost, HttpStatusCode status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = """
                {"model":"Qwen3-0.6B-Q8_0","choices":[{"finish_reason":"stop",
                "message":{"role":"assistant","content":"fixture"}}],
                "usage":{"prompt_tokens":37,"completion_tokens":4
                """ + (cost == null ? "" : ",\"cost\":" + cost) + "}}";
            return Task.FromResult(new HttpResponseMessage(status)
                { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    private static async Task<ModelReply> Read(string? cost, HttpStatusCode status = HttpStatusCode.OK, bool local = true)
    {
        using var http = new HttpClient(new Response(cost, status));
        var adapter = new ChatCompletionsAdapter(http, "http://127.0.0.1:0/v1", null, false) { DirectLocal = local };
        return await adapter.CompleteAsync("Qwen3-0.6B-Q8_0", new(), null, 256, CancellationToken.None);
    }

    [Fact]
    public async Task ZeroMustBeExplicitAndCannotComeFromRounding()
    {
        foreach (var value in new string?[]{ null, "null", "1e-50", "-1e-90", "1e300", "-1", "\"0\"",
                     "0,\"cost\":0", "0.000000000000000000000000000000000000001" })
        {
            var error = await Assert.ThrowsAsync<ProviderException>(() => Read(value));
            Assert.Equal(ProviderFailure.CostUnverified, error.Kind);
        }
        var declined = await Assert.ThrowsAsync<ProviderException>(() => Read("0", HttpStatusCode.PaymentRequired));
        Assert.Equal(ProviderFailure.NoCredits, declined.Kind);
        foreach (var literal in new[] { "0", "0.000" })
        {
            var reply = await Read(literal);
            Assert.Equal(0m, reply.ReportedCost);
            Assert.Equal("fixture", reply.Message["content"]?.ToString());
        }
        var billed = await Read("0.00001");
        Assert.Equal(0.00001m, billed.ReportedCost);
        Assert.Empty(billed.Message);
        Assert.Null((await Read(null, local:false)).ReportedCost);
    }

    private sealed class Transport(HttpResponseMessage reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => Task.FromResult(reply);
    }

    private sealed class DeferredBody(byte[]? bytes = null, bool stall = false) : HttpContent
    {
        public int Reads { get; private set; }
        protected override bool TryComputeLength(out long length) { length = 0; return false; }
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
            => SerializeToStreamAsync(stream, context, CancellationToken.None);
        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken ct)
        {
            Reads++;
            if (stall) await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            if (bytes != null) await stream.WriteAsync(bytes, ct);
            else throw new IOException("broken body");
        }
    }

    private static async Task<ModelReply> Dispatch(int status, HttpContent content, string? retry = null, bool unix = true)
    {
        using var response = new HttpResponseMessage((HttpStatusCode)status) { Content = content };
        if (retry != null) response.Headers.TryAddWithoutValidation("Retry-After", retry);
        using var http = new HttpClient(new Transport(response)) { Timeout = TimeSpan.FromMilliseconds(300) };
        var endpoint = unix ? "http://127.0.0.1:0/v1" : "http://127.0.0.1:9000/v1";
        var adapter = new ChatCompletionsAdapter(http, endpoint, null, false) { DirectLocal = true };
        return await adapter.CompleteAsync("Qwen3-0.6B-Q8_0", new(), null, 256, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(3));
    }

    private static Task<ProviderException> Failure(int status, HttpContent content, string? retry = null, bool unix = true)
        => Assert.ThrowsAsync<ProviderException>(() => Dispatch(status, content, retry, unix));

    [Fact]
    public async Task PaymentRequiredIsDecidedBeforeTheBody()
    {
        foreach (var unix in new[] { true, false })
        {
            var body = new DeferredBody();
            Assert.Equal(ProviderFailure.NoCredits, (await Failure(402, body, unix: unix)).Kind);
            Assert.Equal(0, body.Reads);
        }
    }

    [Fact]
    public async Task UnreadableOrUnboundedLocalRepliesSuspendProvider()
    {
        foreach (var body in new HttpContent[] { new DeferredBody(), new DeferredBody(stall:true), new ByteArrayContent([255]) })
            Assert.Equal(ProviderFailure.CostUnverified, (await Failure(200, body)).Kind);
    }

    [Fact]
    public async Task RejectOversizedValidJsonEvenWithoutContentLength()
    {
        const string json = """
            {"model":"Qwen3-0.6B-Q8_0","usage":{"cost":0},"choices":[{"message":{"role":"assistant","content":"ok"}}]}
            """;
        foreach (var unix in new[] { true, false })
        {
            int limit = (unix ? 64 : 640) * 1024;
            var atLimit = new DeferredBody(Encoding.UTF8.GetBytes(json.PadRight(limit)));
            Assert.Equal("ok", (await Dispatch(200, atLimit, unix: unix)).Message["content"]?.ToString());
            var oversized = Encoding.UTF8.GetBytes(json.PadRight(limit + 1));
            foreach (var body in new HttpContent[] { new DeferredBody(oversized), new ByteArrayContent(oversized) })
                Assert.Equal(ProviderFailure.CostUnverified, (await Failure(200, body, unix: unix)).Kind);
        }
    }

    [Fact]
    public async Task RetryOnlyRecognizedEmptyRefusals()
    {
        static HttpContent Empty() => new DeferredBody([]);
        var busy = await Failure(429, Empty(), "5");
        Assert.Equal(ProviderFailure.RateLimited, busy.Kind);
        Assert.Equal(TimeSpan.FromSeconds(5), busy.RetryAfter);
        Assert.Equal(ProviderFailure.UnknownOutcome, (await Failure(429, Empty())).Kind);
        Assert.Equal(ProviderFailure.UnknownOutcome, (await Failure(429, Empty(), "65")).Kind);
        Assert.Equal(ProviderFailure.UnknownOutcome, (await Failure(429, Empty(), "05")).Kind);
        Assert.Equal(ProviderFailure.UnknownOutcome, (await Failure(503, Empty(), "5")).Kind);
        var legacy = await Failure(429, Empty(), "65", unix:false);
        Assert.Equal(ProviderFailure.RateLimited, legacy.Kind);
        Assert.Equal(TimeSpan.FromSeconds(65), legacy.RetryAfter);
        Assert.Equal(ProviderFailure.Transient, (await Failure(503, Empty(), unix:false)).Kind);
        foreach (int code in new[]{429, 503})
            foreach (bool unix in new[]{true, false})
                Assert.Equal(ProviderFailure.CostUnverified,
                    (await Failure(code, new StringContent("""{"usage":{"cost":1}}"""), "5", unix)).Kind);
    }
}
