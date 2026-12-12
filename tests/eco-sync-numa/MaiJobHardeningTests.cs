using System.Text.Json.Nodes;
using Ecosystem.Sync.Server;
using Institution.Core;
using Institution.Core.Application;
using Institution.Tests;
using static Institution.Tests.ScriptedModel;

namespace Ecosystem.Sync.Tests;

/// <summary>
/// Defensive regressions of the Mai -> Numa job (review #1108): done needs persisted confirmation of the delivered set, the dedupe key
/// never crosses principals, and authority is checked before anything is queued. Real Mai (SQLite, queue), scripted model, real eco-sync server.
/// </summary>
public sealed class MaiJobHardeningTests : IAsyncDisposable
{
    private const string MaiToken = "mai-hardening-token";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly List<TestHost> _hosts = [];
    private readonly List<Inst> _insts = [];

    public async ValueTask DisposeAsync()
    {
        foreach (var i in _insts) i.Dispose();
        foreach (var h in _hosts) await h.DisposeAsync();
    }

    private sealed class World
    {
        public required Inst T; public required TestHost Host; public required string Org, Agent, Link, Client;
        public JsonObject Write(string path, string body) => new() { ["link_id"] = Link, ["path"] = path, ["body"] = body };
        public JsonObject Submit(string key, string[]? expected = null, string? agent = null, string? client = null)
        {
            var a = new JsonObject { ["job_key"] = key, ["link_id"] = Link, ["agent_id"] = agent ?? Agent, ["brief"] = "Escreva" };
            if (expected != null) a["expected_paths"] = new JsonArray(expected.Select(e => (JsonNode)e).ToArray());
            return (JsonObject)T.Do("numa.jobs.submit", a, T.As(client ?? Client))!;
        }
        public JsonObject Job(string id, string? as_ = null) => (JsonObject)T.Do("numa.jobs.get", new() { ["id"] = id }, T.As(as_ ?? Client))!;
    }

    private async Task<World> SetupAsync()
    {
        var host = await TestHost.StartAsync();
        _hosts.Add(host);
        host.Tokens.Add(MaiToken, "mai-writer", ("space-a", SpaceAccess.ReadWrite));
        var t = new Inst(); _insts.Add(t);
        t.P.Secrets.Set("numa-sync-token", MaiToken);
        var org = t.Org("Casa");
        var agent = t.Agent("Escriba", org, "numa.notes.write");
        t.Grant(agent, "numa.notes.write", "org:" + org);
        var client = t.Agent("Cliente", null);
        t.Grant(client, "numa.jobs.submit", "org:" + org);
        t.Grant(client, "numa.jobs.read", "org:" + org);
        var link = t.Id("numa.links.create", new() { ["organization_id"] = org, ["base_url"] = host.BaseAddress.ToString(), ["space"] = "space-a", ["secret_ref"] = "numa-sync-token" });
        return new World { T = t, Host = host, Org = org, Agent = agent, Link = link, Client = client };
    }

    private static async Task<int> ServerNoteCount(TestHost host)
    {
        var (_, page) = await W.Pull(host.Http, TestHost.TokenA, "space-a", "?limit=500&type=numa.note");
        return page!["deltas"]!.AsArray().Count;
    }

    // ---- 1. done needs persisted confirmation of the required set

    [Fact]
    public async Task ModelSaysFinished_WithoutWritingAnything_IsNeverDone()
    {
        var w = await SetupAsync();
        w.T.Model.Then(Text("Escrevi todas as notas."));
        var id = w.Submit("sem-gravar", ["Mai/a.md"])["id"]!.ToString();
        await w.T.Drain();
        var j = w.Job(id);
        Assert.NotEqual("done", j["state"]!.ToString());
        Assert.Equal("failed", j["state"]!.ToString());
        Assert.StartsWith("artifacts_unconfirmed", j["error"]!.ToString());
        Assert.Equal(["Mai/a.md"], j["missing_artifacts"]!.AsArray().Select(m => m!.ToString()));
        Assert.Equal(0, await ServerNoteCount(w.Host));
    }

    [Fact]
    public async Task PartialDelivery_ListsWhatIsMissing_AndIsNotDone()
    {
        var w = await SetupAsync();
        w.T.Model.Then(Calls_(("numa.notes.write", w.Write("Mai/a.md", "um"))));
        w.T.Model.Then(Text("Pronto, duas notas."));
        var id = w.Submit("parcial", ["Mai/a.md", "Mai/b.md"])["id"]!.ToString();
        await w.T.Drain();
        var j = w.Job(id);
        Assert.Equal("failed", j["state"]!.ToString());
        Assert.Equal(["Mai/b.md"], j["missing_artifacts"]!.AsArray().Select(m => m!.ToString()));
        Assert.Equal(1, j["artifacts"]!.AsArray().Count(a => a!["outcome"]!.ToString() == "written"));
        Assert.Equal(1, await ServerNoteCount(w.Host));
    }

    [Fact]
    public async Task AJobWithoutADeclaredSetAndWithoutAnyConfirmedWrite_IsNotDone()
    {
        var w = await SetupAsync();
        w.T.Model.Then(Text("Pronto, escrevi tudo."));                       // the model claims success and wrote nothing
        var id = w.Submit("sem-nada")["id"]!.ToString();                      // no expected_paths either
        await w.T.Drain();
        var j = w.Job(id);
        Assert.NotEqual("done", j["state"]!.ToString());
        Assert.Equal("failed", j["state"]!.ToString());
        Assert.StartsWith("artifacts_unconfirmed", j["error"]!.ToString());
        Assert.Empty(j["artifacts"]!.AsArray());
        Assert.Equal(0, await ServerNoteCount(w.Host));
    }

    [Fact]
    public async Task ARejectedOrConflictingDelivery_WithoutADeclaredSet_IsNotDone()
    {
        var w = await SetupAsync();
        w.T.Model.Then(Calls_(("numa.notes.write", w.Write("Mai/a.md", "um"))));
        w.T.Model.Then(Text("ok"));
        var id = w.Submit("sem-conjunto")["id"]!.ToString();
        await w.T.Drain();
        Assert.Equal("done", w.Job(id)["state"]!.ToString());          // every attempted delivery confirmed
        // a second job whose only delivery conflicts with what is already at the server
        w.T.Model.Then(Calls_(("numa.notes.write", w.Write("Mai/a.md", "outro corpo"))));
        w.T.Model.Then(Text("ok"));
        var id2 = w.Submit("conflito")["id"]!.ToString();
        await w.T.Drain();
        Assert.Equal("failed", w.Job(id2)["state"]!.ToString());
    }

    [Fact]
    public async Task ConfirmedDelivery_SurvivesARestart_AndStaysDone()
    {
        var w = await SetupAsync();
        w.T.Model.Then(Calls_(("numa.notes.write", w.Write("Mai/a.md", "um"))));
        w.T.Model.Then(Calls_(("numa.notes.write", w.Write("Mai/b.md", "dois"))));
        w.T.Model.Then(Text("fim"));
        var id = w.Submit("restart", ["Mai/a.md", "Mai/b.md"])["id"]!.ToString();
        await w.T.Drain();
        Assert.Equal("done", w.Job(id)["state"]!.ToString());

        var p2 = new Platform(new PlatformOptions { DataDir = w.T.Dir }, w.T.Clock);          // a new process on the same data directory
        var j = (JsonObject)p2.Execute(p2.Authenticate(w.T.OwnerToken)!, "numa.jobs.get", new() { ["id"] = id })!;
        Assert.Equal("done", j["state"]!.ToString());
        Assert.Empty(j["missing_artifacts"]!.AsArray());
        Assert.All(j["artifacts"]!.AsArray(), a => Assert.Equal("written", a!["outcome"]!.ToString()));
        Assert.Equal(2, await ServerNoteCount(w.Host));
    }

    // ---- 2. dedupe never crosses principals; authority is checked before queuing

    [Fact]
    public async Task SameKeyFromAnotherPrincipal_GetsItsOwnJob_AndNeverTheStateOrArtifactsOfTheFirst()
    {
        var w = await SetupAsync();
        var other = w.T.Agent("Outro-cliente", null);
        w.T.Grant(other, "numa.jobs.submit", "org:" + w.Org);              // may submit, may NOT read other people's jobs
        w.T.Model.Then(Calls_(("numa.notes.write", w.Write("Mai/a.md", "um"))));
        w.T.Model.Then(Text("ok"));
        var first = w.Submit("mesma-chave", ["Mai/a.md"]);
        await w.T.Drain();

        var mine = w.Submit("mesma-chave", ["Mai/a.md"], client: other);
        Assert.NotEqual(first["id"]!.ToString(), mine["id"]!.ToString());
        Assert.Null(mine["duplicate"]);
        Assert.Equal("queued", mine["state"]!.ToString());
        Assert.Empty(mine["artifacts"]!.AsArray());
        Ex.Throws(() => w.Job(first["id"]!.ToString(), other), "forbidden");

        var again = w.Submit("mesma-chave", ["Mai/a.md"]);                 // the author still gets the same job back
        Assert.Equal(first["id"]!.ToString(), again["id"]!.ToString());
        Assert.True(again["duplicate"]!.GetValue<bool>());
        Assert.Equal("mesma-chave", again["job_key"]!.ToString());
    }

    private static int JobCount(World w) => ((JsonArray)w.T.Do("numa.jobs.list", new() { ["link_id"] = w.Link })!).Count;

    [Fact]
    public async Task RevokedAgentGrant_IsRefusedBeforeQueuing_EvenForAnExistingKey()
    {
        var w = await SetupAsync();
        var grant = w.T.Id("grants.create", new() { ["subject_id"] = w.Agent, ["action"] = "numa.notes.write", ["scope"] = "org:" + w.Org, ["delegable"] = false, ["requires_approval"] = false });
        w.Submit("antes");
        var before = JobCount(w);
        foreach (var g in ((JsonArray)w.T.Do("grants.list", new() { ["subject_id"] = w.Agent })!).Select(g => g!["id"]!.ToString()).ToList())
            w.T.Do("grants.revoke", new() { ["id"] = g });
        Assert.NotNull(grant);
        Ex.Throws(() => w.Submit("depois"), "agent_not_authorized");
        Ex.Throws(() => w.Submit("antes"), "agent_not_authorized");        // no replay of an old job with authority that no longer exists
        Assert.Equal(before, JobCount(w));
    }

    [Fact]
    public async Task ARevokedRequesterGrant_CannotSubmit()
    {
        var w = await SetupAsync();
        w.Submit("k1");
        foreach (var g in ((JsonArray)w.T.Do("grants.list", new() { ["subject_id"] = w.Client })!).Select(g => g!["id"]!.ToString()).ToList())
            w.T.Do("grants.revoke", new() { ["id"] = g });
        Ex.Throws(() => w.Submit("k1"), "forbidden");
        Ex.Throws(() => w.Submit("k2"), "forbidden");
    }

    [Theory]
    [InlineData("Outra/x.md", "path_outside_designated_folder")]
    [InlineData("Mai/../x.md", "invalid_argument")]
    [InlineData(".urbe/x.md", "invalid_argument")]
    [InlineData("Mai/x.txt", "invalid_argument")]
    public async Task ExpectedPathsOutsideTheDesignatedFolder_AreRefusedWithoutQueuing(string path, string code)
    {
        var w = await SetupAsync();
        Ex.Throws(() => w.Submit("fora", [path]), code);
        Assert.Equal(0, JobCount(w));
    }

    [Fact]
    public async Task AnAgentWiderThanItsRequester_IsRefusedWithoutQueuing()
    {
        var w = await SetupAsync();
        var wide = w.T.Agent("Escriba-largo", null, "numa.notes.write");
        w.T.Grant(wide, "numa.notes.write", "instance");                    // wider than the requester's org scope
        Ex.Throws(() => w.Submit("largo", agent: wide), "delegation_exceeds_requester");
        Assert.Equal(0, JobCount(w));
        var noGrant = w.T.Agent("Sem-concessao", null, "numa.notes.write");
        Ex.Throws(() => w.Submit("sem", agent: noGrant), "agent_not_authorized");
        Assert.Equal(0, JobCount(w));
    }
}
