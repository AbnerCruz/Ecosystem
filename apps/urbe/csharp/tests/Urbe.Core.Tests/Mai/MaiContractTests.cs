#pragma warning disable xUnit1051 // the stub answers at once; no cancellation to forward
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Urbe.Core.Assistant;
using Urbe.Core.Mai;

namespace Urbe.Core.Tests.Mai;

public sealed class MaiContractTests
{
    private sealed class Stub(Func<HttpRequestMessage, (HttpStatusCode, string)> answer) : HttpMessageHandler
    {
        public List<(string Path, string? Auth, JsonObject Body)> Seen { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Seen.Add((r.RequestUri!.AbsolutePath, r.Headers.Authorization?.ToString(), JsonNode.Parse(await r.Content!.ReadAsStringAsync(ct))!.AsObject()));
            var (code, body) = answer(r);
            return new HttpResponseMessage(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private static HttpMaiClient Client(Stub s) => new(new HttpClient(s) { BaseAddress = new Uri("http://127.0.0.1:1/") }, () => new MaiConnection("http://127.0.0.1:1", "tok", "nlk_1", "agt_1", "Mai/", true));

    private const string JobJson = """{"data":{"contract":"eco-job.numa-artifacts.v1","id":"njb_1","job_key":"k","execution_id":"exe_1","state":"blocked","wait_reason":"budget_insufficient: x","expected_artifacts":["Mai/C/01 A.md"],"missing_artifacts":["Mai/C/01 A.md"],"artifacts":[],"pending_approvals":[],"cost":{"USD":"0.0056"},"budget":[{"unit":"USD","limit":"0.01","remaining":"0.0044"}]}}""";

    [Fact]
    public async Task Submit_SendsTheContractedRequest_WithTheTokenInTheHeaderOnly_AndParsesTheJob()
    {
        var stub = new Stub(_ => (HttpStatusCode.OK, JobJson));
        var job = await Client(stub).SubmitAsync(new MaiCourseRequest("Fotossíntese", "Médio", ["A luz", "Cloroplastos"], null, [new MaiBudgetLine("USD", "0.01")], "k1"));
        var (path, auth, body) = Assert.Single(stub.Seen);
        Assert.Equal("/api/v1/commands/numa.jobs.submit", path);
        Assert.Equal("Bearer tok", auth);
        Assert.Equal("k1", body["job_key"]!.ToString());
        Assert.Equal("nlk_1", body["link_id"]!.ToString());
        Assert.Equal(["Mai/Curso Fotossíntese/01 A luz.md", "Mai/Curso Fotossíntese/02 Cloroplastos.md"], body["expected_paths"]!.AsArray().Select(p => p!.ToString()));
        Assert.Equal("0.01", body["budget"]![0]!["amount"]!.ToString());
        Assert.DoesNotContain("tok", body.ToJsonString());
        Assert.Equal(MaiJobState.Blocked, job.State);
        Assert.True(job.IsBudgetStop);
        Assert.Equal("Parou no limite", MaiJobWords.Chip(job));
        Assert.Equal("0,0056 USD", job.CostLine);
    }

    [Fact]
    public async Task Refusals_AndNoAnswer_AreToldApart()
    {
        var refused = Client(new Stub(_ => (HttpStatusCode.Unauthorized, """{"error":{"code":"unauthenticated","message":"x"}}""")));
        var e = await Assert.ThrowsAsync<MaiRefusedException>(() => refused.ListAsync());
        Assert.Equal("unauthenticated", e.Code);
        Assert.Contains("token", e.Message);
        var down = Client(new Stub(_ => (HttpStatusCode.BadGateway, "")));
        await Assert.ThrowsAsync<MaiUnreachableException>(() => down.ListAsync());
        var dead = new HttpMaiClient(new HttpClient(new ThrowingHandler()) { BaseAddress = new Uri("http://127.0.0.1:1/") }, () => new MaiConnection("http://127.0.0.1:1", "t", "l", "a"));
        await Assert.ThrowsAsync<MaiUnreachableException>(() => dead.GetAsync("x"));
    }

    [Fact]
    public void AFailedJobWithoutReceiptsDoesNotAssumeARefusal()
    {
        var job = MaiJob.Parse(JsonNode.Parse("""{"id":"njb_1","execution_id":"exe_1","state":"failed","error":"artifacts_unconfirmed: Mai/C/01 A.md","missing_artifacts":["Mai/C/01 A.md"],"artifacts":[],"pending_approvals":[]}""")!.AsObject());
        Assert.Equal(MaiJobState.Failed, job.State);
        Assert.Equal("Entrega não confirmada", MaiJobWords.Chip(job));
        Assert.Equal("A Mai não confirmou a entrega das notas deste pedido.", job.Problem);
        Assert.Empty(job.DeliveredPaths);
        Assert.Equal(["Mai/C/01 A.md"], job.MissingPaths);
    }

    [Fact]
    public async Task RejectUsesTheExistingCommandAndRequiresTheMatchingReceipt()
    {
        var good = new Stub(_ => (HttpStatusCode.OK, """{"data":{"state":"rejected"}}"""));
        await Client(good).ApproveAsync("apr_1", false);
        var (url, _, body) = Assert.Single(good.Seen);
        Assert.Equal("/api/v1/commands/approvals.decide", url);
        Assert.Equal("apr_1", body["id"]!.ToString());
        Assert.Equal("rejected", body["decision"]!.ToString());

        var wrong = new Stub(_ => (HttpStatusCode.OK, """{"data":{"state":"approved"}}"""));
        var error = await Assert.ThrowsAsync<MaiRefusedException>(() => Client(wrong).ApproveAsync("apr_1", false));
        Assert.Equal("invalid_response", error.Code);

        var empty = new Stub(_ => (HttpStatusCode.OK, """{"data":{}}"""));
        await Assert.ThrowsAsync<MaiRefusedException>(() => Client(empty).ApproveAsync("apr_1", false));
    }

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) => throw new HttpRequestException("recusada");
    }

    [Fact]
    public void Request_Validates_AndBuildsStableValidPaths()
    {
        Assert.NotNull(new MaiCourseRequest("", "Médio", ["a"]).Problem());
        Assert.NotNull(new MaiCourseRequest("T", "Médio", []).Problem());
        Assert.NotNull(new MaiCourseRequest("T", "Médio", ["a"], null, [new MaiBudgetLine("USD", "-1")]).Problem());
        var r = new MaiCourseRequest("A/B: c?", "Médio", ["Intro", "intro", "x/y"]);
        Assert.Null(r.Problem());
        var paths = r.ExpectedPaths("Mai/");
        Assert.Equal(3, paths.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(paths, p => { Assert.StartsWith("Mai/Curso A B c/", p); Assert.EndsWith(".md", p); Assert.DoesNotContain("..", p); });
        Assert.Equal(paths, r.ExpectedPaths("Mai/"));
    }

    [Fact]
    public void Connection_IsPerVault_PrivateToTheDevice_HttpsOrLoopbackOnly_AndNeverPrintsTheToken()
    {
        Assert.NotNull(MaiConnection.Problem("http://mai.exemplo.com", "t", "l", "a", "Mai/"));
        Assert.NotNull(MaiConnection.Problem("https://u:p@mai.exemplo.com", "t", "l", "a", "Mai/"));
        Assert.NotNull(MaiConnection.Problem("https://mai.exemplo.com", "t", "l", "a", "../x/"));
        Assert.Null(MaiConnection.Problem("http://localhost:8740", "t", "l", "a", "Mai/"));
        var c = new MaiConnection("https://mai", "segredo", "l", "a");
        Assert.DoesNotContain("segredo", c.ToString());
        var storage = new MemoryAssistantStorage();
        var store = new MaiDeviceStore(storage);
        Assert.Null(store.Load("v1"));                                  // never saved: off
        store.Save("v1", c);
        Assert.False(store.Load("v1")!.Enabled);                        // saved but off by default
        Assert.Null(store.Load("v2"));
        store.Forget("v1");
        Assert.Null(store.Load("v1"));
    }
}
