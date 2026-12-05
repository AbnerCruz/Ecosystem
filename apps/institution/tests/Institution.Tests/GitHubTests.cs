using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Institution.Core;
using Institution.Core.Application;

namespace Institution.Tests;

/// <summary>Local stand-in for the GitHub REST API (no real GitHub is ever contacted). Verifies the App JWT and enforces token permissions/repositories.</summary>
public sealed class FakeGitHub : IDisposable
{
    public record Minted(string Token, string[]? Repos, JsonObject Permissions);
    private readonly HttpListener _l = new();
    private readonly RSA _rsa = RSA.Create(2048);
    private readonly Dictionary<string, Minted> _tokens = [];
    public List<Minted> MintedTokens { get; } = [];
    public List<(string method, string path, string? body)> Requests { get; } = [];
    public string Url { get; }
    public string KeyPem => _rsa.ExportPkcs8PrivateKeyPem();
    public string Bare { get; }
    public HashSet<string> Protected { get; } = ["release/1"];
    public JsonObject? LastPr { get; private set; }
    public string CheckConclusion { get; set; } = "success";
    private readonly Task _loop;

    public FakeGitHub()
    {
        var port = new Random().Next(20000, 60000);
        while (true) { try { Url = $"http://127.0.0.1:{port}/"; _l.Prefixes.Add(Url); _l.Start(); break; } catch (HttpListenerException) { port++; _l.Prefixes.Clear(); } }
        Bare = Directory.CreateTempSubdirectory("gh-bare-").FullName;
        var seed = Directory.CreateTempSubdirectory("gh-seed-").FullName;
        G(Bare, "init", "-q", "--bare", "-b", "main");
        G(seed, "init", "-q", "-b", "main");
        File.WriteAllText(Path.Combine(seed, "README.md"), "hello\n");
        G(seed, "add", "-A"); G(seed, "-c", "user.name=s", "-c", "user.email=s@x", "commit", "-q", "-m", "seed");
        G(seed, "push", "-q", Bare, "main");
        G(seed, "push", "-q", Bare, "main:refs/heads/release/1");
        _loop = Task.Run(Loop);
    }

    public static string G(string dir, params string[] args)
    {
        var psi = new System.Diagnostics.ProcessStartInfo("git") { WorkingDirectory = dir, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = System.Diagnostics.Process.Start(psi)!; var o = p.StandardOutput.ReadToEnd(); p.WaitForExit();
        return o;
    }

    private static bool Has(Minted m, string perm, string level) => m.Permissions[perm]?.ToString() is string v && (v == level || (level == "read" && v == "write"));

    private async Task Loop()
    {
        while (_l.IsListening)
        {
            HttpListenerContext c;
            try { c = await _l.GetContextAsync(); } catch { return; }
            try { Handle(c); } catch (Exception e) { Reply(c, 500, new JsonObject { ["message"] = e.Message }); }
        }
    }

    private static void Reply(HttpListenerContext c, int code, JsonNode body)
    {
        var b = Encoding.UTF8.GetBytes(body.ToJsonString()); c.Response.StatusCode = code; c.Response.ContentType = "application/json";
        c.Response.OutputStream.Write(b); c.Response.Close();
    }

    private bool VerifyJwt(string jwt)
    {
        var parts = jwt.Split('.'); if (parts.Length != 3) return false;
        static byte[] D(string s) => Convert.FromBase64String(s.Replace('-', '+').Replace('_', '/').PadRight((s.Length + 3) / 4 * 4, '='));
        if (!_rsa.VerifyData(Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]), D(parts[2]), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)) return false;
        var p = JsonNode.Parse(D(parts[1]))!; var exp = p["exp"]!.GetValue<long>(); var iat = p["iat"]!.GetValue<long>();
        return p["iss"]!.ToString() == "12345" && exp - iat <= 600 + 60;
    }

    private void Handle(HttpListenerContext c)
    {
        var path = c.Request.Url!.AbsolutePath; var m = c.Request.HttpMethod;
        var body = c.Request.HasEntityBody ? new StreamReader(c.Request.InputStream).ReadToEnd() : null;
        lock (Requests) Requests.Add((m, path, body));
        var auth = c.Request.Headers["Authorization"]?.Replace("Bearer ", "") ?? "";
        if (path == "/app/installations/777/access_tokens" && m == "POST")
        {
            if (!VerifyJwt(auth)) { Reply(c, 401, new JsonObject { ["message"] = "bad jwt" }); return; }
            var req = JsonNode.Parse(body!)!.AsObject();
            var t = new Minted("ghs_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(20)), (req["repositories"] as JsonArray)?.Select(n => n!.ToString()).ToArray(), (JsonObject)req["permissions"]!.DeepClone());
            lock (_tokens) { _tokens[t.Token] = t; MintedTokens.Add(t); }
            Reply(c, 201, new JsonObject { ["token"] = t.Token, ["expires_at"] = DateTimeOffset.UtcNow.AddHours(1).ToString("o"), ["permissions"] = t.Permissions.DeepClone() });
            return;
        }
        Minted? tok; lock (_tokens) _tokens.TryGetValue(auth, out tok);
        if (tok == null) { Reply(c, 401, new JsonObject { ["message"] = "Bad credentials" }); return; }
        bool Repo(string name) => tok.Repos == null || tok.Repos.Contains(name);
        if (path == "/installation/repositories") { Reply(c, 200, new JsonObject { ["repositories"] = new JsonArray(new JsonObject { ["full_name"] = "acme/widgets", ["private"] = true, ["default_branch"] = "main" }, new JsonObject { ["full_name"] = "acme/secret-stuff", ["private"] = true, ["default_branch"] = "main" }) }); return; }
        var seg = path.Trim('/').Split('/');
        if (seg is ["repos", var o, var r, ..] )
        {
            if (!Repo(r)) { Reply(c, 404, new JsonObject { ["message"] = "Not Found" }); return; }
            if (o != "acme" || r != "widgets") { Reply(c, 404, new JsonObject { ["message"] = "Not Found" }); return; }
            if (seg.Length == 3) { Reply(c, 200, new JsonObject { ["full_name"] = "acme/widgets", ["clone_url"] = Bare, ["default_branch"] = "main" }); return; }
            if (seg[3] == "branches") { var b = string.Join('/', seg.Skip(4)); if (b == "main") Reply(c, 200, new JsonObject { ["name"] = b, ["protected"] = false }); else if (Protected.Contains(b)) Reply(c, 200, new JsonObject { ["name"] = b, ["protected"] = true }); else Reply(c, 404, new JsonObject { ["message"] = "Branch not found" }); return; }
            if (seg[3] == "pulls" && m == "POST") { if (!Has(tok, "pull_requests", "write")) { Reply(c, 403, new JsonObject { ["message"] = "Resource not accessible by integration" }); return; } LastPr = JsonNode.Parse(body!)!.AsObject(); Reply(c, 201, new JsonObject { ["number"] = 7, ["html_url"] = "https://github.com/acme/widgets/pull/7" }); return; }
            if (seg[3] == "commits" && seg[^1] == "check-runs") { if (!Has(tok, "checks", "read")) { Reply(c, 403, new JsonObject { ["message"] = "Resource not accessible by integration" }); return; } Reply(c, 200, new JsonObject { ["total_count"] = 2, ["check_runs"] = new JsonArray(new JsonObject { ["name"] = "build", ["status"] = "completed", ["conclusion"] = CheckConclusion, ["html_url"] = "https://github.com/x/1" }, new JsonObject { ["name"] = "test", ["status"] = "completed", ["conclusion"] = "success", ["html_url"] = "https://github.com/x/2" }) }); return; }
        }
        if (seg is ["orgs", "acme", "repos"] && m == "POST")
        {
            if (!Has(tok, "administration", "write")) { Reply(c, 403, new JsonObject { ["message"] = "Resource not accessible by integration" }); return; }
            var n = JsonNode.Parse(body!)!["name"]!.ToString(); Reply(c, 201, new JsonObject { ["full_name"] = "acme/" + n, ["html_url"] = "https://github.com/acme/" + n }); return;
        }
        Reply(c, 404, new JsonObject { ["message"] = "Not Found" });
    }

    public void Dispose() { _l.Stop(); _l.Close(); try { Directory.Delete(Bare, true); } catch { } }
}

public class GitHubConnectorTests
{
    private sealed class Rig : IDisposable
    {
        public Inst T = new(); public FakeGitHub Gh = new(); public string Org; public string Agent; public Actor A;
        public Rig(params string[] grants)
        {
            T.P.HttpHandlerFactory = () => new HttpClientHandler();
            T.Do("secrets.set", new() { ["name"] = "github-app-key", ["value"] = Gh.KeyPem });
            T.Do("github.configure", new() { ["app_id"] = "12345", ["installation_id"] = "777", ["api_url"] = Gh.Url, ["allow_local_remotes"] = true });
            Org = T.Org("Acme");
            Agent = T.Agent("Dev", Org); A = T.As(Agent);
            foreach (var g in grants) T.Grant(Agent, g, "org:" + Org);
        }
        public void Select(params string[] branches) => T.Do("github.repos.select", new() { ["repo"] = "acme/widgets", ["organization_id"] = Org, ["allowed_branches"] = new JsonArray(branches.Select(b => (JsonNode)b).ToArray()) });
        public JsonNode? Do(string cmd, JsonObject a) => T.Do(cmd, a, A);
        public string Remote(string branch) => FakeGitHub.G(Gh.Bare, "log", "-1", "--format=%an|%s", branch).Trim();
        public bool RemoteHas(string branch) => FakeGitHub.G(Gh.Bare, "branch", "--list", branch).Trim() != "";
        public void Dispose() { T.Dispose(); Gh.Dispose(); }
    }

    [Fact]
    public void Owner_selects_repositories_and_agents_only_see_and_reach_those()
    {
        using var r = new Rig("github.repos.list", "github.clone");
        var avail = (JsonArray)r.T.Do("github.repos.available", new())!;
        Assert.Equal(2, avail.Count);
        Assert.Empty((JsonArray)r.Do("github.repos.list", new() { ["organization_id"] = r.Org })!);
        Ex.Throws(() => r.Do("github.clone", new() { ["repo"] = "acme/widgets" }), "forbidden"); // unselected: no org scope covers it
        r.T.Grant(r.Agent, "github.clone", "instance");
        Ex.Throws(() => r.Do("github.clone", new() { ["repo"] = "acme/widgets" }), "repo_not_selected");
        r.Select("agent/*");
        var list = (JsonArray)r.Do("github.repos.list", new() { ["organization_id"] = r.Org })!;
        Assert.Equal("acme/widgets", list.Single()!["repo"]!.ToString());
        Ex.Throws(() => r.Do("github.clone", new() { ["repo"] = "acme/secret-stuff" }), "repo_not_selected");
        Ex.Throws(() => r.T.Do("github.repos.select", new() { ["repo"] = "acme/other", ["allowed_branches"] = new JsonArray("x") }), "repo_not_accessible");
        Ex.Throws(() => r.Do("github.repos.select", new() { ["repo"] = "acme/widgets", ["allowed_branches"] = new JsonArray("*") }), "forbidden"); // owner only
        r.T.Do("github.repos.unselect", new() { ["repo"] = "acme/widgets" });
        Assert.Empty((JsonArray)r.Do("github.repos.list", new() { ["organization_id"] = r.Org })!);
    }

    [Fact]
    public void Agent_without_grant_is_denied_everything()
    {
        using var r = new Rig();
        r.Select("agent/*");
        var minted = r.Gh.MintedTokens.Count;
        foreach (var (cmd, args) in new (string, JsonObject)[] {
            ("github.repos.list", new() { ["organization_id"] = "none" }), ("github.clone", new() { ["repo"] = "acme/widgets" }),
            ("github.push", new() { ["repo"] = "acme/widgets", ["branch"] = "agent/x", ["message"] = "m" }),
            ("github.pr.create", new() { ["repo"] = "acme/widgets", ["head"] = "agent/x", ["title"] = "t" }),
            ("github.checks.read", new() { ["repo"] = "acme/widgets", ["ref"] = "main" }),
            ("github.repo.create", new() { ["owner"] = "acme", ["name"] = "n" }),
            ("github.configure", new() { ["app_id"] = "1", ["installation_id"] = "1" }), ("github.repos.available", new()) })
            Ex.Throws(() => r.Do(cmd, args), "forbidden");
        Assert.Equal(minted, r.Gh.MintedTokens.Count); // denial happens before any token exists
    }

    [Fact]
    public void Clone_puts_only_files_in_the_workspace_using_a_one_repo_read_only_token()
    {
        using var r = new Rig("github.clone");
        r.Select("agent/*");
        var res = (JsonObject)r.Do("github.clone", new() { ["repo"] = "acme/widgets" })!;
        Assert.Equal("hello\n", r.Do("files.read", new() { ["path"] = "widgets/README.md" })!["content"]!.ToString());
        var ws = Directory.GetDirectories(Path.Combine(r.T.Dir, "workspaces", "agents")).Single();
        Assert.Empty(Directory.GetDirectories(ws, ".git", SearchOption.AllDirectories));
        var tok = r.Gh.MintedTokens.Last(t => t.Permissions["contents"] != null);
        Assert.Equal(["widgets"], tok.Repos);
        Assert.Equal("read", tok.Permissions["contents"]!.ToString());
        Assert.Single(tok.Permissions);
        Ex.Throws(() => r.Do("github.clone", new() { ["repo"] = "acme/widgets" }), "target_not_empty");
        Ex.Throws(() => r.Do("github.clone", new() { ["repo"] = "acme/widgets", ["dir"] = "../x" }), "path_escape");
        Ex.Throws(() => r.Do("github.clone", new() { ["repo"] = "acme/widgets", ["dir"] = "w2", ["branch"] = "nope" }), "branch_not_found");
        Assert.Equal("main", res["branch"]!.ToString());
    }

    [Fact]
    public void Push_is_refused_on_unauthorized_branch_and_allowed_on_authorized_one()
    {
        using var r = new Rig("github.clone", "github.push");
        r.Select("agent/*");
        r.Do("github.clone", new() { ["repo"] = "acme/widgets" });
        r.Do("files.write", new() { ["path"] = "widgets/feature.txt", ["content"] = "new\n" });
        var before = r.Gh.MintedTokens.Count;
        Ex.Throws(() => r.Do("github.push", new() { ["repo"] = "acme/widgets", ["branch"] = "feature/x", ["message"] = "m" }), "branch_not_authorized");
        Assert.Equal(before, r.Gh.MintedTokens.Count); // refused before touching GitHub
        Assert.False(r.RemoteHas("feature/x"));
        Ex.Throws(() => r.Do("github.push", new() { ["repo"] = "acme/widgets", ["branch"] = "agent/../main", ["message"] = "m" }), "invalid_argument");
        var ok = (JsonObject)r.Do("github.push", new() { ["repo"] = "acme/widgets", ["branch"] = "agent/feat", ["message"] = "add feature" })!;
        Assert.True(ok["pushed"]!.GetValue<bool>());
        Assert.Equal("Dev|add feature", r.Remote("agent/feat"));
        Assert.Equal("seed", r.Remote("main").Split('|')[1]); // main untouched
        var tok = r.Gh.MintedTokens.Last();
        Assert.Equal(["widgets"], tok.Repos); Assert.Equal("write", tok.Permissions["contents"]!.ToString()); Assert.Single(tok.Permissions);
        Assert.Contains("feature.txt", FakeGitHub.G(r.Gh.Bare, "ls-tree", "--name-only", "agent/feat"));
        var again = (JsonObject)r.Do("github.push", new() { ["repo"] = "acme/widgets", ["branch"] = "agent/feat", ["message"] = "same" })!;
        Assert.False(again["pushed"]!.GetValue<bool>());
    }

    [Fact]
    public void Default_and_protected_branches_need_a_grant_naming_push_protected_exactly()
    {
        using var r = new Rig("github.clone", "github.*");
        r.Select("agent/*", "main", "release/*");
        r.Do("github.clone", new() { ["repo"] = "acme/widgets" });
        r.Do("files.write", new() { ["path"] = "widgets/a.txt", ["content"] = "a" });
        JsonObject P(string b) => new() { ["repo"] = "acme/widgets", ["branch"] = b, ["message"] = "m" };
        Ex.Throws(() => r.Do("github.push", P("main")), "forbidden");          // default branch, wildcard grant is not enough
        Ex.Throws(() => r.Do("github.push", P("release/1")), "forbidden");     // protected per the API
        Assert.Equal("seed", r.Remote("main").Split('|')[1]);
        r.T.Grant(r.Agent, "github.push.protected", "org:" + r.Org);
        Assert.True(((JsonObject)r.Do("github.push", P("release/1"))!)["pushed"]!.GetValue<bool>());
        Assert.Equal("Dev|m", r.Remote("release/1"));
    }

    [Fact]
    public void Pull_request_and_checks_work_with_narrow_tokens_and_only_from_authorized_branches()
    {
        using var r = new Rig("github.pr.create", "github.checks.read");
        r.Select("agent/*");
        Ex.Throws(() => r.Do("github.pr.create", new() { ["repo"] = "acme/widgets", ["head"] = "other", ["title"] = "t" }), "branch_not_authorized");
        var pr = (JsonObject)r.Do("github.pr.create", new() { ["repo"] = "acme/widgets", ["head"] = "agent/feat", ["title"] = "Add feature", ["body"] = "why" })!;
        Assert.Equal(7, pr["number"]!.GetValue<int>());
        Assert.Equal("main", r.Gh.LastPr!["base"]!.ToString());
        Assert.Equal("agent/feat", r.Gh.LastPr["head"]!.ToString());
        var pt = r.Gh.MintedTokens.Last(t => t.Permissions["pull_requests"] != null);
        Assert.Equal("write", pt.Permissions["pull_requests"]!.ToString());
        Assert.DoesNotContain(r.Gh.Requests, q => q.path.EndsWith("/merge")); // merging does not exist
        Assert.False(r.T.P.Commands.ContainsKey("github.pr.merge"));
        var ck = (JsonObject)r.Do("github.checks.read", new() { ["repo"] = "acme/widgets", ["ref"] = "agent/feat" })!;
        Assert.True(ck["all_green"]!.GetValue<bool>()); Assert.Equal(2, ck["total"]!.GetValue<int>());
        r.Gh.CheckConclusion = "failure";
        Assert.False(((JsonObject)r.Do("github.checks.read", new() { ["repo"] = "acme/widgets", ["ref"] = "agent/feat" })!)["all_green"]!.GetValue<bool>());
        var ct = r.Gh.MintedTokens.Last();
        Assert.Equal("read", ct.Permissions["checks"]!.ToString()); Assert.Single(ct.Permissions);
    }

    [Fact]
    public void Repo_create_is_separate_and_a_wildcard_grant_does_not_cover_it()
    {
        using var r = new Rig("github.*");
        var args = new JsonObject { ["owner"] = "acme", ["name"] = "fresh", ["organization_id"] = r.Org };
        Ex.Throws(() => r.Do("github.repo.create", args), "forbidden");
        Assert.Empty(r.Gh.MintedTokens);
        r.T.Grant(r.Agent, "github.repo.create", "org:" + r.Org);
        var res = (JsonObject)r.Do("github.repo.create", args)!;
        Assert.Equal("acme/fresh", res["repo"]!.ToString());
        Assert.False(res["selected"]!.GetValue<bool>());
        Ex.Throws(() => r.Do("github.clone", new() { ["repo"] = "acme/fresh" }), "forbidden");
        var t = r.Gh.MintedTokens.Last(); Assert.Equal("write", t.Permissions["administration"]!.ToString()); Assert.Single(t.Permissions);
    }

    [Fact]
    public void Tokens_and_the_app_key_never_appear_in_outputs_events_audit_checkpoints_logs_or_workspace()
    {
        using var r = new Rig("github.*");
        r.T.Grant(r.Agent, "github.push.protected", "org:" + r.Org);
        r.Select("agent/*", "main");
        var outputs = new List<string>();
        outputs.Add(r.Do("github.clone", new() { ["repo"] = "acme/widgets" })!.ToJsonString());
        r.Do("files.write", new() { ["path"] = "widgets/x.txt", ["content"] = "x" });
        outputs.Add(r.Do("github.push", new() { ["repo"] = "acme/widgets", ["branch"] = "agent/t", ["message"] = "m" })!.ToJsonString());
        outputs.Add(r.Do("github.pr.create", new() { ["repo"] = "acme/widgets", ["head"] = "agent/t", ["title"] = "t" })!.ToJsonString());
        outputs.Add(r.Do("github.checks.read", new() { ["repo"] = "acme/widgets", ["ref"] = "agent/t" })!.ToJsonString());
        outputs.Add(r.Do("github.repos.list", new() { ["organization_id"] = r.Org })!.ToJsonString());
        // errors must not echo credentials either
        var err = Assert.Throws<DomainException>(() => r.Do("github.clone", new() { ["repo"] = "acme/widgets", ["branch"] = "nope", ["dir"] = "z" }));
        outputs.Add(err.Message);
        outputs.Add(r.T.Do("events.list", new())?.ToJsonString() ?? "");
        outputs.Add(r.T.Do("audit.list", new())?.ToJsonString() ?? "");
        var secrets = r.Gh.MintedTokens.Select(t => t.Token).ToList();
        var keyBody = string.Concat(r.Gh.KeyPem.Split('\n').Where(l => !l.StartsWith("-----"))).Replace("\r", "");
        Assert.NotEmpty(secrets);
        foreach (var o in outputs) { foreach (var s in secrets) Assert.DoesNotContain(s, o); Assert.DoesNotContain(keyBody[..40], o); }
        // every file in the data directory (db, WAL, workspaces, artifacts, server-side git state) except the write-only secret store
        var jwtLike = new System.Text.RegularExpressions.Regex(@"eyJ[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,}");
        foreach (var f in Directory.EnumerateFiles(r.T.Dir, "*", SearchOption.AllDirectories).Where(f => Path.GetFileName(f) != "secrets.json"))
        {
            string text; try { using var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); using var sr = new StreamReader(fs, Encoding.Latin1); text = sr.ReadToEnd(); } catch { continue; }
            foreach (var s in secrets) Assert.False(text.Contains(s), $"token found in {f}");
            Assert.False(text.Contains(keyBody[..40]), $"app key found in {f}");
            Assert.False(jwtLike.IsMatch(text), $"JWT found in {f}");
        }
        // and the agent sees no GitHub secret through the secrets API
        Ex.Throws(() => r.Do("secrets.list", new()), "forbidden");
        Assert.Contains("github-app-key", r.T.P.Secrets.Names());
    }
}
