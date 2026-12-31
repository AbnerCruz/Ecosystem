using System.Net;
using System.Text;
using Institution.Core.Runtime;

namespace Institution.Tests;

public sealed class MaiLocalCostTests
{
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
}
