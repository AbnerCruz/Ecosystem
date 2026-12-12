using System.Text;
using System.Text.Json.Nodes;
using Ecosystem.Sync.Server;
using Institution.Core;
using Institution.Core.Application;
using Institution.Core.Runtime;
using Institution.Tests;
using Urbe.Client;
using Urbe.Core;
using Urbe.Core.Sync;
using static Institution.Tests.ScriptedModel;

namespace Ecosystem.Sync.Tests;

/// <summary>
/// Prova B (pré-requisito), ADR-0054: pedido durável da Mai que produz notas num espaço do Numa. Mai real (SQLite, fila com lease, aprovação,
/// orçamento) com modelo falso determinístico; servidor eco-sync real em Kestrel/loopback; cofre de pasta real do Numa como cliente.
/// </summary>
public sealed class MaiJobsTests : IAsyncDisposable
{
    private const string MaiToken = "mai-writer-token";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly string _dir = Directory.CreateTempSubdirectory("mai-numa-").FullName;
    private readonly List<TestHost> _hosts = [];
    private readonly List<Inst> _insts = [];

    public async ValueTask DisposeAsync()
    {
        foreach (var i in _insts) i.Dispose();
        foreach (var h in _hosts) await h.DisposeAsync();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    /// <summary>Forwards the request and then drops the answer, as a flaky network does.</summary>
    private sealed class LoseAckHandler : DelegatingHandler
    {
        public sealed class Flag { public volatile bool LoseNextPush; }
        private readonly Flag _flag;
        public LoseAckHandler(Flag flag) : base(new SocketsHttpHandler()) { _flag = flag; }
        private HttpResponseMessage Maybe(HttpRequestMessage r, HttpResponseMessage res)
        {
            if (!_flag.LoseNextPush || r.Method != HttpMethod.Post) return res;
            _flag.LoseNextPush = false; res.Dispose();
            throw new HttpRequestException("resposta perdida");
        }
        protected override HttpResponseMessage Send(HttpRequestMessage r, CancellationToken ct) => Maybe(r, base.Send(r, ct));
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) => Maybe(r, await base.SendAsync(r, ct));
    }

    private sealed class World
    {
        public required Inst T; public required TestHost Host; public required string Org, Agent, Link, Client;
        public JsonObject Write(string path, string body) => new() { ["link_id"] = Link, ["path"] = path, ["body"] = body };
        public Actor ClientActor => T.As(Client);
        public JsonObject Submit(string key, string brief = "Escreva as notas", JsonArray? budget = null, string? agent = null)
        {
            var a = new JsonObject { ["job_key"] = key, ["link_id"] = Link, ["agent_id"] = agent ?? Agent, ["brief"] = brief };
            if (budget != null) a["budget"] = budget.DeepClone();
            return (JsonObject)T.Do("numa.jobs.submit", a, ClientActor)!;
        }
        public JsonObject Job(string id) => (JsonObject)T.Do("numa.jobs.get", new() { ["id"] = id }, ClientActor)!;
        public string State(string id) => Job(id)["state"]!.ToString();
    }

    private async Task<World> SetupAsync(bool approval, string? space = "space-a")
    {
        var host = await TestHost.StartAsync();
        _hosts.Add(host);
        host.Tokens.Add(MaiToken, "mai-writer", ("space-a", SpaceAccess.ReadWrite));   // scoped: one space only
        var t = new Inst(); _insts.Add(t);
        t.P.Secrets.Set("numa-sync-token", MaiToken);
        var org = t.Org("Casa");
        var agent = t.Agent("Escriba", org, "numa.notes.write");
        t.Grant(agent, "numa.notes.write", "org:" + org, approval: approval);
        var client = t.Agent("Cliente-Numa", null);
        t.Grant(client, "numa.jobs.submit", "org:" + org);
        t.Grant(client, "numa.jobs.read", "org:" + org);
        var link = t.Id("numa.links.create", new() { ["organization_id"] = org, ["base_url"] = host.BaseAddress.ToString(), ["space"] = space, ["secret_ref"] = "numa-sync-token" });
        return new World { T = t, Host = host, Org = org, Agent = agent, Link = link, Client = client };
    }

    // ---- a real Numa folder vault, the same way the other eco-sync/Numa tests open one

    private sealed class Numa
    {
        public required string Root; public required FolderVaultStorage Storage; public required NoteLibrary Library; public LegacyTrash Trash = new(); public NoteSyncHost Host = null!;
        public (SyncPushSummary Push, SyncPullSummary? Pull) Sync() { Host.Reconcile(); return Host.Engine.Sync(); }
        public string Disk(string path) => File.ReadAllText(Path.Combine(Root, path));
        public bool Has(string path) => File.Exists(Path.Combine(Root, path));
        public async Task EditAsync(string path, string content)
        {
            await Storage.SaveExistingTextFileAsync(path, content, Ct);
            Library.Edited(path, content, 2_000);
            await Storage.SaveNotesRecordAsync(Library.Serialize(), Ct);
            Host.Reconcile();
        }
        public async Task DeleteAsync(string path)
        {
            var doc = Library.Store.Get(path)!;
            await Storage.TrashTextFileAsync(path, Trash.ExportWith(doc, 3_000), Ct);
            Trash.Trash(Library.Store, doc.Id, 3_000);
            await Storage.SaveNotesRecordAsync(Library.Serialize(), Ct);
            Host.Reconcile();
        }
        public async Task CreateAsync(string path, string content)
        {
            await Storage.CreateTextFileAsync(path, content, Ct);
            Library.AddNote(path, content, 1_000);
            await Storage.SaveNotesRecordAsync(Library.Serialize(), Ct);
            Host.Reconcile();
        }
    }

    private async Task<Numa> OpenNumaAsync(TestHost host, string name = "numa")
    {
        var root = Path.Combine(_dir, name);
        Directory.CreateDirectory(Path.Combine(root, ".urbe"));
        File.WriteAllText(Path.Combine(root, ".urbe", "mapa.json"), "{\"v\":4,\"notas\":{}}");
        var storage = new FolderVaultStorage(_ => Task.FromResult<string?>(root), Path.Combine(_dir, "sel-" + name + ".json"));
        var snapshot = await storage.PickAsync(Ct) ?? throw new InvalidOperationException();
        string? Text(string path) => snapshot.Files.FirstOrDefault(f => string.Equals(f.Key, path, StringComparison.OrdinalIgnoreCase)).Value is { } f
            ? Encoding.UTF8.GetString(f.Bytes.Span).TrimStart('﻿') : null;
        var notes = snapshot.Documents.Where(d => d.Text is not null).ToList();
        var known = NoteLibrary.Ids(notes.Select(n => n.Path), Text(NoteLibrary.Path), snapshot.MapJson);
        var library = NoteLibrary.Open(notes.Select(n => (n.Path, n.Text!, known[n.Path] ?? DocumentModel.CreateDocumentId())).ToList(), Text(NoteLibrary.Path), snapshot.MapJson, null, await storage.ListFolderPathsAsync());
        var http = new HttpClient { BaseAddress = host.BaseAddress, Timeout = TimeSpan.FromSeconds(30) };
        var n = new Numa { Root = root, Storage = storage, Library = library };
        NoteSyncSettings.Set(storage.OpenSyncStorage()!, true);
        n.Host = NoteSyncHost.TryOpen(storage, library, () => n.Trash, new HttpSyncAuthority(http, "space-a", () => TestHost.TokenA))!;
        return n;
    }

    private static async Task<List<(string Key, bool Deleted, string? Body)>> ServerNotes(TestHost host)
    {
        var (_, page) = await W.Pull(host.Http, TestHost.TokenA, "space-a", "?limit=500&type=numa.note");
        // the pull is the ordered log; what is current is the last delta of each record
        return page!["deltas"]!.AsArray().GroupBy(d => d!["recordId"]!.GetValue<string>()).Select(g => g.Last()!)
            .Select(d => (d["key"]?.GetValue<string>() ?? "", d["deleted"]!.GetValue<bool>(), d["body"]?.GetValue<string>())).ToList();
    }

    private static string Tool(JsonObject execLog, int n)
    {
        var results = execLog["log"]!.AsArray().Where(l => l!["kind"]!.ToString() == "tool_result").ToList();
        return results[n]!["data"]!["output"]!.ToString();
    }

    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task ApprovedJob_WritesNotes_ClientClosedMeanwhile_ReopenedNumaReceivesThemAsNormalEditableNotes()
    {
        var w = await SetupAsync(approval: true);
        var t = w.T;
        t.Model.Then(Calls_(("numa.notes.write", w.Write("Mai/Plano.md", "# Plano\n\nprimeira versão\n"))));
        t.Model.Then(Calls_(("numa.notes.write", w.Write("Mai/Pesquisa/Fontes.md", "# Fontes\n- uma\n- duas\n"))));
        t.Model.Then(Text("Escrevi duas notas."));

        var job = w.Submit("pedido-1");
        var id = job["id"]!.ToString();
        Assert.Equal("queued", job["state"]!.ToString());
        Assert.Equal("eco-job.numa-artifacts.v1", job["contract"]!.ToString());

        // No Numa is open anywhere. The worker runs; the first write needs the owner's approval, bound to the exact note.
        await t.Drain();
        Assert.Equal("waiting-approval", w.State(id));
        var pending = (JsonArray)w.Job(id)["pending_approvals"]!;
        Assert.Single(pending);
        Assert.Equal("Mai/Plano.md", pending[0]!["params"]!["path"]!.ToString());
        Assert.Empty(await ServerNotes(w.Host));                // nothing delivered before approval
        Assert.Null(t.W.TryClaim());                            // waiting does not occupy the worker

        t.Do("approvals.decide", new() { ["id"] = pending[0]!["id"]!.ToString(), ["decision"] = "approved" });
        await t.Drain();
        Assert.Equal("waiting-approval", w.State(id));          // the second note asks again
        Assert.Single(await ServerNotes(w.Host));
        var second = (JsonArray)w.Job(id)["pending_approvals"]!;
        t.Do("approvals.decide", new() { ["id"] = second[0]!["id"]!.ToString(), ["decision"] = "approved" });
        await t.Drain();

        var done = w.Job(id);
        Assert.Equal("done", done["state"]!.ToString());
        Assert.Equal(2, done["artifacts"]!.AsArray().Count(a => a!["outcome"]!.ToString() == "written"));
        Assert.Equal(["Mai/Pesquisa/Fontes.md", "Mai/Plano.md"], (await ServerNotes(w.Host)).Select(n => n.Key).Order());

        // The audit trail names the agent, the action and the exact note (approvals bound to the hash of the parameters).
        var audit = (JsonArray)t.Do("audit.list", new() { ["actor_id"] = w.Agent })!;
        Assert.Equal(2, audit.Count(a => a!["action"]!.ToString() == "numa.notes.write" && a["outcome"]!.ToString() == "ok"));

        // Only now the person opens Numa: the notes arrive as ordinary notes with the exact content...
        var numa = await OpenNumaAsync(w.Host);
        numa.Sync();
        Assert.Equal("# Plano\n\nprimeira versão\n", numa.Disk("Mai/Plano.md"));
        Assert.Equal("# Fontes\n- uma\n- duas\n", numa.Disk("Mai/Pesquisa/Fontes.md"));
        Assert.NotNull(numa.Library.Store.Get("Mai/Plano.md"));

        // ...that the person can edit; the edit travels back, and Mai never overwrites it.
        await numa.EditAsync("Mai/Plano.md", "# Plano\n\nrevisado por mim\n");
        numa.Sync();
        Assert.Contains(await ServerNotes(w.Host), n => n.Key == "Mai/Plano.md" && n.Body == "# Plano\n\nrevisado por mim\n");
        t.Grant(w.Agent, "numa.notes.write", "org:" + w.Org);                       // a second, approval-free grant, only to call the tool directly here
        var rewrite = (JsonObject)t.Do("numa.notes.write", w.Write("Mai/Plano.md", "# Plano\n\nMai reescreve\n"), t.P.ActorFor(w.Agent, done["execution_id"]!.ToString()))!;
        Assert.Equal("conflict", rewrite["outcome"]!.ToString());
        Assert.Contains(await ServerNotes(w.Host), n => n.Key == "Mai/Plano.md" && n.Body == "# Plano\n\nrevisado por mim\n");
        var plano = w.Job(id)["artifacts"]!.AsArray().Single(a => a!["path"]!.ToString() == "Mai/Plano.md")!;
        Assert.Equal("written", plano["outcome"]!.ToString());                      // what was delivered stays recorded as delivered...
        Assert.StartsWith("conflict:", plano["detail"]!.ToString());                // ...and the refused rewrite is visible
    }

    [Fact]
    public async Task DeletedByThePerson_IsNotRecreated_AndAnotherNoteAtTheSamePath_IsNotOverwritten()
    {
        var w = await SetupAsync(approval: false);
        var t = w.T;
        t.Model.Then(Calls_(("numa.notes.write", w.Write("Mai/A.md", "a")), ("numa.notes.write", w.Write("Mai/B.md", "b"))));
        t.Model.Then(Text("ok"));
        var id = w.Submit("pedido-t")["id"]!.ToString();
        await t.Drain();
        Assert.Equal("done", w.State(id));
        var numa = await OpenNumaAsync(w.Host);
        numa.Sync();
        await numa.DeleteAsync("Mai/A.md");
        numa.Sync();
        var exe = w.Job(id)["execution_id"]!.ToString();
        var again = (JsonObject)t.Do("numa.notes.write", w.Write("Mai/A.md", "a2"), t.P.ActorFor(w.Agent, exe))!;
        Assert.Equal("rejected", again["outcome"]!.ToString());
        Assert.Contains("tombstoned", again["detail"]!.ToString());
        Assert.DoesNotContain(await ServerNotes(w.Host), n => n.Key == "Mai/A.md" && !n.Deleted);
        Assert.Contains(await ServerNotes(w.Host), n => n.Deleted);

        // a note the person created at a path in the designated folder (another id) is not overwritten either
        await numa.CreateAsync("Mai/Dela.md", "minha");
        numa.Sync();
        var clash = (JsonObject)t.Do("numa.notes.write", w.Write("Mai/Dela.md", "da Mai"), t.P.ActorFor(w.Agent, exe))!;
        Assert.Equal("rejected", clash["outcome"]!.ToString());
        Assert.Contains("keyCollision", clash["detail"]!.ToString());
        Assert.Contains(await ServerNotes(w.Host), n => n.Key == "Mai/Dela.md" && n.Body == "minha");
    }

    [Fact]
    public async Task LostAck_IsRetriedWithTheSameKey_AndMakesNoSecondRevision()
    {
        var w = await SetupAsync(approval: false);
        var t = w.T;
        var flag = new LoseAckHandler.Flag { LoseNextPush = true };
        t.P.HttpHandlerFactory = () => new LoseAckHandler(flag);       // a fresh handler per call, as a real factory
        t.Model.Then(Calls_(("numa.notes.write", w.Write("Mai/Nota.md", "texto"))));
        t.Model.Then(m => { Assert.Equal("numa_unreachable", LastToolResult(m)["error"]!.ToString()); return Calls_(("numa.notes.write", w.Write("Mai/Nota.md", "texto"))); });
        t.Model.Then(m => { Assert.Equal("already_written", LastToolResult(m)["outcome"]!.ToString()); return Text("feito"); });
        var id = w.Submit("pedido-ack")["id"]!.ToString();
        await t.Drain();
        Assert.Equal("done", w.State(id));
        Assert.Single(await ServerNotes(w.Host));                                             // one record
        var (_, page) = await W.Pull(w.Host.Http, TestHost.TokenA, "space-a", "?limit=500&type=numa.note");
        Assert.Single(page!["deltas"]!.AsArray());                                            // one revision in the log, not two
        var a = w.Job(id)["artifacts"]!.AsArray().Single()!;
        Assert.Equal("written", a["outcome"]!.ToString());
        Assert.Contains("duplicate", a["detail"]!.ToString());

        // ledger lost between the push and its record: the same write again is the same operation at the server
        t.P.Db.Write((c, tx) => Institution.Core.Storage.Db.Exec(c, tx, "DELETE FROM numa_job_artifacts"));
        var r = (JsonObject)t.Do("numa.notes.write", w.Write("Mai/Nota.md", "texto"), t.P.ActorFor(w.Agent, w.Job(id)["execution_id"]!.ToString()))!;
        Assert.Equal("already_written", r["outcome"]!.ToString());
        Assert.Single(w.Job(id)["artifacts"]!.AsArray());
    }

    /// <summary>Runs the first write, then emulates a crash after the push was accepted and before the tool result and the ledger row.</summary>
    private async Task<(string Id, string Exec)> CrashAfterThePushAsync(World w, string key)
    {
        var t = w.T;
        t.Model.Then(Calls_(("numa.notes.write", w.Write("Mai/Nota.md", "texto"))));
        var id = w.Submit(key)["id"]!.ToString();
        var e = w.Job(id)["execution_id"]!.ToString();
        await new AgentRunner(t.P).RunStepAsync(t.W.TryClaim()!, Ct);
        Assert.Single(await ServerNotes(w.Host));
        t.P.Db.Write((c, tx) =>
        {
            var cp = J.O(Institution.Core.Storage.Db.Scalar(c, tx, "SELECT checkpoint FROM executions WHERE id=$i", ("$i", e)) as string);
            var msgs = (JsonArray)cp["messages"]!; msgs.Remove(msgs.Last()!);
            var call = (JsonObject)msgs.Last()!["tool_calls"]![0]!;
            cp["pending"] = new JsonArray(new JsonObject { ["id"] = call["id"]!.ToString(), ["fn"] = "numa__notes__write", ["args"] = w.Write("Mai/Nota.md", "texto").ToJsonString(), ["key"] = $"{e}:0:0", ["state"] = "started" });
            Institution.Core.Storage.Db.Exec(c, tx, "UPDATE executions SET checkpoint=$c, state='running' WHERE id=$i", ("$c", J.S(cp)), ("$i", e));
            Institution.Core.Storage.Db.Exec(c, tx, "DELETE FROM numa_job_artifacts");
            // the local idempotency row is written in the same transaction as the record, so the crash loses it too;
            // the eco-sync server keeps its own receipt of the accepted push
            Assert.Equal(1, Institution.Core.Storage.Db.Exec(c, tx, "DELETE FROM idempotency WHERE key=$k", ("$k", $"{e}:0:0")));
            Institution.Core.Storage.Db.Exec(c, tx, "UPDATE jobs SET state='leased', lease_owner='dead', lease_until='2000-01-01T00:00:00.000Z' WHERE json_extract(payload,'$.execution_id')=$i", ("$i", e));
            return 0;
        });
        Assert.Empty(w.Job(id)["artifacts"]!.AsArray());
        return (id, e);
    }

    /// <summary>The delivery ledger holds one written row, confirmed by the server's receipt of the original push.</summary>
    private static void AssertDurablyConfirmed(World w, string id)
    {
        var a = w.Job(id)["artifacts"]!.AsArray().Single()!;
        Assert.Equal("Mai/Nota.md", a["path"]!.ToString());
        Assert.Equal("written", a["outcome"]!.ToString());
        Assert.Contains("duplicate", a["detail"]!.ToString());
        Assert.NotNull(a["seq"]);
    }

    [Fact] // MAI-R03 x Numa: the note reached the server, the process died before the ledger row; resuming confirms it, never "indeterminate"
    public async Task CrashAfterThePush_BeforeTheLedger_ResumeConfirmsTheSameNote_AndTheJobIsDone()
    {
        var w = await SetupAsync(approval: false);
        var t = w.T;
        var (id, e) = await CrashAfterThePushAsync(w, "pedido-retomada");
        t.Model.Then(m => { Assert.Equal("already_written", LastToolResult(m)["outcome"]!.ToString()); return Text("feito"); });
        await t.Drain();
        Assert.Equal("done", w.State(id));
        AssertDurablyConfirmed(w, id);
        var (_, page) = await W.Pull(w.Host.Http, TestHost.TokenA, "space-a", "?limit=500&type=numa.note");
        Assert.Single(page!["deltas"]!.AsArray());                                            // one revision, not two
        var log = (JsonObject)t.Do("executions.log", new() { ["id"] = e })!;
        Assert.DoesNotContain(log["log"]!.AsArray(), l => l!["kind"]!.ToString() == "tool_result" && l["data"]?["status"]?.ToString() == "indeterminate");
    }

    [Fact] // MAI-R03 x Numa: same key and context on resume; a legitimate edit made by the person in the window is kept, never overwritten
    public async Task CrashAfterThePush_PersonEditsInTheWindow_ResumeKeepsTheEdit_AndWritesNothingNew()
    {
        var w = await SetupAsync(approval: false);
        var t = w.T;
        var (id, e) = await CrashAfterThePushAsync(w, "pedido-retomada-editada");
        var numa = await OpenNumaAsync(w.Host);
        numa.Sync();
        await numa.EditAsync("Mai/Nota.md", "editado pela pessoa");
        numa.Sync();
        var (_, before) = await W.Pull(w.Host.Http, TestHost.TokenA, "space-a", "?limit=500&type=numa.note");
        var revisionsBefore = before!["deltas"]!.AsArray().Count;
        t.Model.Then(m => { Assert.Equal("already_written", LastToolResult(m)["outcome"]!.ToString()); return Text("feito"); });
        await t.Drain();
        // the resumed call is the same operation (same op id, same base revision): the server answers from its receipt, nothing new is written
        var (_, after) = await W.Pull(w.Host.Http, TestHost.TokenA, "space-a", "?limit=500&type=numa.note");
        Assert.Equal(revisionsBefore, after!["deltas"]!.AsArray().Count);
        Assert.Contains(await ServerNotes(w.Host), n => n.Key == "Mai/Nota.md" && n.Body == "editado pela pessoa");
        numa.Sync();
        Assert.Equal("editado pela pessoa", numa.Disk("Mai/Nota.md"));
        Assert.Equal("done", w.State(id));
        AssertDurablyConfirmed(w, id);
        var log = (JsonObject)t.Do("executions.log", new() { ["id"] = e })!;
        Assert.DoesNotContain(log["log"]!.AsArray(), l => l!["kind"]!.ToString() == "tool_result" && l["data"]?["status"]?.ToString() == "indeterminate");
    }

    [Fact]
    public async Task JobSurvivesWorkerKill_ResumesAfterRestart_AndAZombieWorkerCannotWrite()
    {
        var w = await SetupAsync(approval: false);
        var t = w.T;
        t.Model.Then(Calls_(("numa.notes.write", w.Write("Mai/1.md", "um"))));
        t.Model.Then(Calls_(("numa.notes.write", w.Write("Mai/2.md", "dois"))));
        t.Model.Then(Text("fim"));
        var id = w.Submit("pedido-kill")["id"]!.ToString();
        await t.Drain(1);                                                                    // step 1 done: note 1 delivered
        Assert.Single(await ServerNotes(w.Host));
        var zombieLease = t.W.TryClaim()!;                                                   // worker 1 takes step 2 ... and is killed
        Assert.NotNull(zombieLease);

        // "restart": a brand new process opens the same data directory later; nothing was kept in memory
        t.Clock.Advance(TimeSpan.FromMinutes(5));
        var p2 = new Platform(new PlatformOptions { DataDir = t.Dir }, t.Clock) { ModelAdapterFactory = _ => t.Model };
        using var w2 = new Worker(p2, "wrk_restarted");
        var lease2 = w2.TryClaim()!;
        Assert.True(lease2.Fence > zombieLease.Fence);

        // the dead worker wakes up and tries to continue: its writes are refused by the fence, nothing reaches the space
        await Assert.ThrowsAsync<FenceLostException>(() => new AgentRunner(t.P).RunStepAsync(zombieLease, Ct));
        Assert.Single(await ServerNotes(w.Host));

        await new AgentRunner(p2).RunStepAsync(lease2, Ct);
        await w2.DrainAsync();
        var owner2 = p2.Authenticate(t.OwnerToken)!;
        var job = (JsonObject)p2.Execute(owner2, "numa.jobs.get", new() { ["id"] = id })!;
        Assert.Equal("done", job["state"]!.ToString());
        Assert.Equal(["Mai/1.md", "Mai/2.md"], (await ServerNotes(w.Host)).Select(n => n.Key).Order());
        Assert.Equal(3, t.Model.Calls.Count);                                                // step 1 was not repeated
        var log = (JsonObject)p2.Execute(owner2, "executions.log", new() { ["id"] = job["execution_id"]!.ToString() })!;
        Assert.Contains(log["log"]!.AsArray(), l => l!["kind"]!.ToString() == "recovered");
    }

    [Fact]
    public async Task RevokedAuthority_StopsWrites_AtEveryLayer()
    {
        // (1) the agent's Mai grant is revoked while the job is queued: the write is refused by the kernel
        var w = await SetupAsync(approval: false);
        var t = w.T;
        t.Model.Then(Calls_(("numa.notes.write", w.Write("Mai/x.md", "x"))));
        t.Model.Then(m => Text("negado: " + LastToolResult(m)["error"]));
        var id = w.Submit("rev-grant")["id"]!.ToString();
        var grant = ((JsonArray)t.Do("grants.list", new() { ["subject_id"] = w.Agent })!).Single(g => g!["action"]!.ToString() == "numa.notes.write")!["id"]!.ToString();
        t.Do("grants.revoke", new() { ["id"] = grant });
        await t.Drain();
        Assert.Empty(await ServerNotes(w.Host));
        Assert.Contains("forbidden", w.Job(id)["result"]!.ToString());

        // (2) the link is revoked (owner): no further write
        t.Do("grants.create", new() { ["subject_id"] = w.Agent, ["action"] = "numa.notes.write", ["scope"] = "org:" + w.Org });
        t.Model.Then(Calls_(("numa.notes.write", w.Write("Mai/y.md", "y"))));
        t.Model.Then(m => Text("negado: " + LastToolResult(m)["error"]));
        var id2 = w.Submit("rev-link")["id"]!.ToString();
        t.Do("numa.links.revoke", new() { ["id"] = w.Link });
        await t.Drain();
        Assert.Contains("link_revoked", w.Job(id2)["result"]!.ToString());
        Ex.Throws(() => w.Submit("rev-link-2"), "link_revoked");
        Assert.Empty(await ServerNotes(w.Host));

        // (3) the sync server revokes the Mai principal's token: the server answers 401 and nothing is written
        var w3 = await SetupAsync(approval: false);
        w3.T.Model.Then(Calls_(("numa.notes.write", w3.Write("Mai/z.md", "z"))));
        w3.T.Model.Then(m => Text("negado: " + LastToolResult(m)["error"]));
        var id3 = w3.Submit("rev-token")["id"]!.ToString();
        w3.Host.Tokens.Revoke(MaiToken);
        await w3.T.Drain();
        Assert.Contains("numa_access_denied", w3.Job(id3)["result"]!.ToString());
        Assert.Empty(await ServerNotes(w3.Host));
        Assert.Equal("numa_access_denied", w3.Job(id3)["artifacts"]!.AsArray().Single()!["outcome"]!.ToString());
    }

    [Fact]
    public async Task Writes_AreScoped_ToTheDesignatedSpaceAndFolder_AndToJobs()
    {
        var w = await SetupAsync(approval: false);
        var t = w.T;
        var id = w.Submit("escopo")["id"]!.ToString();
        var exe = w.Job(id)["execution_id"]!.ToString();
        var actor = t.P.ActorFor(w.Agent, exe);
        Ex.Throws(() => t.Do("numa.notes.write", w.Write("Pessoal/Diario.md", "x"), actor), "path_outside_designated_folder");
        Ex.Throws(() => t.Do("numa.notes.write", w.Write("Mai/../Pessoal/d.md", "x"), actor), "invalid_argument");
        Ex.Throws(() => t.Do("numa.notes.write", w.Write("Mai/sem-extensao", "x"), actor), "invalid_argument");
        Ex.Throws(() => t.Do("numa.notes.write", w.Write(".urbe/mapa.json", "x"), actor), "invalid_argument");
        Ex.Throws(() => t.Do("numa.notes.write", w.Write("Mai/a.md", "x"), t.P.ActorFor(w.Agent)), "no_job_context");       // outside a job
        // an agent with no grant for this organization cannot write at all
        var stranger = t.Agent("Intruso", null, "numa.notes.write");
        Ex.Throws(() => t.Do("numa.notes.write", w.Write("Mai/a.md", "x"), t.P.ActorFor(stranger, exe)), "forbidden");
        // a principal that cannot submit cannot submit
        Ex.Throws(() => t.Do("numa.jobs.submit", new() { ["job_key"] = "k", ["link_id"] = w.Link, ["agent_id"] = w.Agent, ["brief"] = "b" }, t.As(stranger)), "forbidden");
        Ex.Throws(() => t.Do("numa.jobs.get", new() { ["id"] = id }, t.As(stranger)), "forbidden");
        Assert.Empty(await ServerNotes(w.Host));

        // a link pointing at a space the Mai principal's token does not grant: the server answers 404 and nothing is written
        var other = t.Id("numa.links.create", new() { ["organization_id"] = w.Org, ["base_url"] = w.Host.BaseAddress.ToString(), ["space"] = "space-b", ["secret_ref"] = "numa-sync-token" });
        var job2 = (JsonObject)t.Do("numa.jobs.submit", new() { ["job_key"] = "outro", ["link_id"] = other, ["agent_id"] = w.Agent, ["brief"] = "b" }, w.ClientActor)!;
        var r = Ex.Throws(() => t.Do("numa.notes.write", new() { ["link_id"] = other, ["path"] = "Mai/q.md", ["body"] = "q" }, t.P.ActorFor(w.Agent, job2["execution_id"]!.ToString())), "numa_access_denied");
        Assert.Equal(502, r.Status);
        var (_, spaceB) = await W.Pull(w.Host.Http, TestHost.TokenB, "space-b", "?limit=10");
        Assert.Empty(spaceB!["deltas"]!.AsArray());
    }

    [Fact]
    public async Task DuplicateSubmission_IsTheSameJob_AndNeverRunsTwice()
    {
        var w = await SetupAsync(approval: false);
        var t = w.T;
        t.Model.Then(Calls_(("numa.notes.write", w.Write("Mai/U.md", "unica"))));
        t.Model.Then(Text("ok"));
        var budget = new JsonArray(new JsonObject { ["unit"] = "tokens", ["amount"] = "100000" });
        var first = w.Submit("mesmo", "faça", budget);
        var second = w.Submit("mesmo", "faça", budget);                                   // a retried request (lost answer, reopened client)
        Assert.Equal(first["id"]!.ToString(), second["id"]!.ToString());
        Assert.Equal(first["execution_id"]!.ToString(), second["execution_id"]!.ToString());
        Assert.True(second["duplicate"]!.GetValue<bool>());
        Ex.Throws(() => w.Submit("mesmo", "outra coisa", budget), "idempotency_conflict");   // same key, different job
        await t.Drain();
        var after = w.Submit("mesmo", "faça", budget);                                    // even after it finished
        Assert.Equal("done", after["state"]!.ToString());
        await t.Drain();
        Assert.Equal(2, t.Model.Calls.Count);                                             // one run only
        Assert.Single(t.Do("executions.list", new() { ["agent_id"] = w.Agent })!.AsArray());
        Assert.Single(await ServerNotes(w.Host));
        Assert.Single(t.Do("resources.list", new())!.AsArray().Where(a => a!["scope"]!.ToString().StartsWith("job:")).ToList());   // one budget, not two
        // a different key is a different job
        Assert.NotEqual(first["id"]!.ToString(), w.Submit("outro", "faça", budget)["id"]!.ToString());
    }

    [Fact]
    public async Task CostLedger_IsPerJob_AndABudgetStopsTheJob_UntilTheOwnerRaisesIt()
    {
        var w = await SetupAsync(approval: false);
        var t = w.T;
        t.Do("settings.set", new() { ["key"] = "runs.default_max_tokens", ["value"] = "100" });
        var priced = t.Id("providers.create", new() { ["name"] = "scripted-priced", ["base_url"] = "https://scripted.invalid/v1", ["default_model"] = "scripted-1", ["cost_policy"] = "priced", ["currency"] = "USD", ["price_in_per_mtok"] = "10", ["price_out_per_mtok"] = "20" });
        var agent = t.Id("agents.create", new() { ["name"] = "Escriba-pago", ["home_org_id"] = w.Org, ["provider_id"] = priced, ["tools"] = new JsonArray("numa.notes.write") });
        t.Grant(agent, "numa.notes.write", "org:" + w.Org);
        for (var i = 1; i <= 8; i++) t.Model.Then(Calls_(("numa.notes.write", w.Write($"Mai/n{i}.md", "nota " + i))));   // each model call: 200 in / 40 out = 0.0028 USD
        t.Model.Then(Text("fim"));                                                                                          // 100 in / 20 out = 0.0014 USD

        var job = w.Submit("orcado", "oito notas", new JsonArray(new JsonObject { ["unit"] = "USD", ["amount"] = "0.02" }), agent);
        var id = job["id"]!.ToString();
        await t.Drain();
        var blocked = w.Job(id);
        Assert.Equal("blocked", blocked["state"]!.ToString());
        Assert.StartsWith("budget_insufficient", blocked["wait_reason"]!.ToString());
        var spent = decimal.Parse(blocked["cost"]!["USD"]!.ToString(), System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(spent, 0.0028m, 0.02m);
        var written = blocked["artifacts"]!.AsArray().Count;
        Assert.InRange(written, 1, 7);
        Assert.Equal(written, (await ServerNotes(w.Host)).Count);
        Assert.True(blocked["budget"]!.AsArray().Single()!["limit"]!.ToString() is "0.02");
        Assert.Null(t.W.TryClaim());                                                    // stopped, not spinning

        // another job's cost is not mixed in: its ledger is its own
        var other = w.Submit("vazio", "nada");
        Assert.Empty(w.Job(other["id"]!.ToString())["cost"]!.AsObject());
        t.Do("executions.cancel", new() { ["id"] = other["execution_id"]!.ToString() });

        var account = t.Do("resources.list", new())!.AsArray().Single(a => a!["scope"]!.ToString() == "job:" + id)!["id"]!.ToString();
        t.Do("resources.adjust", new() { ["id"] = account, ["delta"] = "1.00", ["note"] = "mais orçamento" });
        await t.Drain();
        var done = w.Job(id);
        Assert.Equal("done", done["state"]!.ToString());
        Assert.Equal(8, done["artifacts"]!.AsArray().Count(a => a!["outcome"]!.ToString() == "written"));
        // 8 model calls x 0.0028 USD + the final answer 0.0014 USD, exactly what the scripted provider reported in tokens at the declared prices
        var total = decimal.Parse(done["cost"]!["USD"]!.ToString(), System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(8 * 0.0028m + 0.0014m, total);
        Assert.NotEmpty(done["cost_ledger"]!.AsArray());
        Assert.All(done["cost_ledger"]!.AsArray(), e => Assert.Equal("consumption", e!["kind"]!.ToString()));
        Assert.Equal(9, t.Model.Calls.Count);
    }
}
