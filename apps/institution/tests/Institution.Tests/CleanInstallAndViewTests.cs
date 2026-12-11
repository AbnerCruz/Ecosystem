using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Institution.Core;
using Institution.Core.Application;
using Institution.Core.Runtime;

namespace Institution.Tests;

public class CleanInstallAndViewTests
{
    [Fact] // A fresh install creates only the instance and its owner: no recipe of any kind.
    public void First_login_sees_an_empty_institution()
    {
        var dir = Directory.CreateTempSubdirectory("inst-clean-").FullName;
        try
        {
            var p = new Platform(new PlatformOptions { DataDir = dir });
            p.PrepareInstall();
            var token = p.Bootstrap(File.ReadAllText(p.InstallCodePath).Trim(), "Dono", "android")["token"]!.ToString();
            var owner = p.Authenticate(token)!;
            foreach (var q in new[] { "organizations.list", "agents.list", "missions.list", "providers.list", "triggers.list", "conversations.list", "goals.list" })
                Assert.Empty((JsonArray)p.Execute(owner, q, new())!);
            Assert.Empty((JsonArray)p.Execute(owner, "resources.list", new())!);
            var principals = p.Db.Read(c => Institution.Core.Storage.Db.Scalar(c, null, "SELECT COUNT(*) FROM principals"));
            Assert.Equal(1L, Convert.ToInt64(principals)); // only the owner
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact] // Mission view: sub-missions with assignee, and the agent of each execution (synthetic data, test only).
    public void Mission_get_lists_sub_missions_and_execution_agents()
    {
        using var t = new Inst();
        var ag = t.Agent("Alguém");
        var root = t.Id("missions.create", new() { ["title"] = "Raiz" });
        t.Id("missions.create", new() { ["title"] = "Parte", ["parent_id"] = root, ["assignee_id"] = ag });
        var m = (JsonObject)t.Do("missions.get", new() { ["id"] = root })!;
        var kid = Assert.Single((JsonArray)m["children"]!)!;
        Assert.Equal("Parte", kid["title"]!.ToString());
        Assert.Equal("Alguém", kid["assignee_name"]!.ToString());
        var part = (JsonObject)t.Do("missions.get", new() { ["id"] = kid["id"]!.ToString() })!;
        Assert.Equal("Alguém", ((JsonArray)part["executions"]!)[0]!["agent_name"]!.ToString());
    }

    [Fact]
    public async Task Malformed_tool_call_is_retried_and_413_is_definitive()
    {
        async Task<ProviderException> Fail(HttpStatusCode code, string body)
        {
            var a = new ChatCompletionsAdapter(new HttpClient(new Canned(code, body)), "https://provider.invalid/v1", "k", true);
            return await Assert.ThrowsAsync<ProviderException>(() => a.CompleteAsync("m", new JsonArray(), null, 10, CancellationToken.None));
        }
        Assert.Equal(ProviderFailure.Transient, (await Fail(HttpStatusCode.BadRequest, """{"error":{"code":"tool_use_failed"}}""")).Kind);
        Assert.Equal(ProviderFailure.BadRequest, (await Fail(HttpStatusCode.BadRequest, """{"error":{"code":"invalid_request_error"}}""")).Kind);
        Assert.Equal(ProviderFailure.BadRequest, (await Fail(HttpStatusCode.RequestEntityTooLarge, "{}")).Kind);
        Assert.Equal(ProviderFailure.RateLimited, (await Fail(HttpStatusCode.TooManyRequests, "{}")).Kind);
    }

    private sealed class Canned(HttpStatusCode code, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
            => Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
    }
}
