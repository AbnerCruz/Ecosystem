using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Ecosystem.Sync.Server;
using Urbe.Client;
using Urbe.Core;
using Urbe.Core.Assistant;
using Urbe.Core.Mai;
using Urbe.Core.Sync;

namespace Ecosystem.Sync.Tests;

/// <summary>
/// Prova B (curso): o Numa pede um curso à Mai e fecha; a Mai executa com o app fechado; ao reabrir há notas reais e editáveis.
/// REAL: o processo do servidor da Mai (`institution serve`, SQLite, fila durável com lease/fencing, aprovação, orçamento), o servidor eco-sync
/// (Kestrel/loopback), o cliente do contrato de pedido do Numa (Urbe.Core.Mai, HTTP) e um cofre de pasta do Numa com sync ligado.
/// SIMULADO: o modelo. É um servidor HTTP compatível com chat/completions que responde por roteiro (função das mensagens), nunca IA real,
/// nenhuma chamada paga, nenhuma chave real. Transporte: token de desenvolvimento em loopback, sem TLS e sem IdP.
/// </summary>
[Collection("mai-process")]
public sealed class CourseEndToEndTests : IAsyncDisposable
{
    private const string MaiSyncToken = "mai-writer-token";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly string _dir = Directory.CreateTempSubdirectory("course-e2e-").FullName;
    private readonly List<IAsyncDisposable> _toDispose = [];

    public async ValueTask DisposeAsync()
    {
        foreach (var d in Enumerable.Reverse(_toDispose)) { try { await d.DisposeAsync(); } catch { } }
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    internal static string Repo()
    {
        for (var d = AppContext.BaseDirectory; d != null; d = Path.GetDirectoryName(d))
            if (File.Exists(Path.Combine(d, "ecosystem.json"))) return d;
        throw new InvalidOperationException("repo root not found");
    }

    // ------------------------------------------------------------------------------------------ the SIMULATED model

    /// <summary>OpenAI-compatible endpoint answering from a script that is a function of the conversation (the count of tool results seen), so a retried call gets the same answer.</summary>
    internal sealed class ScriptedProvider : IAsyncDisposable
    {
        private readonly HttpListener _l = new();
        public int Port { get; }
        public int Requests;
        public Func<int, JsonObject> Reply = _ => Text("(simulado) nada a fazer");
        private (int At, TaskCompletionSource Hit, TaskCompletionSource Release)? _gate;

        public ScriptedProvider()
        {
            var t = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0); t.Start(); Port = ((IPEndPoint)t.LocalEndpoint).Port; t.Stop();
            _l.Prefixes.Add($"http://127.0.0.1:{Port}/");
            _l.Start();
            _ = Task.Run(Loop);
        }

        /// <summary>The call that follows <paramref name="toolResults"/> tool results is held (the worker is "in the middle of the run") until <see cref="Open"/>.</summary>
        public Task GateAt(int toolResults)
        {
            var g = (toolResults, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously), new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
            _gate = g;
            return g.Item2.Task;
        }
        public void Open() { _gate?.Release.TrySetResult(); _gate = null; }

        private async Task Loop()
        {
            while (_l.IsListening)
            {
                HttpListenerContext ctx;
                try { ctx = await _l.GetContextAsync(); } catch { return; }
                _ = Task.Run(() => Handle(ctx));
            }
        }

        private async Task Handle(HttpListenerContext ctx)
        {
            try
            {
                if (ctx.Request.Url!.AbsolutePath.EndsWith("/models")) { await Write(ctx, new JsonObject { ["data"] = new JsonArray(new JsonObject { ["id"] = "scripted-1" }) }); return; }
                using var reader = new StreamReader(ctx.Request.InputStream);
                var body = JsonNode.Parse(await reader.ReadToEndAsync())!.AsObject();
                var n = (body["messages"] as JsonArray)!.Count(m => m?["role"]?.ToString() == "tool");
                Interlocked.Increment(ref Requests);
                if (_gate is { } g && g.At == n) { g.Hit.TrySetResult(); await g.Release.Task; }
                var message = Reply(n);
                var calls = message["tool_calls"] != null;
                await Write(ctx, new JsonObject
                {
                    ["id"] = "sim-" + Guid.NewGuid().ToString("N")[..8], ["model"] = "scripted-1",
                    ["choices"] = new JsonArray(new JsonObject { ["index"] = 0, ["message"] = message, ["finish_reason"] = calls ? "tool_calls" : "stop" }),
                    ["usage"] = new JsonObject { ["prompt_tokens"] = 200, ["completion_tokens"] = 40 },
                });
            }
            catch { /* the process that asked was killed: nobody is listening */ }
        }

        private static async Task Write(HttpListenerContext ctx, JsonObject o)
        {
            var bytes = Encoding.UTF8.GetBytes(o.ToJsonString());
            ctx.Response.ContentType = "application/json"; ctx.Response.ContentLength64 = bytes.Length;
            await ctx.Response.OutputStream.WriteAsync(bytes);
            ctx.Response.Close();
        }

        public static JsonObject Text(string t) => new() { ["role"] = "assistant", ["content"] = t };
        public static JsonObject Write_(string link, string path, string body) => new()
        {
            ["role"] = "assistant", ["content"] = null,
            ["tool_calls"] = new JsonArray(new JsonObject
            {
                ["id"] = "call_" + Guid.NewGuid().ToString("N")[..8], ["type"] = "function",
                ["function"] = new JsonObject { ["name"] = "numa__notes__write", ["arguments"] = new JsonObject { ["link_id"] = link, ["path"] = path, ["body"] = body }.ToJsonString() },
            }),
        };

        public ValueTask DisposeAsync() { Open(); try { _l.Stop(); _l.Close(); } catch { } return ValueTask.CompletedTask; }
    }

    // ------------------------------------------------------------------------------------------ the REAL Mai server process

    internal sealed class MaiProcess : IAsyncDisposable
    {
        private Process? _p;
        private readonly string _data;
        private readonly string _profile;
        public int Port { get; }
        public string? OwnerToken;
        public Uri BaseAddress => new($"http://127.0.0.1:{Port}/");
        private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(30) };

        public MaiProcess(string data)
        {
            _data = data;
            var t = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0); t.Start(); Port = ((IPEndPoint)t.LocalEndpoint).Port; t.Stop();
            _profile = Path.Combine(Repo(), "platform", "eco-sync", "profiles", "numa-note.write-profile.v1.json");
            _http.BaseAddress = BaseAddress;
        }

        private static string Dll()
        {
            var cfg = AppContext.BaseDirectory.Contains(Path.DirectorySeparatorChar + "Release" + Path.DirectorySeparatorChar) ? "Release" : "Debug";
            var dll = Path.Combine(Repo(), "apps", "institution", "src", "Institution.Server", "bin", cfg, "net10.0", "institution.dll");
            return File.Exists(dll) ? dll : throw new FileNotFoundException("servidor da Mai não construído", dll);
        }

        public async Task StartAsync(CancellationToken ct)
        {
            var psi = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (var a in new[] { Dll(), "serve", "--data", _data, "--urls", $"http://127.0.0.1:{Port}", "--eco-sync-profile", _profile }) psi.ArgumentList.Add(a);
            _p = Process.Start(psi)!;
            string? codeFile = null;
            _p.OutputDataReceived += (_, e) => { if (e.Data is { } line && Regex.Match(line, @"written to (.+?) \(readable") is { Success: true } m) codeFile = m.Groups[1].Value; };
            _p.ErrorDataReceived += (_, _) => { };
            _p.BeginOutputReadLine(); _p.BeginErrorReadLine();
            for (var i = 0; i < 200; i++)
            {
                try { if ((await _http.GetAsync("health", ct)).IsSuccessStatusCode) break; } catch (HttpRequestException) { }
                await Task.Delay(100, ct);
                if (_p.HasExited) throw new InvalidOperationException("o servidor da Mai saiu: " + _p.ExitCode);
            }
            if (OwnerToken is null)
            {
                await Task.Delay(200, ct);
                var code = (await File.ReadAllTextAsync(codeFile ?? throw new InvalidOperationException("sem código de instalação"), ct)).Trim();
                var r = await Post("api/v1/bootstrap", new JsonObject { ["install_code"] = code, ["owner_name"] = "Dona" }, null);
                OwnerToken = r["token"]!.ToString();
            }
        }

        public void Kill() { if (_p is { HasExited: false }) { _p.Kill(true); _p.WaitForExit(10_000); } }

        private async Task<JsonNode> Post(string path, JsonObject body, string? token)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
            if (token != null) req.Headers.Authorization = new("Bearer", token);
            using var res = await _http.SendAsync(req);
            var j = JsonNode.Parse(await res.Content.ReadAsStringAsync())!;
            if (j["error"] is { } e) throw new InvalidOperationException(e["code"] + ": " + e["message"]);
            return j["data"]!;
        }

        public Task<JsonNode> Cmd(string name, JsonObject? args = null) => Post("api/v1/commands/" + name, args ?? new JsonObject(), OwnerToken);
        public async Task<string> Id(string name, JsonObject args) => (await Cmd(name, args))["id"]!.ToString();

        public ValueTask DisposeAsync() { Kill(); _http.Dispose(); _p?.Dispose(); return ValueTask.CompletedTask; }
    }

    // ------------------------------------------------------------------------------------------ the world

    private sealed class World
    {
        public required TestHost Sync; public required ScriptedProvider Model; public required MaiProcess Mai;
        public required string Org, Agent, Link, DeviceDir;
        public string Vault = "vault-1";
    }

    private sealed record Options(bool Approval = false, bool Priced = false);

    private async Task<World> SetupAsync(Options? o = null)
    {
        o ??= new();
        var sync = await TestHost.StartAsync();
        _toDispose.Add(sync);
        sync.Tokens.Add(MaiSyncToken, "mai-writer", ("space-a", SpaceAccess.ReadWrite));
        var model = new ScriptedProvider();
        _toDispose.Add(model);
        var mai = new MaiProcess(Path.Combine(_dir, "mai-data"));
        _toDispose.Add(mai);
        await mai.StartAsync(Ct);
        var org = await mai.Id("organizations.create", new() { ["name"] = "Casa" });
        await mai.Cmd("secrets.set", new() { ["name"] = "numa-sync-token", ["value"] = MaiSyncToken });
        await mai.Cmd("settings.set", new() { ["key"] = "runs.default_max_tokens", ["value"] = "100" });
        var provider = await mai.Id("providers.create", o.Priced
            ? new() { ["name"] = "simulado", ["base_url"] = $"http://127.0.0.1:{model.Port}/v1", ["default_model"] = "scripted-1", ["cost_policy"] = "priced", ["currency"] = "USD", ["price_in_per_mtok"] = "10", ["price_out_per_mtok"] = "20" }
            : new() { ["name"] = "simulado", ["base_url"] = $"http://127.0.0.1:{model.Port}/v1", ["default_model"] = "scripted-1", ["cost_policy"] = "declared_free" });
        var agent = await mai.Id("agents.create", new() { ["name"] = "Escriba", ["home_org_id"] = org, ["provider_id"] = provider, ["tools"] = new JsonArray("numa.notes.write") });
        await mai.Cmd("grants.create", new() { ["subject_id"] = agent, ["action"] = "numa.notes.write", ["scope"] = "org:" + org, ["requires_approval"] = o.Approval });
        var link = await mai.Id("numa.links.create", new() { ["organization_id"] = org, ["base_url"] = sync.BaseAddress.ToString(), ["space"] = "space-a", ["secret_ref"] = "numa-sync-token" });
        var w = new World { Sync = sync, Model = model, Mai = mai, Org = org, Agent = agent, Link = link, DeviceDir = Path.Combine(_dir, "device") };
        // the person's device: the connection kept in the private device storage, keyed by the vault (the owner's token: the person is the owner of their own Mai)
        new MaiDeviceStore(new FolderAssistantStorage(w.DeviceDir)).Save(w.Vault, new MaiConnection(mai.BaseAddress.ToString(), mai.OwnerToken!, link, agent, "Mai/", true));
        return w;
    }

    /// <summary>One "opening" of the Numa app: the client of the job contract built from what the device saved. Disposing it is closing the app.</summary>
    private sealed class NumaApp : IDisposable
    {
        private readonly HttpClient _http;
        public IMaiClient Client { get; }
        public NumaApp(World w)
        {
            var conn = new MaiDeviceStore(new FolderAssistantStorage(w.DeviceDir)).Load(w.Vault)!;
            _http = new HttpClient { BaseAddress = conn.BaseAddress, Timeout = TimeSpan.FromSeconds(20) };
            Client = new HttpMaiClient(_http, () => conn);
        }
        public void Dispose() => _http.Dispose();
    }

    private static MaiCourseRequest Course(string key = "curso-fotossintese-1", IEnumerable<MaiBudgetLine>? budget = null, int topics = 4)
        => new("Fotossíntese", "Iniciante", new[] { "A luz", "Cloroplastos", "As duas etapas", "Revisão" }.Take(topics), null, budget, key);

    private static string[] Paths => Course().ExpectedPaths("Mai/").ToArray();
    private static string Body(int i) => $"# {Path.GetFileNameWithoutExtension(Paths[i])}\n\n> SIMULADO: texto de um modelo roteirizado nos testes, não de IA real.\n\nConteúdo da aula {i + 1}.\n";

    private static void ScriptCourse(World w, int notes = 4, string finalText = "Escrevi as notas do curso.")
        => w.Model.Reply = n => n < notes ? ScriptedProvider.Write_(w.Link, Paths[n], Body(n)) : ScriptedProvider.Text(finalText);

    private static async Task<MaiJob> WaitAsync(World w, string id, Func<MaiJob, bool> done, int seconds = 60, Action<MaiJob>? each = null)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        MaiJob? last = null;
        while (DateTime.UtcNow < until)
        {
            using var app = new NumaApp(w);                                                   // every look is a fresh opening of the app
            try { last = await app.Client.GetAsync(id, Ct); each?.Invoke(last); if (done(last)) return last; }
            catch (MaiUnreachableException) { /* the Mai is restarting */ }
            await Task.Delay(300, Ct);
        }
        throw new TimeoutException("o pedido não chegou ao estado esperado; último: " + (last is null ? "nenhum" : last.State + " " + last.WaitReason + " " + last.Error + " entregues=" + last.DeliveredPaths.Count));
    }

    private static async Task<List<(string Key, bool Deleted, string? Body)>> ServerNotes(TestHost host)
    {
        var (_, page) = await W.Pull(host.Http, TestHost.TokenA, "space-a", "?limit=500&type=numa.note");
        return page!["deltas"]!.AsArray().GroupBy(d => d!["recordId"]!.GetValue<string>()).Select(g => g.Last()!)
            .Select(d => (d["key"]?.GetValue<string>() ?? "", d["deleted"]!.GetValue<bool>(), d["body"]?.GetValue<string>())).ToList();
    }

    // ---- a real Numa folder vault with sync on, the way the other eco-sync/Numa tests open one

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
    }

    private async Task<Numa> OpenNumaAsync(TestHost host)
    {
        var root = Path.Combine(_dir, "numa");
        Directory.CreateDirectory(Path.Combine(root, ".urbe"));
        if (!File.Exists(Path.Combine(root, ".urbe", "mapa.json"))) File.WriteAllText(Path.Combine(root, ".urbe", "mapa.json"), "{\"v\":4,\"notas\":{}}");
        var storage = new FolderVaultStorage(_ => Task.FromResult<string?>(root), Path.Combine(_dir, "sel-numa.json"));
        var snapshot = await storage.PickAsync(Ct) ?? throw new InvalidOperationException();
        string? Text(string path) => snapshot.Files.FirstOrDefault(f => string.Equals(f.Key, path, StringComparison.OrdinalIgnoreCase)).Value is { } f ? Encoding.UTF8.GetString(f.Bytes.Span).TrimStart('﻿') : null;
        var notes = snapshot.Documents.Where(d => d.Text is not null).ToList();
        var known = NoteLibrary.Ids(notes.Select(n => n.Path), Text(NoteLibrary.Path), snapshot.MapJson);
        var library = NoteLibrary.Open(notes.Select(n => (n.Path, n.Text!, known[n.Path] ?? DocumentModel.CreateDocumentId())).ToList(), Text(NoteLibrary.Path), snapshot.MapJson, null, await storage.ListFolderPathsAsync());
        var http = new HttpClient { BaseAddress = host.BaseAddress, Timeout = TimeSpan.FromSeconds(30) };
        var n = new Numa { Root = root, Storage = storage, Library = library };
        NoteSyncSettings.Set(storage.OpenSyncStorage()!, true);
        n.Host = NoteSyncHost.TryOpen(storage, library, () => n.Trash, new HttpSyncAuthority(http, "space-a", () => TestHost.TokenA))!;
        return n;
    }

    // ------------------------------------------------------------------------------------------ the proofs

    [Fact]
    public async Task Course_AskedThenAppClosed_WorkerKilledMidRun_ReopenedNumaHasRealEditableNotes_AndDoneOnlyAfterConfirmation()
    {
        var w = await SetupAsync();
        ScriptCourse(w);
        var gate = w.Model.GateAt(2);                                                          // the run stops, in the middle, before the third note

        string id;
        using (var app = new NumaApp(w))                                                       // the person asks for the course...
        {
            var job = await app.Client.SubmitAsync(Course(), Ct);
            id = job.Id;
            Assert.Equal(["Mai/Curso Fotossíntese/01 A luz.md", "Mai/Curso Fotossíntese/02 Cloroplastos.md", "Mai/Curso Fotossíntese/03 As duas etapas.md", "Mai/Curso Fotossíntese/04 Revisão.md"], job.ExpectedPaths);
            Assert.True(job.State is MaiJobState.Queued or MaiJobState.Running);
            Assert.Equal(4, job.MissingPaths.Count);
        }                                                                                      // ...and the app is closed: nothing of the Numa is alive now.

        await gate.WaitAsync(TimeSpan.FromSeconds(40), Ct);                                    // the Mai worked alone; two notes are delivered
        Assert.Equal(2, (await ServerNotes(w.Sync)).Count);
        MaiJob mid;
        using (var app = new NumaApp(w)) mid = await app.Client.GetAsync(id, Ct);
        Assert.Equal(MaiJobState.Running, mid.State);                                          // not "done" while artifacts are missing
        Assert.Equal(2, mid.DeliveredPaths.Count);
        Assert.Equal(2, mid.MissingPaths.Count);

        w.Mai.Kill();                                                                          // kill -9 of the Mai (worker and server) mid-run
        await Assert.ThrowsAsync<MaiUnreachableException>(async () => { using var app = new NumaApp(w); await app.Client.GetAsync(id, Ct); });
        w.Model.Open();
        await w.Mai.StartAsync(Ct);                                                            // restarted on the same data; the lease of the dead worker expires, another resumes

        var seenDone = false;
        var done = await WaitAsync(w, id, j => j.State == MaiJobState.Done, 150, j =>
        {
            if (j.State == MaiJobState.Done) { seenDone = true; Assert.Equal(4, j.DeliveredPaths.Count); Assert.Empty(j.MissingPaths); }
            else Assert.NotEqual(MaiJobState.Failed, j.State);
        });
        Assert.True(seenDone);
        Assert.Equal(Paths.Order(), done.DeliveredPaths);
        Assert.All(done.Artifacts, a => Assert.Equal("written", a.Outcome));
        Assert.Equal(4, (await ServerNotes(w.Sync)).Count);                                    // one record per note: the interrupted step did not duplicate

        // the person opens the Numa with sync on: the notes arrive as ordinary notes, with the exact text
        var numa = await OpenNumaAsync(w.Sync);
        numa.Sync();
        for (var i = 0; i < 4; i++)
        {
            Assert.Equal(Body(i), numa.Disk(Paths[i]));
            Assert.NotNull(numa.Library.Store.Get(Paths[i]));
        }
        // ...that the person edits; the edit travels back and the Mai's delivery stays recorded intact
        await numa.EditAsync(Paths[1], Body(1) + "\nMinha anotação.\n");
        numa.Sync();
        Assert.Contains(await ServerNotes(w.Sync), n => n.Key == Paths[1] && n.Body == Body(1) + "\nMinha anotação.\n");
        var (_, log) = await W.Pull(w.Sync.Http, TestHost.TokenA, "space-a", "?limit=500&type=numa.note");
        Assert.Contains(log!["deltas"]!.AsArray(), d => d!["key"]?.GetValue<string>() == Paths[1] && d["body"]?.GetValue<string>() == Body(1));   // the Mai's own revision is still in the log
        MaiJob after;
        using (var app = new NumaApp(w)) after = await app.Client.GetAsync(id, Ct);
        Assert.Equal(MaiJobState.Done, after.State);
        Assert.Equal(done.Artifacts.Select(a => a.Path), after.Artifacts.Select(a => a.Path));
        Assert.All(after.Artifacts, a => Assert.Equal("written", a.Outcome));

        // the same request sent again (retry after a lost answer) is the same job, never a second course
        using (var app = new NumaApp(w))
        {
            var again = await app.Client.SubmitAsync(Course(), Ct);
            Assert.Equal(id, again.Id);
            Assert.Single(await app.Client.ListAsync(Ct));
        }
    }

    [Fact]
    public async Task ApprovalBound_AppClosed_JobWaitsForTheReopenedApp_ApproveAndCancel()
    {
        var w = await SetupAsync(new Options(Approval: true));
        ScriptCourse(w, 2);
        string id;
        using (var app = new NumaApp(w)) id = (await app.Client.SubmitAsync(Course(topics: 2), Ct)).Id;      // asks, closes
        var waiting = await WaitAsync(w, id, j => j.State == MaiJobState.WaitingApproval, 40);
        Assert.Empty(await ServerNotes(w.Sync));                                                    // nothing is delivered before the person approves
        var approval = Assert.Single(waiting.PendingApprovals);
        Assert.Equal(Paths[0], approval.Path);

        using (var app = new NumaApp(w))                                                            // reopened: the decision is bound to the exact note
        {
            await app.Client.ApproveAsync(approval.Id, true, Ct);
        }
        var second = await WaitAsync(w, id, j => j.State == MaiJobState.WaitingApproval && j.PendingApprovals.Any(a => a.Path == Paths[1]), 40);
        Assert.Single(await ServerNotes(w.Sync));
        using (var app = new NumaApp(w)) await app.Client.ApproveAsync(second.PendingApprovals[0].Id, true, Ct);
        await WaitAsync(w, id, j => j.State == MaiJobState.Done, 40);
        Assert.Equal(2, (await ServerNotes(w.Sync)).Count);

        // a second request is cancelled while it waits: nothing is delivered for it
        ScriptCourse(w, 2);
        string id2;
        using (var app = new NumaApp(w)) id2 = (await app.Client.SubmitAsync(Course("curso-2", topics: 2), Ct)).Id;
        var waiting2 = await WaitAsync(w, id2, j => j.State == MaiJobState.WaitingApproval, 40);
        using (var app = new NumaApp(w)) await app.Client.CancelAsync(waiting2.ExecutionId, Ct);
        var cancelled = await WaitAsync(w, id2, j => j.State == MaiJobState.Cancelled, 20);
        Assert.Empty(cancelled.DeliveredPaths);
    }

    [Fact]
    public async Task ModelSaysDoneEarly_JobIsNotDone_BecauseTheArtifactsAreNotConfirmed()
    {
        var w = await SetupAsync();
        ScriptCourse(w, notes: 2, finalText: "Pronto, o curso está completo.");                    // SIMULATED model claims it finished after two of four notes
        string id;
        using (var app = new NumaApp(w)) id = (await app.Client.SubmitAsync(Course(), Ct)).Id;
        var job = await WaitAsync(w, id, j => j.IsFinished, 60);
        Assert.Equal(MaiJobState.Failed, job.State);
        Assert.Contains("artifacts_unconfirmed", job.Error);
        Assert.Equal(2, job.DeliveredPaths.Count);
        Assert.Equal([Paths[2], Paths[3]], job.MissingPaths.Order());
        Assert.Equal(2, (await ServerNotes(w.Sync)).Count);
    }

    [Fact]
    public async Task BudgetStop_HaltsTheJobAndItsWrites_UntilTheOwnerRaisesTheLimit()
    {
        var w = await SetupAsync(new Options(Priced: true));
        ScriptCourse(w);                                                                            // each model call costs 0.0028 USD at the declared prices
        string id;
        using (var app = new NumaApp(w)) id = (await app.Client.SubmitAsync(Course(budget: [new MaiBudgetLine("USD", "0.0125")]), Ct)).Id;
        var stopped = await WaitAsync(w, id, j => j.State == MaiJobState.Blocked, 60);
        Assert.True(stopped.IsBudgetStop, stopped.WaitReason);
        Assert.Equal("Parou no limite", MaiJobWords.Chip(stopped));
        var written = stopped.DeliveredPaths.Count;
        Assert.InRange(written, 1, 3);
        Assert.Equal(written, (await ServerNotes(w.Sync)).Count);
        await Task.Delay(2500, Ct);                                                                 // it does not keep writing while stopped
        Assert.Equal(written, (await ServerNotes(w.Sync)).Count);
        var requests = w.Model.Requests;
        await Task.Delay(1500, Ct);
        Assert.Equal(requests, w.Model.Requests);                                                   // and does not keep calling the model (no spend)

        var accounts = await w.Mai.Cmd("resources.list");
        var account = accounts.AsArray().Single(a => a!["scope"]!.ToString() == "job:" + id)!["id"]!.ToString();
        await w.Mai.Cmd("resources.adjust", new() { ["id"] = account, ["delta"] = "1.00", ["note"] = "mais orçamento" });
        var done = await WaitAsync(w, id, j => j.State == MaiJobState.Done, 60);
        Assert.Equal(4, done.DeliveredPaths.Count);
        Assert.Equal(4, (await ServerNotes(w.Sync)).Count);
    }

    [Fact]
    public async Task RevokedGrant_StopsFurtherWrites_EvenForAJobAlreadyRunning()
    {
        var w = await SetupAsync();
        ScriptCourse(w);
        var gate = w.Model.GateAt(2);
        string id;
        using (var app = new NumaApp(w)) id = (await app.Client.SubmitAsync(Course(), Ct)).Id;
        await gate.WaitAsync(TimeSpan.FromSeconds(40), Ct);
        Assert.Equal(2, (await ServerNotes(w.Sync)).Count);
        var grants = await w.Mai.Cmd("grants.list", new() { ["subject_id"] = w.Agent });
        var grant = grants.AsArray().Single(g => g!["action"]!.ToString() == "numa.notes.write")!["id"]!.ToString();
        await w.Mai.Cmd("grants.revoke", new() { ["id"] = grant });                                 // the owner takes the authority back mid-run
        w.Model.Open();
        var job = await WaitAsync(w, id, j => j.IsFinished, 60);
        Assert.NotEqual(MaiJobState.Done, job.State);                                               // the job is never "done" without its notes
        Assert.Equal(2, job.DeliveredPaths.Count);
        Assert.Equal(2, (await ServerNotes(w.Sync)).Count);                                         // nothing more reached the space
    }
}
