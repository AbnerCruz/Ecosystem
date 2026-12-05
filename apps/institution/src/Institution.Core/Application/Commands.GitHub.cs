using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Institution.Core.Execution;
using Institution.Core.Storage;
using Microsoft.Data.Sqlite;

namespace Institution.Core.Application;

/// <summary>
/// GitHub connector (docs/conectores/GITHUB.md). Agents get separate, narrow actions; the server holds the App key,
/// mints one-repository short-lived installation tokens per operation, runs git itself and hands the workspace only files.
/// </summary>
public sealed partial class Platform
{
    private static readonly Regex RepoRx = new("^[A-Za-z0-9_.-]{1,100}/[A-Za-z0-9_.-]{1,100}$", RegexOptions.Compiled);
    private static readonly Regex BranchRx = new(@"^(?!/)(?!.*\.\.)(?!.*//)(?!.*\.lock(/|$))[A-Za-z0-9._/-]{1,100}(?<![/.])$", RegexOptions.Compiled);
    private static readonly ConcurrentDictionary<string, object> GitLocks = new();

    private GitHubClient GhClient(out GitHubConfig cfg)
    {
        var raw = Setting("github.config");
        cfg = GitHubConfig.From(raw == null ? null : J.O(raw)) ?? throw new DomainException("github_not_configured", "The GitHub connector is not configured", 503);
        if (cfg.AppId == "" || cfg.InstallationId == "") throw new DomainException("github_not_configured", "The GitHub connector is not configured", 503);
        return new GitHubClient(cfg, Secrets, Clock, HttpHandlerFactory);
    }

    private List<JsonObject> GhSelection() => J.O(Setting("github.repos"))["repos"] is JsonArray a ? a.OfType<JsonObject>().ToList() : [];

    private static string? GhTargetOrg(Platform p, JsonObject a)
        => J.Opt(a, "repo") is string r ? p.GhSelection().FirstOrDefault(s => s["full_name"]!.ToString() == r)?["organization_id"]?.ToString() : J.Opt(a, "organization_id");

    private JsonObject GhSel(string repo)
    {
        if (!RepoRx.IsMatch(repo)) throw new DomainException("invalid_argument", "repo must be 'owner/name'");
        return GhSelection().FirstOrDefault(s => s["full_name"]!.ToString() == repo)
            ?? throw new DomainException("repo_not_selected", $"'{repo}' was not selected by the owner for this connector", 403);
    }

    private static void GhBranchOk(string branch)
    {
        if (!BranchRx.IsMatch(branch) || branch.StartsWith('-')) throw new DomainException("invalid_argument", "Invalid branch name");
    }

    private static bool GhBranchAllowed(JsonObject sel, string branch)
        => (sel["allowed_branches"] as JsonArray ?? []).Select(n => n!.ToString()).Any(p => Regex.IsMatch(branch, "^" + Regex.Escape(p).Replace("\\*", ".*") + "$"));

    /// <summary>Dangerous actions need a grant naming exactly that action; wildcards such as "github.*" or "*" do not satisfy it.</summary>
    private void GhRequireExact(Ctx x, string action, string? org)
    {
        if (x.Actor.IsOwner) return;
        var now = Ids.Ts(Clock.Now);
        var ok = Db.Rows(x.C, null, "SELECT id, scope, requires_approval FROM grants WHERE subject_id=$s AND action=$a AND revoked_at IS NULL", ("$s", x.Actor.PrincipalId), ("$a", action))
            .Any(r => (long)r["requires_approval"]! == 0 && Authz.ScopeCovers(x.C, null, (string)r["scope"]!, org) && Authz.GrantValid(x.C, null, (string)r["id"]!, now));
        if (!ok) throw new DomainException("forbidden", $"'{action}' needs a grant naming exactly that action, without approval (wildcards do not cover it)", 403);
    }

    private static string GhRepoDir(Platform p, string full) => Path.Combine(p.Options.DataDir, "github", "repos", Ids.Sha256(full)[..20]);

    private (string url, string def) GhRepoInfo(GitHubClient gh, GitHubConfig cfg, InstallationToken t, string full)
    {
        var info = gh.Api(t, HttpMethod.Get, $"repos/{full}") as JsonObject ?? throw new DomainException("github_error", "Empty repository answer", 502);
        var url = info["clone_url"]?.ToString() ?? "";
        var okRemote = (cfg.AllowLocalRemotes && Path.IsPathRooted(url)) ||
            (Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == "https" && u.Host.Equals(cfg.GitHost, StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(u.UserInfo));
        if (!okRemote) throw new DomainException("github_error", "Repository clone address is not on the configured git host", 502);
        return (url, info["default_branch"]?.ToString() ?? "main");
    }

    private (string work, string home) GhSync(string full, string url, InstallationToken t)
    {
        var work = GhRepoDir(this, full); var home = Path.Combine(Options.DataDir, "github", "home");
        Directory.CreateDirectory(work); Directory.CreateDirectory(home);
        void Run(params string[] args)
        {
            var r = GitHubClient.Git(work, home, t, url, args);
            if (r.Exit != 0) throw new DomainException("git_failed", $"git {args[0]} failed: {Truncate(r.Err, 400)}", 502);
        }
        if (!Directory.Exists(Path.Combine(work, ".git"))) Run("init", "-q");
        GitHubClient.Git(work, home, t, url, "remote", "remove", "origin");
        Run("remote", "add", "origin", url);
        Run("fetch", "-q", "--prune", "origin", "+refs/heads/*:refs/remotes/origin/*");
        return (work, home);
    }

    private static int GhCopyTree(string from, string to, ref long budget)
    {
        var n = 0; Directory.CreateDirectory(to);
        foreach (var e in new DirectoryInfo(from).EnumerateFileSystemInfos())
        {
            if (e.Name == ".git" || e.LinkTarget != null) continue; // never copy git metadata; never follow links
            var dest = Path.Combine(to, e.Name);
            if (e is DirectoryInfo d) n += GhCopyTree(d.FullName, dest, ref budget);
            else if (e is FileInfo f)
            {
                budget -= f.Length; if (budget < 0 || n > 5000) throw new DomainException("quota", "Too many or too large files for one GitHub operation", 507);
                f.CopyTo(dest, true); n++;
            }
        }
        return n;
    }

    private void RegisterGitHub()
    {
        var repo = Sch.Str("owner/name", 201);
        Add(new("github.configure", "Configure the GitHub App connector (owner). The App private key is stored with secrets.set under key_secret; it is never returned.",
            Sch.Obj(["app_id", "installation_id"], ("app_id", Sch.Str(max: 40)), ("installation_id", Sch.Str(max: 40)), ("key_secret", Sch.Str("Secret name holding the PEM key", 64)),
                ("api_url", Sch.Str("Default https://api.github.com", 300)), ("git_host", Sch.Str("Default github.com", 100)), ("allow_local_remotes", Sch.Bool("Test only"))),
            Mode.Mutate, Auth.Owner, (x, a) =>
            {
                var cfg = new JsonObject { ["app_id"] = J.Req(a, "app_id"), ["installation_id"] = J.Req(a, "installation_id"), ["key_secret"] = J.Opt(a, "key_secret") ?? "github-app-key",
                    ["api_url"] = J.Opt(a, "api_url") ?? "https://api.github.com", ["git_host"] = J.Opt(a, "git_host") ?? "github.com", ["allow_local_remotes"] = J.Bool(a, "allow_local_remotes") };
                if (!Uri.TryCreate(cfg["api_url"]!.ToString(), UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")) throw new DomainException("invalid_argument", "api_url must be http(s)");
                SetSetting(x.C, x.Tx!, "github.config", J.S(cfg));
                return new JsonObject { ["configured"] = true, ["key_secret_set"] = Secrets.Get(cfg["key_secret"]!.ToString()) != null };
            }, AgentTool: false));

        Add(new("github.repos.available", "Owner: repositories the GitHub App installation can reach (choose from these with github.repos.select).",
            Sch.Obj([]), Mode.External, Auth.Owner, (x, a) =>
            {
                var gh = GhClient(out _);
                var t = gh.Mint(null, ("metadata", "read"));
                var r = gh.Api(t, HttpMethod.Get, "installation/repositories?per_page=100") as JsonObject;
                return new JsonArray((r?["repositories"] as JsonArray ?? []).Select(n => (JsonNode)new JsonObject { ["full_name"] = n!["full_name"]?.ToString(), ["private"] = n["private"]?.DeepClone(), ["default_branch"] = n["default_branch"]?.ToString() }).ToArray());
            }, AgentTool: false));

        Add(new("github.repos.select", "Owner: allow a repository for agents, in an organization scope, with the branch patterns agents may push to. Nothing is reachable until selected.",
            Sch.Obj(["repo", "allowed_branches"], ("repo", repo), ("organization_id", Sch.Str()), ("allowed_branches", Sch.Arr(Sch.Str(max: 100), "Exact names or patterns with '*', e.g. 'agent/*'"))),
            Mode.External, Auth.Owner, (x, a) =>
            {
                var full = J.Req(a, "repo");
                if (!RepoRx.IsMatch(full)) throw new DomainException("invalid_argument", "repo must be 'owner/name'");
                var pats = ((JsonArray)a["allowed_branches"]!).Select(n => n!.ToString()).ToList();
                foreach (var pt in pats) if (pt == "" || !Regex.IsMatch(pt, @"^[A-Za-z0-9._/*-]{1,100}$")) throw new DomainException("invalid_argument", "Invalid branch pattern");
                var org = J.Opt(a, "organization_id");
                if (org != null) Must(x.C, null, "organizations", org);
                var gh = GhClient(out var cfg);
                var t = gh.Mint([full.Split('/')[1]], ("metadata", "read"));
                string def;
                try { def = GhRepoInfo(gh, cfg, t, full).def; }
                catch (DomainException ex) when (ex.Status == 404) { throw new DomainException("repo_not_accessible", "The App installation cannot reach this repository", 404); }
                Db.Write((c, tx) =>
                {
                    var list = J.O(Db.Scalar(c, tx, "SELECT value FROM settings WHERE key='github.repos'") as string)["repos"] is JsonArray ar ? ar.OfType<JsonObject>().Where(s => s["full_name"]!.ToString() != full).ToList() : [];
                    list.Add(new JsonObject { ["full_name"] = full, ["organization_id"] = org, ["allowed_branches"] = new JsonArray(pats.Select(p => (JsonNode)p).ToArray()), ["default_branch"] = def, ["selected_at"] = Ids.Ts(Clock.Now) });
                    SetSetting(c, tx, "github.repos", J.S(new JsonObject { ["repos"] = new JsonArray(list.Select(s => (JsonNode)s.DeepClone()).ToArray()) }));
                    return 0;
                });
                return new JsonObject { ["repo"] = full, ["default_branch"] = def, ["allowed_branches"] = a["allowed_branches"]!.DeepClone() };
            }, AgentTool: false));

        Add(new("github.repos.unselect", "Owner: remove a repository from the agents' reach.", Sch.Obj(["repo"], ("repo", repo)), Mode.Mutate, Auth.Owner, (x, a) =>
        {
            var full = J.Req(a, "repo");
            var list = GhSelection().Where(s => s["full_name"]!.ToString() != full).ToList();
            SetSetting(x.C, x.Tx!, "github.repos", J.S(new JsonObject { ["repos"] = new JsonArray(list.Select(s => (JsonNode)s.DeepClone()).ToArray()) }));
            return new JsonObject { ["repo"] = full, ["unselected"] = true };
        }, AgentTool: false));

        Add(new("github.repos.list", "List the GitHub repositories the owner made available to you (with the branches you may push to).",
            Sch.Obj([], ("organization_id", Sch.Str())), Mode.Query, Auth.Grant, (x, a) =>
                new JsonArray(GhSelection().Where(s => x.Actor.IsOwner || x.Allowed("github.repos.list", s["organization_id"]?.ToString()))
                    .Select(s => (JsonNode)new JsonObject { ["repo"] = s["full_name"]!.ToString(), ["default_branch"] = s["default_branch"]?.ToString(), ["allowed_branches"] = s["allowed_branches"]?.DeepClone(), ["organization_id"] = s["organization_id"]?.ToString() }).ToArray()),
            (c, tx, a) => J.Opt(a, "organization_id")));

        Add(new("github.clone", "Fetch a selected repository on the server and place its files (no .git, no credentials) in your workspace directory. Does not need network in the sandbox.",
            Sch.Obj(["repo"], ("repo", repo), ("branch", Sch.Str(max: 100)), ("dir", Sch.Str("Workspace directory; default: repository name", 300)), ("workspace", Sch.Str(max: 200))),
            Mode.External, Auth.Grant, (x, a) =>
            {
                var full = J.Req(a, "repo"); var sel = GhSel(full);
                var gh = GhClient(out var cfg);
                var t = gh.Mint([full.Split('/')[1]], ("contents", "read"));
                var (url, def) = GhRepoInfo(gh, cfg, t, full);
                var branch = J.Opt(a, "branch") ?? def; GhBranchOk(branch);
                var (id, wdir) = Workspace(x.C, x.Actor, J.Opt(a, "workspace"));
                var target = PathGuard.Resolve(wdir, J.Opt(a, "dir") ?? full.Split('/')[1]);
                if (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any()) throw new DomainException("target_not_empty", "Target directory is not empty", 409);
                lock (GitLocks.GetOrAdd(full, _ => new object()))
                {
                    var (work, home) = GhSync(full, url, t);
                    var co = GitHubClient.Git(work, home, null, url, "checkout", "-q", "-f", "--detach", "origin/" + branch);
                    if (co.Exit != 0) throw new DomainException("branch_not_found", $"Branch '{branch}' not found", 404);
                    var sha = GitHubClient.Git(work, home, null, url, "rev-parse", "HEAD").Out.Trim();
                    long budget = 200L << 20;
                    var n = GhCopyTree(work, target, ref budget);
                    return new JsonObject { ["workspace"] = id, ["dir"] = PathGuard.Relative(J.Opt(a, "dir") ?? full.Split('/')[1]), ["repo"] = full, ["branch"] = branch, ["commit"] = sha, ["files"] = n, ["allowed_branches"] = sel["allowed_branches"]!.DeepClone() };
                }
            }, (c, tx, a) => GhTargetOrg(this, a)));

        Add(new("github.push", "Commit the files of a workspace directory and push them (server side, never force) to a branch the owner authorized. Default or protected branches also need the separate grant github.push.protected.",
            Sch.Obj(["repo", "branch", "message"], ("repo", repo), ("branch", Sch.Str(max: 100)), ("message", Sch.Str(max: 2000)), ("dir", Sch.Str(max: 300)), ("base", Sch.Str("Branch to start from when 'branch' is new; default: repository default", 100)), ("workspace", Sch.Str(max: 200))),
            Mode.External, Auth.Grant, (x, a) =>
            {
                var full = J.Req(a, "repo"); var sel = GhSel(full);
                var branch = J.Req(a, "branch"); GhBranchOk(branch);
                if (!GhBranchAllowed(sel, branch)) throw new DomainException("branch_not_authorized", $"Branch '{branch}' is not among the branches the owner authorized for {full}", 403);
                var gh = GhClient(out var cfg);
                var t = gh.Mint([full.Split('/')[1]], ("contents", "write"));
                var (url, def) = GhRepoInfo(gh, cfg, t, full);
                var isProtected = false;
                try { isProtected = (gh.Api(t, HttpMethod.Get, $"repos/{full}/branches/{Uri.EscapeDataString(branch).Replace("%2F", "/")}") as JsonObject)?["protected"]?.GetValue<bool>() == true; }
                catch (DomainException ex) when (ex.Status == 404) { }
                if (branch == def || isProtected) GhRequireExact(x, "github.push.protected", sel["organization_id"]?.ToString());
                var baseBranch = J.Opt(a, "base") ?? def; GhBranchOk(baseBranch);
                var (_, wdir) = Workspace(x.C, x.Actor, J.Opt(a, "workspace"));
                var src = PathGuard.Resolve(wdir, J.Opt(a, "dir") ?? full.Split('/')[1]);
                if (!Directory.Exists(src)) throw new DomainException("not_found", "Workspace directory not found", 404);
                var who = Db.Scalar(x.C, null, "SELECT name FROM principals WHERE id=$i", ("$i", x.Actor.PrincipalId)) as string ?? "agent";
                lock (GitLocks.GetOrAdd(full, _ => new object()))
                {
                    var (work, home) = GhSync(full, url, t);
                    string G(InstallationToken? tk, params string[] args)
                    {
                        var r = GitHubClient.Git(work, home, tk, url, args);
                        if (r.Exit != 0) throw new DomainException(args[0] == "push" ? "git_push_failed" : "git_failed", $"git {args[0]} failed: {Truncate(r.Err, 400)}", 502);
                        return r.Out;
                    }
                    var exists = GitHubClient.Git(work, home, null, url, "rev-parse", "--verify", "-q", "refs/remotes/origin/" + branch).Exit == 0;
                    var from = exists ? branch : baseBranch;
                    if (GitHubClient.Git(work, home, null, url, "rev-parse", "--verify", "-q", "refs/remotes/origin/" + from).Exit != 0) throw new DomainException("branch_not_found", $"Branch '{from}' not found", 404);
                    G(null, "checkout", "-q", "-f", "-B", "inst-work", "origin/" + from);
                    G(null, "clean", "-fdxq");
                    foreach (var e in new DirectoryInfo(work).EnumerateFileSystemInfos().Where(e => e.Name != ".git").ToList()) { if (e is DirectoryInfo d) d.Delete(true); else e.Delete(); }
                    long budget = 200L << 20; GhCopyTree(src, work, ref budget);
                    G(null, "add", "-A");
                    if (GitHubClient.Git(work, home, null, url, "diff", "--cached", "--quiet").Exit == 0)
                        return new JsonObject { ["pushed"] = false, ["reason"] = "no_changes", ["repo"] = full, ["branch"] = branch };
                    G(null, "-c", "user.name=" + who.Replace("\n", " "), "-c", $"user.email={x.Actor.PrincipalId}@institution.invalid", "commit", "-q", "-m", J.Req(a, "message"));
                    var sha = G(null, "rev-parse", "HEAD").Trim();
                    G(t, "push", "origin", "HEAD:refs/heads/" + branch); // never --force
                    return new JsonObject { ["pushed"] = true, ["repo"] = full, ["branch"] = branch, ["commit"] = sha, ["created_branch"] = !exists };
                }
            }, (c, tx, a) => GhTargetOrg(this, a)));

        Add(new("github.pr.create", "Open a pull request from a branch the owner authorized. Merging is not available.",
            Sch.Obj(["repo", "head", "title"], ("repo", repo), ("head", Sch.Str(max: 100)), ("base", Sch.Str(max: 100)), ("title", Sch.Str(max: 300)), ("body", Sch.Str(max: 20000))),
            Mode.External, Auth.Grant, (x, a) =>
            {
                var full = J.Req(a, "repo"); var sel = GhSel(full);
                var head = J.Req(a, "head"); GhBranchOk(head);
                if (!GhBranchAllowed(sel, head)) throw new DomainException("branch_not_authorized", $"Branch '{head}' is not among the branches the owner authorized for {full}", 403);
                var gh = GhClient(out var cfg);
                var t = gh.Mint([full.Split('/')[1]], ("pull_requests", "write"), ("contents", "read"));
                var baseB = J.Opt(a, "base") ?? GhRepoInfo(gh, cfg, t, full).def; GhBranchOk(baseB);
                if (baseB == head) throw new DomainException("invalid_argument", "head and base are the same branch");
                var r = gh.Api(t, HttpMethod.Post, $"repos/{full}/pulls", new JsonObject { ["title"] = J.Req(a, "title"), ["head"] = head, ["base"] = baseB, ["body"] = J.Opt(a, "body") ?? "" }) as JsonObject;
                return new JsonObject { ["repo"] = full, ["number"] = r?["number"]?.DeepClone(), ["url"] = r?["html_url"]?.ToString(), ["head"] = head, ["base"] = baseB };
            }, (c, tx, a) => GhTargetOrg(this, a)));

        Add(new("github.checks.read", "Read the check runs (CI results) of a branch or commit of a selected repository.",
            Sch.Obj(["repo", "ref"], ("repo", repo), ("ref", Sch.Str("Branch or commit", 100))), Mode.External, Auth.Grant, (x, a) =>
            {
                var full = J.Req(a, "repo"); GhSel(full);
                var rf = J.Req(a, "ref"); GhBranchOk(rf);
                var gh = GhClient(out _);
                var t = gh.Mint([full.Split('/')[1]], ("checks", "read"));
                var r = gh.Api(t, HttpMethod.Get, $"repos/{full}/commits/{Uri.EscapeDataString(rf).Replace("%2F", "/")}/check-runs?per_page=50") as JsonObject;
                var runs = (r?["check_runs"] as JsonArray ?? []).Select(n => (JsonNode)new JsonObject { ["name"] = Truncate(n!["name"]?.ToString() ?? "", 200), ["status"] = n["status"]?.ToString(), ["conclusion"] = n["conclusion"]?.ToString(), ["url"] = n["html_url"]?.ToString() }).ToArray();
                var done = runs.All(n => n["status"]?.ToString() == "completed");
                var green = done && runs.All(n => n["conclusion"]?.ToString() is "success" or "neutral" or "skipped");
                return new JsonObject { ["repo"] = full, ["ref"] = rf, ["total"] = runs.Length, ["all_completed"] = done, ["all_green"] = runs.Length > 0 && green, ["runs"] = new JsonArray(runs) };
            }, (c, tx, a) => GhTargetOrg(this, a)));

        Add(new("github.repo.create", "Create a repository in an organization the App is installed on. Needs its own grant naming exactly this action (administration permission); the new repository is not reachable until the owner selects it.",
            Sch.Obj(["owner", "name"], ("owner", Sch.Str("Organization login", 100)), ("name", Sch.Str(max: 100)), ("private", Sch.Bool()), ("description", Sch.Str(max: 350)), ("organization_id", Sch.Str())),
            Mode.External, Auth.Grant, (x, a) =>
            {
                GhRequireExact(x, "github.repo.create", J.Opt(a, "organization_id"));
                var owner = J.Req(a, "owner"); var name = J.Req(a, "name");
                if (!RepoRx.IsMatch(owner + "/" + name)) throw new DomainException("invalid_argument", "Invalid owner or name");
                var gh = GhClient(out _);
                var t = gh.Mint(null, ("administration", "write"));
                var r = gh.Api(t, HttpMethod.Post, $"orgs/{owner}/repos", new JsonObject { ["name"] = name, ["private"] = a["private"] is JsonValue ? J.Bool(a, "private", true) : true, ["description"] = J.Opt(a, "description") ?? "" }) as JsonObject;
                return new JsonObject { ["repo"] = r?["full_name"]?.ToString(), ["url"] = r?["html_url"]?.ToString(), ["selected"] = false, ["next"] = "The owner must select it with github.repos.select before agents can use it." };
            }, (c, tx, a) => J.Opt(a, "organization_id")));
    }
}
