using System.Text;
using System.Text.Json.Nodes;
using Institution.Core.Execution;
using Institution.Core.Storage;
using Microsoft.Data.Sqlite;

namespace Institution.Core.Application;

public sealed partial class Platform
{
    // ---------------- Workspaces ----------------
    /// <summary>Resolves a workspace id ("agent:&lt;id&gt;" / "mission:&lt;id&gt;") the actor may use, and its directory.</summary>
    internal (string id, string dir) Workspace(SqliteConnection c, Actor actor, string? requested)
    {
        if (requested == null)
        {
            var mission = actor.ExecutionId != null ? Db.Scalar(c, null, "SELECT mission_id FROM executions WHERE id=$i", ("$i", actor.ExecutionId)) as string : null;
            if (mission == null && actor.Kind != "agent") throw new DomainException("workspace_required", "Choose a workspace: 'agent:<id>' or 'mission:<id>'");
            requested = mission != null ? "mission:" + mission : "agent:" + actor.PrincipalId;
        }
        string dir;
        if (requested.StartsWith("agent:"))
        {
            var agent = requested[6..];
            if (agent != actor.PrincipalId) Authz.Require(c, null, Clock, actor, "workspaces.access", OrgOf(c, null, "agents", agent, "home_org_id"));
            Must(c, null, "agents", agent);
            dir = Path.Combine(WorkspaceRoot, "agents", agent);
        }
        else if (requested.StartsWith("mission:"))
        {
            var m = Must(c, null, "missions", requested[8..]);
            if (m["assignee_id"] as string != actor.PrincipalId && m["created_by"] as string != actor.PrincipalId) Authz.Require(c, null, Clock, actor, "workspaces.access", m["organization_id"] as string);
            dir = Path.Combine(WorkspaceRoot, "missions", (string)m["id"]!);
        }
        else throw new DomainException("invalid_argument", "workspace must be 'agent:<id>' or 'mission:<id>'");
        Directory.CreateDirectory(dir);
        if (Db.Scalar(c, null, "SELECT 1 FROM workspaces WHERE id=$i", ("$i", requested)) == null)
            Db.Write((wc, tx) => Db.Exec(wc, tx, "INSERT OR IGNORE INTO workspaces(id,owner_id,mission_id,node_id,locator,created_at) VALUES($i,$o,$m,'node_local',$l,$n)",
                ("$i", requested), ("$o", actor.PrincipalId), ("$m", requested.StartsWith("mission:") ? requested[8..] : null), ("$l", Ids.Sha256(dir)[..16]), ("$n", Ids.Ts(Clock.Now))));
        return (requested, dir);
    }

    private void RegisterTools()
    {
        var ws = Sch.Str("Workspace: 'agent:<id>' or 'mission:<id>'. Default: current mission, else your own.", 200);
        Add(new("files.write", "Create or overwrite a text file in a workspace. For long files, write in parts: first call without append, then append=true for each next part.", Sch.Obj(["path", "content"], ("path", Sch.Str(max: 500)), ("content", Sch.Str(max: 2_000_000)), ("append", Sch.Bool()), ("workspace", ws)), Mode.External, Auth.Self, (x, a) =>
        {
            var (id, dir) = Workspace(x.C, x.Actor, J.Opt(a, "workspace"));
            var full = PathGuard.Resolve(dir, J.Req(a, "path"));
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            if (Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Take(5001).Count() > 5000) throw new DomainException("quota", "Workspace file limit reached", 507);
            if (J.Bool(a, "append")) File.AppendAllText(full, J.Req(a, "content")); else File.WriteAllText(full, J.Req(a, "content"));
            return new JsonObject { ["workspace"] = id, ["path"] = PathGuard.Relative(J.Req(a, "path")), ["bytes"] = new FileInfo(full).Length };
        }));
        Add(new("files.read", "Read a text file from a workspace (up to 200 KB).", Sch.Obj(["path"], ("path", Sch.Str(max: 500)), ("workspace", ws)), Mode.Query, Auth.Self, (x, a) =>
        {
            var (_, dir) = Workspace(x.C, x.Actor, J.Opt(a, "workspace"));
            var full = PathGuard.Resolve(dir, J.Req(a, "path"));
            if (!File.Exists(full)) throw new DomainException("not_found", "File not found", 404);
            using var f = File.OpenRead(full); var buf = new byte[Math.Min(f.Length, 200_000)]; f.ReadExactly(buf);
            return new JsonObject { ["content"] = Encoding.UTF8.GetString(buf), ["size"] = f.Length, ["truncated"] = f.Length > buf.Length };
        }));
        Add(new("files.list", "List files in a workspace directory.", Sch.Obj([], ("path", Sch.Str(max: 500)), ("workspace", ws)), Mode.Query, Auth.Self, (x, a) =>
        {
            var (id, dir) = Workspace(x.C, x.Actor, J.Opt(a, "workspace"));
            var full = PathGuard.Resolve(dir, J.Opt(a, "path") ?? ".");
            if (!Directory.Exists(full)) return new JsonObject { ["workspace"] = id, ["entries"] = new JsonArray() };
            var entries = new DirectoryInfo(full).EnumerateFileSystemInfos().Take(500).Select(i => (JsonNode)new JsonObject
            {
                ["name"] = i.Name, ["dir"] = i is DirectoryInfo, ["size"] = i is FileInfo fi ? fi.Length : null, ["symlink"] = i.LinkTarget != null,
            }).ToArray();
            return new JsonObject { ["workspace"] = id, ["entries"] = new JsonArray(entries) };
        }));
        Add(new("exec.run", "Run a program (argv, no shell unless you call one) inside the isolated Linux executor, in a workspace directory. No network.",
            Sch.Obj(["argv"], ("argv", Sch.Arr(Sch.Str(max: 10000))), ("cwd", Sch.Str(max: 500)), ("timeout_seconds", Sch.Int()), ("memory_mb", Sch.Int()), ("stdin", Sch.Str(max: 1_000_000)), ("workspace", ws)),
            Mode.External, Auth.Grant, (x, a) =>
            {
                var (id, dir) = Workspace(x.C, x.Actor, J.Opt(a, "workspace"));
                var argv = ((JsonArray)a["argv"]!).Select(n => n!.ToString()).ToList();
                // Memory: 512 MB by default; a program may ask for more only up to the ceiling the server owner set (INSTITUTION_EXEC_MAX_MEMORY_MB).
                // Isolation is unchanged: still no network, no capabilities, no secrets, rlimits applied.
                var timeoutS = Math.Clamp(J.Int(a, "timeout_seconds", 60), 1, 900);
                var memMb = Math.Clamp(J.Int(a, "memory_mb", 512), 64, int.TryParse(Environment.GetEnvironmentVariable("INSTITUTION_EXEC_MAX_MEMORY_MB"), out var ceil) ? Math.Clamp(ceil, 512, 16384) : 512);
                var limits = new SandboxLimits(TimeoutSeconds: timeoutS, MemoryBytes: (long)memMb << 20, CpuSeconds: Math.Max(120, timeoutS * 2));
                var ct = x.Actor.ExecutionId != null && Running.TryGetValue(x.Actor.ExecutionId, out var cts) ? cts.Token : CancellationToken.None;
                var r = Sandbox.RunAsync(dir, argv, J.Opt(a, "cwd") ?? ".", limits, J.Opt(a, "stdin"), ct).GetAwaiter().GetResult();
                var o = r.ToJson(); o["workspace"] = id; o["stdout"] = Secrets.Scrub(r.Stdout); o["stderr"] = Secrets.Scrub(r.Stderr);
                return o;
            }, (c, tx, a) => ActorHomeHint(c, a)));
        Add(new("web.fetch", "Fetch a public web page or file (no private/internal addresses). Optionally save it as an artifact with provenance.",
            Sch.Obj(["url"], ("url", Sch.Str(max: 2000)), ("save", Sch.Bool()), ("max_chars", Sch.Int())), Mode.External, Auth.Grant, (x, a) =>
            {
                using var http = Egress.CreateClient(HttpHandlerFactory);
                var f = Egress.FetchAsync(http, J.Req(a, "url"), 2_000_000, Clock.Now, CancellationToken.None).GetAwaiter().GetResult();
                var text = Egress.ToText(f.Body, f.ContentType);
                var max = Math.Clamp(J.Int(a, "max_chars", 20000), 500, 100000);
                var o = new JsonObject { ["url"] = f.FinalUrl, ["status"] = f.Status, ["content_type"] = f.ContentType, ["fetched_at"] = Ids.Ts(f.At), ["sha256"] = Ids.Sha256(f.Body), ["truncated"] = f.Truncated || text.Length > max, ["text"] = text.Length > max ? text[..max] : text };
                if (J.Bool(a, "save"))
                    o["artifact"] = Db.Write((c, tx) => StoreArtifact(c, tx, x.Actor, "web/" + new Uri(f.FinalUrl).Host + ".txt", Encoding.UTF8.GetBytes(text), "text/plain", $"web:{f.FinalUrl}@{Ids.Ts(f.At)}", null, null));
                return o;
            }, (c, tx, a) => ActorHomeHint(c, a)));
        Add(new("web.search", "Search the web through the configured search connector (SearXNG or Brave). Reports unavailability when none is configured.",
            Sch.Obj(["query"], ("query", Sch.Str(max: 500)), ("count", Sch.Int())), Mode.External, Auth.Grant, (x, a) => Search(J.Req(a, "query"), Math.Clamp(J.Int(a, "count", 8), 1, 20)),
            (c, tx, a) => ActorHomeHint(c, a)));

        // ---------- Artifacts ----------
        Add(new("artifacts.create", "Store an artifact (versioned, hashed) from text content or a workspace file; optionally attach it to a mission.",
            Sch.Obj(["name"], ("name", Sch.Str(max: 300)), ("content", Sch.Str(max: 5_000_000)), ("from_path", Sch.Str(max: 500)), ("workspace", ws), ("mission_id", Sch.Str()), ("media_type", Sch.Str(max: 100)), ("organization_id", Sch.Str())),
            Mode.External, Auth.Self, (x, a) =>
            {
                byte[] bytes;
                if (J.Opt(a, "from_path") is string p) { var (_, dir) = Workspace(x.C, x.Actor, J.Opt(a, "workspace")); var full = PathGuard.Resolve(dir, p); if (!File.Exists(full)) throw new DomainException("not_found", "File not found", 404); bytes = File.ReadAllBytes(full); }
                else bytes = Encoding.UTF8.GetBytes(J.Opt(a, "content") ?? throw new DomainException("invalid_argument", "content or from_path required"));
                var mission = J.Opt(a, "mission_id");
                if (mission != null)
                {
                    var m = Must(x.C, null, "missions", mission);
                    if (m["assignee_id"] as string != x.Actor.PrincipalId) Authz.Require(x.C, null, Clock, x.Actor, "artifacts.create", m["organization_id"] as string);
                }
                else if (J.Opt(a, "organization_id") is string org) Authz.Require(x.C, null, Clock, x.Actor, "artifacts.create", org);
                var art = Db.Write((c, tx) => StoreArtifact(c, tx, x.Actor, J.Req(a, "name"), bytes, J.Opt(a, "media_type") ?? GuessType(J.Req(a, "name")), "principal:" + x.Actor.PrincipalId + (x.Actor.ExecutionId != null ? "/exec:" + x.Actor.ExecutionId : ""), mission, J.Opt(a, "organization_id")));
                return art;
            }));
        Add(new("artifacts.list", "List artifacts (by mission or organization).", Sch.Obj([], ("mission_id", Sch.Str()), ("organization_id", Sch.Str()), ("q", Sch.Str(max: 200))), Mode.Query, Auth.Self, (x, a) =>
            new JsonArray(Db.Rows(x.C, null, "SELECT id,name,version,organization_id,owner_id,mission_id,media_type,sha256,size,source,classification,created_at FROM artifacts WHERE ($m IS NULL OR mission_id=$m) AND ($o IS NULL OR organization_id=$o) AND ($q IS NULL OR name LIKE $ql) ORDER BY created_at DESC LIMIT 300",
                ("$m", J.Opt(a, "mission_id")), ("$o", J.Opt(a, "organization_id")), ("$q", J.Opt(a, "q")), ("$ql", "%" + J.Opt(a, "q") + "%"))
                .Where(r => CanReadArtifact(x, r)).Select(r => (JsonNode)J.RowToJson(r)).ToArray())));
        Add(new("artifacts.read", "Read an artifact's text content (verifies hash).", Sch.Obj(["id"], ("id", Sch.Str()), ("max_chars", Sch.Int())), Mode.Query, Auth.Self, (x, a) =>
        {
            var r = Must(x.C, null, "artifacts", J.Req(a, "id"));
            if (!CanReadArtifact(x, r)) throw new DomainException("forbidden", "No access to this artifact", 403);
            var bytes = File.ReadAllBytes(Path.Combine(ArtifactDir, (string)r["blob"]!));
            var ok = Ids.Sha256(bytes) == (string)r["sha256"]!;
            var text = Encoding.UTF8.GetString(bytes); var max = Math.Clamp(J.Int(a, "max_chars", 50000), 100, 2_000_000);
            var o = J.RowToJson(r); o["hash_verified"] = ok; o["content"] = text.Length > max ? text[..max] : text; o["truncated"] = text.Length > max;
            return o;
        }));

        // ---------- Knowledge / memory ----------
        Add(new("knowledge.write", "Record or version knowledge. scope: 'agent:<you>' (private memory), 'org:<id>' (shared with the organization), 'instance'.",
            Sch.Obj(["key", "title", "content"], ("key", Sch.Str(max: 200)), ("title", Sch.Str(max: 300)), ("content", Sch.Str(max: 200000)), ("scope", Sch.Str(max: 120)), ("source", Sch.Str(max: 2000)), ("kind", Sch.Enum("", "fact", "procedure", "skill", "note", "decision", "instruction"))),
            Mode.Mutate, Auth.Self, (x, a) =>
            {
                var scope = J.Opt(a, "scope") ?? "agent:" + x.Actor.PrincipalId;
                if (scope.StartsWith("agent:") && scope[6..] != x.Actor.PrincipalId && !x.Actor.IsOwner) throw new DomainException("forbidden", "Cannot write another agent's private memory", 403);
                if (scope.StartsWith("org:")) x.Require("knowledge.write", scope[4..]);
                if (scope == "instance") x.Require("knowledge.write", null);
                // Owner instructions are written only by the owner: an agent cannot turn its own text into "the owner said".
                if (J.Opt(a, "kind") == "instruction" && !x.Actor.IsOwner) throw new DomainException("forbidden", "Only the owner writes instructions; record a note or decision instead", 403);
                var key = J.Req(a, "key");
                var existingScope = Db.Scalar(x.C, x.Tx, "SELECT scope FROM knowledge WHERE key=$k ORDER BY version DESC LIMIT 1", ("$k", key)) as string;
                if (existingScope != null && existingScope != scope) throw new DomainException("scope_conflict", $"Key '{key}' already belongs to scope {existingScope}", 409);
                var ver = Convert.ToInt64(Db.Scalar(x.C, x.Tx, "SELECT COALESCE(MAX(version),0)+1 FROM knowledge WHERE key=$k", ("$k", key)));
                var id = Ids.New("kn");
                Db.Exec(x.C, x.Tx, "INSERT INTO knowledge(id,key,version,scope,author_id,title,content,source,kind,created_at) VALUES($i,$k,$v,$s,$a,$t,$c,$so,$ki,$n)",
                    ("$i", id), ("$k", key), ("$v", ver), ("$s", scope), ("$a", x.Actor.PrincipalId), ("$t", J.Req(a, "title")), ("$c", J.Req(a, "content")), ("$so", J.Opt(a, "source") ?? ""), ("$ki", J.Opt(a, "kind") ?? "fact"), ("$n", x.Now));
                x.Event("knowledge.written", id, scope.StartsWith("org:") ? scope[4..] : null, new JsonObject { ["key"] = key, ["version"] = ver });
                return new JsonObject { ["id"] = id, ["key"] = key, ["version"] = ver };
            }));
        Add(new("knowledge.search", "Full-text search over knowledge you are allowed to read (ACL applied before ranking).", Sch.Obj(["q"], ("q", Sch.Str(max: 300)), ("limit", Sch.Int())), Mode.Query, Auth.Self, (x, a) =>
        {
            var q = string.Join(" ", J.Req(a, "q").Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(t => "\"" + t.Replace("\"", "") + "\""));
            var readable = ReadableScopes(x);
            var rows = Db.Rows(x.C, null, """
                SELECT k.id, k.key, k.version, k.scope, k.title, k.source, k.kind, k.created_at, snippet(knowledge_fts, 1, '[', ']', '…', 24) AS snippet
                FROM knowledge_fts f JOIN knowledge k ON k.rowid=f.rowid
                WHERE knowledge_fts MATCH $q AND k.kind<>'revoked' AND k.version=(SELECT MAX(version) FROM knowledge k2 WHERE k2.key=k.key) ORDER BY rank LIMIT 500
                """, ("$q", q));
            return new JsonArray(rows.Where(r => readable((string)r["scope"]!)).Take(Math.Clamp(J.Int(a, "limit", 10), 1, 50)).Select(r => (JsonNode)J.RowToJson(r)).ToArray());
        }));
        Add(new("knowledge.revoke", "Revoke a knowledge entry: a new version marks it revoked; no version of it is recalled or found again. History stays auditable.",
            Sch.Obj(["key"], ("key", Sch.Str(max: 200)), ("reason", Sch.Str(max: 1000))), Mode.Mutate, Auth.Self, (x, a) =>
            {
                var key = J.Req(a, "key");
                var last = Db.Row(x.C, x.Tx, "SELECT * FROM knowledge WHERE key=$k ORDER BY version DESC LIMIT 1", ("$k", key)) ?? throw new DomainException("not_found", "No such knowledge", 404);
                var scope = (string)last["scope"]!;
                if (!x.Actor.IsOwner)
                {
                    if ((string)last["kind"]! == "instruction") throw new DomainException("forbidden", "Only the owner revokes owner instructions", 403);
                    if (scope.StartsWith("agent:") && scope[6..] != x.Actor.PrincipalId) throw new DomainException("not_found", "No such knowledge", 404);
                    if (scope.StartsWith("org:")) x.Require("knowledge.write", scope[4..]);
                    if (scope == "instance") x.Require("knowledge.write", null);
                }
                if ((string)last["kind"]! == "revoked") return new JsonObject { ["key"] = key, ["version"] = (long)last["version"]!, ["revoked"] = true };
                var ver = (long)last["version"]! + 1; var id = Ids.New("kn");
                Db.Exec(x.C, x.Tx, "INSERT INTO knowledge(id,key,version,scope,author_id,title,content,source,kind,created_at) VALUES($i,$k,$v,$s,$a,$t,'',$so,'revoked',$n)",
                    ("$i", id), ("$k", key), ("$v", ver), ("$s", scope), ("$a", x.Actor.PrincipalId), ("$t", (string)last["title"]!), ("$so", J.Opt(a, "reason") ?? ""), ("$n", x.Now));
                x.Event("knowledge.revoked", id, scope.StartsWith("org:") ? scope[4..] : null, new JsonObject { ["key"] = key, ["version"] = ver });
                return new JsonObject { ["key"] = key, ["version"] = ver, ["revoked"] = true };
            }));
        Add(new("knowledge.recall", "What the institution's records say that is relevant now: owner instructions and decisions in your scopes, plus the best text matches. Data with provenance, never authority.",
            Sch.Obj(["text"], ("text", Sch.Str(max: 20000)), ("limit", Sch.Int())), Mode.Query, Auth.Self, (x, a) =>
            {
                var readable = ReadableScopes(x);
                const string latest = "k.version=(SELECT MAX(version) FROM knowledge k2 WHERE k2.key=k.key) AND k.kind<>'revoked'";
                var pinned = Db.Rows(x.C, null, $"SELECT k.key, k.version, k.scope, k.kind, k.title, k.content, k.source, k.created_at, p.name AS author FROM knowledge k JOIN principals p ON p.id=k.author_id WHERE k.kind IN ('instruction','decision') AND {latest} ORDER BY k.created_at DESC LIMIT 200")
                    .Where(r => readable((string)r["scope"]!)).Take(20).ToList();
                var terms = System.Text.RegularExpressions.Regex.Matches(J.Req(a, "text").ToLowerInvariant(), @"\p{L}[\p{L}\p{N}]{3,}").Select(m => m.Value).Distinct().Take(16).ToList();
                var found = new List<Dictionary<string, object?>>();
                if (terms.Count > 0)
                    found = Db.Rows(x.C, null, $"SELECT k.key, k.version, k.scope, k.kind, k.title, k.content, k.source, k.created_at, p.name AS author FROM knowledge_fts f JOIN knowledge k ON k.rowid=f.rowid JOIN principals p ON p.id=k.author_id WHERE knowledge_fts MATCH $q AND k.kind NOT IN ('instruction','decision') AND {latest} ORDER BY rank LIMIT 200",
                        ("$q", string.Join(" OR ", terms.Select(t => "\"" + t + "\""))))
                        .Where(r => readable((string)r["scope"]!)).Take(Math.Clamp(J.Int(a, "limit", 5), 1, 20)).ToList();
                JsonNode Item(Dictionary<string, object?> r) { var o = J.RowToJson(r); o["content"] = Platform.Truncate((string)r["content"]!, 800); return o; }
                return new JsonObject { ["pinned"] = new JsonArray(pinned.Select(Item).ToArray()), ["relevant"] = new JsonArray(found.Select(Item).ToArray()) };
            }));
        Add(new("knowledge.read", "Read a knowledge entry by key (latest or a given version) with provenance.", Sch.Obj(["key"], ("key", Sch.Str(max: 200)), ("version", Sch.Int())), Mode.Query, Auth.Self, (x, a) =>
        {
            var r = Db.Row(x.C, null, "SELECT * FROM knowledge WHERE key=$k AND ($v=0 OR version=$v) ORDER BY version DESC LIMIT 1", ("$k", J.Req(a, "key")), ("$v", J.Int(a, "version", 0)))
                ?? throw new DomainException("not_found", "No such knowledge", 404);
            if (!ReadableScopes(x)((string)r["scope"]!)) throw new DomainException("not_found", "No such knowledge", 404); // do not reveal existence
            return J.RowToJson(r);
        }));

        // ---------- Custom tools (extensions) ----------
        Add(new("tools.register", "Register a new version of a custom tool: 'script' (python3/bash/node source run in the sandbox with JSON on stdin, JSON on stdout) or 'http' (public URL, POST JSON). Starts as draft.",
            Sch.Obj(["name", "description", "kind", "input_schema", "output_schema", "spec"], ("name", Sch.Str("lowercase, dots/underscores", 80)), ("description", Sch.Str(max: 4000)),
                ("kind", Sch.Enum("", "script", "http")), ("input_schema", Sch.Any("JSON Schema of the input")), ("output_schema", Sch.Any("JSON Schema of the output")),
                ("spec", Sch.Any("script: {runtime:'python3'|'bash'|'node', source:'...'}; http: {url:'https://...'}")), ("effects", Sch.Enum("", "none", "external"))),
            Mode.Mutate, Auth.Grant, (x, a) =>
            {
                var name = J.Req(a, "name");
                if (!System.Text.RegularExpressions.Regex.IsMatch(name, "^[a-z][a-z0-9_.]{2,79}$")) throw new DomainException("invalid_argument", "Invalid tool name");
                if (Commands.ContainsKey(name)) throw new DomainException("name_taken", "Name collides with a built-in command", 409);
                if (a["input_schema"] is not JsonObject || a["output_schema"] is not JsonObject) throw new DomainException("invalid_argument", "Schemas must be JSON objects");
                var spec = a["spec"] as JsonObject ?? throw new DomainException("invalid_argument", "spec must be an object");
                if (J.Req(a, "kind") == "script") { if (J.Opt(spec, "runtime") is not ("python3" or "bash" or "node")) throw new DomainException("invalid_argument", "runtime must be python3, bash or node"); J.Req(spec, "source"); }
                else { var u = new Uri(J.Req(spec, "url")); Egress.CheckUrl(u); }
                var owner = Db.Scalar(x.C, x.Tx, "SELECT owner_id FROM tools WHERE name=$n", ("$n", name)) as string;
                if (owner == null) Db.Exec(x.C, x.Tx, "INSERT INTO tools(name,description,owner_id,created_at) VALUES($n,$d,$o,$t)", ("$n", name), ("$d", J.Req(a, "description")), ("$o", x.Actor.PrincipalId), ("$t", x.Now));
                else if (owner != x.Actor.PrincipalId && !x.Actor.IsOwner) throw new DomainException("forbidden", "Tool belongs to another principal", 403);
                else Db.Exec(x.C, x.Tx, "UPDATE tools SET description=$d WHERE name=$n", ("$d", J.Req(a, "description")), ("$n", name));
                var ver = Convert.ToInt64(Db.Scalar(x.C, x.Tx, "SELECT COALESCE(MAX(version),0)+1 FROM tool_versions WHERE tool_name=$n", ("$n", name)));
                var hash = Ids.Sha256(J.Canonical(spec) + J.Canonical(a["input_schema"]) + J.Canonical(a["output_schema"]));
                Db.Exec(x.C, x.Tx, "INSERT INTO tool_versions(tool_name,version,kind,input_schema,output_schema,spec,effects,content_hash,created_by,created_at) VALUES($n,$v,$k,$i,$o,$s,$e,$h,$c,$t)",
                    ("$n", name), ("$v", ver), ("$k", J.Req(a, "kind")), ("$i", J.S(a["input_schema"])), ("$o", J.S(a["output_schema"])), ("$s", J.S(spec)), ("$e", J.Opt(a, "effects") ?? "none"), ("$h", hash), ("$c", x.Actor.PrincipalId), ("$t", x.Now));
                x.Event("tool.registered", name, null, new JsonObject { ["version"] = ver, ["hash"] = hash });
                return new JsonObject { ["name"] = name, ["version"] = ver, ["state"] = "draft", ["content_hash"] = hash };
            }));
        Add(new("tools.test", "Run a tool version in isolation with a sample input; validates input and output against the contract and records the result.",
            Sch.Obj(["name", "version", "input"], ("name", Sch.Str(max: 80)), ("version", Sch.Int()), ("input", Sch.Any())), Mode.External, Auth.Grant, (x, a) =>
            {
                var row = Db.Row(x.C, null, "SELECT * FROM tool_versions WHERE tool_name=$n AND version=$v", ("$n", J.Req(a, "name")), ("$v", J.Int(a, "version", 0))) ?? throw new DomainException("not_found", "No such version", 404);
                JsonObject result; bool pass;
                try
                {
                    var output = RunCustomTool(x.Actor, row, a["input"]?.DeepClone(), CancellationToken.None);
                    result = new JsonObject { ["output"] = output, ["passed"] = true }; pass = true;
                }
                catch (DomainException ex) { result = new JsonObject { ["error"] = ex.Code, ["message"] = ex.Message, ["passed"] = false }; pass = false; }
                result["input"] = a["input"]?.DeepClone(); result["at"] = Ids.Ts(Clock.Now);
                Db.Write((c, tx) =>
                {
                    Db.Exec(c, tx, "UPDATE tool_versions SET state=CASE WHEN state='active' THEN 'active' ELSE $s END, test_result=$r WHERE tool_name=$n AND version=$v",
                        ("$s", pass ? "tested" : "failed"), ("$r", J.S(result)), ("$n", J.Req(a, "name")), ("$v", J.Int(a, "version", 0)));
                    Journal.Event(c, tx, Clock, "tool.tested", x.Actor, J.Req(a, "name"), null, new JsonObject { ["version"] = J.Int(a, "version", 0), ["passed"] = pass });
                    return 0;
                });
                return result;
            }));
        Add(new("tools.activate", "Activate a tested tool version so authorized principals can invoke it (policy may require approval).",
            Sch.Obj(["name", "version"], ("name", Sch.Str(max: 80)), ("version", Sch.Int())), Mode.Mutate, Auth.Grant, (x, a) =>
            {
                var row = Db.Row(x.C, x.Tx, "SELECT * FROM tool_versions WHERE tool_name=$n AND version=$v", ("$n", J.Req(a, "name")), ("$v", J.Int(a, "version", 0))) ?? throw new DomainException("not_found", "No such version", 404);
                if ((string)row["state"]! is not ("tested" or "active")) throw new DomainException("not_tested", "Only a version that passed tools.test can be activated", 409);
                Db.Exec(x.C, x.Tx, "UPDATE tool_versions SET state='superseded' WHERE tool_name=$n AND state='active'", ("$n", J.Req(a, "name")));
                Db.Exec(x.C, x.Tx, "UPDATE tool_versions SET state='active' WHERE tool_name=$n AND version=$v", ("$n", J.Req(a, "name")), ("$v", J.Int(a, "version", 0)));
                Db.Exec(x.C, x.Tx, "UPDATE tools SET active_version=$v WHERE name=$n", ("$n", J.Req(a, "name")), ("$v", J.Int(a, "version", 0)));
                x.Event("tool.activated", J.Req(a, "name"), null, new JsonObject { ["version"] = J.Int(a, "version", 0) });
                return new JsonObject { ["name"] = J.Req(a, "name"), ["active_version"] = J.Int(a, "version", 0) };
            }));
        Add(new("tools.list", "Catalog: built-in commands you can call and custom tools (active versions with contracts).", Sch.Obj([]), Mode.Query, Auth.Self, (x, a) =>
        {
            var custom = Db.Rows(x.C, null, "SELECT t.name, t.description, t.owner_id, t.active_version, v.input_schema, v.output_schema, v.kind, v.state FROM tools t LEFT JOIN tool_versions v ON v.tool_name=t.name AND v.version=(SELECT MAX(version) FROM tool_versions WHERE tool_name=t.name) ORDER BY t.name")
                .Select(r => (JsonNode)J.RowToJson(r, "input_schema", "output_schema")).ToArray();
            var builtin = Commands.Values.Where(d => d.AgentTool).OrderBy(d => d.Name).Select(d => (JsonNode)new JsonObject { ["name"] = d.Name, ["description"] = d.Description }).ToArray();
            return new JsonObject { ["custom"] = new JsonArray(custom), ["builtin"] = new JsonArray(builtin) };
        }));
        Add(new("tools.invoke", "Invoke the active version of a custom tool with input matching its schema.", Sch.Obj(["name", "input"], ("name", Sch.Str(max: 80)), ("input", Sch.Any())), Mode.External, Auth.Grant, (x, a) =>
        {
            var name = J.Req(a, "name");
            var row = Db.Row(x.C, null, "SELECT v.* FROM tools t JOIN tool_versions v ON v.tool_name=t.name AND v.version=t.active_version WHERE t.name=$n", ("$n", name))
                ?? throw new DomainException("tool_inactive", $"Tool '{name}' has no active version", 409);
            var invId = Ids.New("inv"); var started = Clock.Now;
            Db.Write((c, tx) => Db.Exec(c, tx, "INSERT INTO tool_invocations(id,tool,version,caller_id,execution_id,args,state,created_at) VALUES($i,$t,$v,$c,$e,$a,'running',$n)",
                ("$i", invId), ("$t", name), ("$v", row["version"]), ("$c", x.Actor.PrincipalId), ("$e", x.Actor.ExecutionId), ("$a", J.S(a["input"])), ("$n", Ids.Ts(started))));
            try
            {
                var ct = x.Actor.ExecutionId != null && Running.TryGetValue(x.Actor.ExecutionId, out var cts) ? cts.Token : CancellationToken.None;
                var output = RunCustomTool(x.Actor, row, a["input"]?.DeepClone(), ct);
                Db.Write((c, tx) => Db.Exec(c, tx, "UPDATE tool_invocations SET state='ok', result=$r, duration_ms=$d, finished_at=$n WHERE id=$i", ("$r", J.S(output)), ("$d", (long)(Clock.Now - started).TotalMilliseconds), ("$n", Ids.Ts(Clock.Now)), ("$i", invId)));
                return new JsonObject { ["invocation_id"] = invId, ["tool"] = name, ["version"] = (long)row["version"]!, ["output"] = output };
            }
            catch (DomainException ex)
            {
                Db.Write((c, tx) => Db.Exec(c, tx, "UPDATE tool_invocations SET state='error', result=$r, finished_at=$n WHERE id=$i", ("$r", ex.Message), ("$n", Ids.Ts(Clock.Now)), ("$i", invId)));
                throw;
            }
        }));
    }

    private static string? ActorHomeHint(SqliteConnection c, JsonObject a) => null;

    private Func<string, bool> ReadableScopes(Ctx x)
    {
        var memberships = Db.Rows(x.C, null, "SELECT organization_id FROM memberships WHERE principal_id=$p", ("$p", x.Actor.PrincipalId)).Select(r => (string)r["organization_id"]!).ToHashSet();
        return scope =>
        {
            if (x.Actor.IsOwner) return true;
            if (scope == "agent:" + x.Actor.PrincipalId) return true;
            if (scope.StartsWith("agent:")) return false;
            if (scope == "instance") return true;
            if (scope.StartsWith("org:")) return memberships.Contains(scope[4..]) || x.Allowed("knowledge.read", scope[4..]);
            return false;
        };
    }

    private bool CanReadArtifact(Ctx x, Dictionary<string, object?> r)
    {
        if (x.Actor.IsOwner || r["owner_id"] as string == x.Actor.PrincipalId) return true;
        if (r["mission_id"] is string m)
        {
            var mr = Db.Row(x.C, null, "SELECT assignee_id, created_by, organization_id FROM missions WHERE id=$i", ("$i", m));
            if (mr != null && (mr["assignee_id"] as string == x.Actor.PrincipalId || mr["created_by"] as string == x.Actor.PrincipalId)) return true;
            if (mr != null && x.Allowed("missions.read", mr["organization_id"] as string)) return true;
            // The designated reviewer reads the evidence only with review authority over that scope (designation alone is not authority).
            if (mr != null && ReviewerOf(x.C, null, m) == x.Actor.PrincipalId && x.Allowed("missions.review", mr["organization_id"] as string)) return true;
        }
        if (r["organization_id"] is string o) return x.Allowed("artifacts.read", o) || Db.Scalar(x.C, null, "SELECT 1 FROM memberships WHERE principal_id=$p AND organization_id=$o", ("$p", x.Actor.PrincipalId), ("$o", o)) != null;
        return false;
    }

    internal JsonObject StoreArtifact(SqliteConnection c, SqliteTransaction tx, Actor actor, string name, byte[] bytes, string mediaType, string source, string? missionId, string? orgId)
    {
        if (bytes.Length > 50_000_000) throw new DomainException("too_large", "Artifact exceeds 50 MB", 413);
        var sha = Ids.Sha256(bytes);
        var blob = sha[..2] + "/" + sha;
        var path = Path.Combine(ArtifactDir, blob);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (!File.Exists(path)) { File.WriteAllBytes(path + ".tmp", bytes); File.Move(path + ".tmp", path, true); }
        orgId ??= missionId != null ? OrgOf(c, tx, "missions", missionId) : null;
        var ver = Convert.ToInt64(Db.Scalar(c, tx, "SELECT COALESCE(MAX(version),0)+1 FROM artifacts WHERE name=$n AND COALESCE(organization_id,'')=COALESCE($o,'') AND COALESCE(mission_id,'')=COALESCE($m,'')", ("$n", name), ("$o", orgId), ("$m", missionId)));
        var id = Ids.New("art");
        Db.Exec(c, tx, "INSERT INTO artifacts(id,name,version,organization_id,owner_id,mission_id,media_type,sha256,size,blob,source,created_at) VALUES($i,$n,$v,$o,$ow,$m,$mt,$s,$sz,$b,$so,$t)",
            ("$i", id), ("$n", name), ("$v", ver), ("$o", orgId), ("$ow", actor.PrincipalId), ("$m", missionId), ("$mt", mediaType), ("$s", sha), ("$sz", bytes.Length), ("$b", blob), ("$so", source), ("$t", Ids.Ts(Clock.Now)));
        Journal.Event(c, tx, Clock, "artifact.created", actor, id, orgId, new JsonObject { ["name"] = name, ["version"] = ver, ["sha256"] = sha, ["mission_id"] = missionId });
        return new JsonObject { ["id"] = id, ["name"] = name, ["version"] = ver, ["sha256"] = sha, ["size"] = bytes.Length };
    }

    private static string GuessType(string name) => Path.GetExtension(name).ToLowerInvariant() switch
    {
        ".md" => "text/markdown", ".json" => "application/json", ".html" => "text/html", ".csv" => "text/csv", ".py" => "text/x-python", ".txt" or "" => "text/plain", _ => "application/octet-stream",
    };

    /// <summary>Runs a custom tool version: input/output validated against its contract; scripts in the sandbox; HTTP via guarded egress.</summary>
    internal JsonNode? RunCustomTool(Actor actor, Dictionary<string, object?> version, JsonNode? input, CancellationToken ct)
    {
        var inErr = JsonSchema.Errors(J.P((string)version["input_schema"]!), input);
        if (inErr.Count > 0) throw new DomainException("schema_violation", "input: " + string.Join("; ", inErr.Take(5)));
        var spec = J.O((string)version["spec"]!);
        JsonNode? output;
        if ((string)version["kind"]! == "script")
        {
            var dir = Directory.CreateTempSubdirectory("tool-").FullName;
            try
            {
                var (file, argv) = J.Req(spec, "runtime") switch
                {
                    "python3" => ("tool.py", new[] { "python3", "tool.py" }),
                    "node" => ("tool.js", new[] { "node", "tool.js" }),
                    _ => ("tool.sh", new[] { "bash", "tool.sh" }),
                };
                File.WriteAllText(Path.Combine(dir, file), J.Req(spec, "source"));
                var r = Sandbox.RunAsync(dir, argv, ".", new SandboxLimits(TimeoutSeconds: 60), J.S(input), ct).GetAwaiter().GetResult();
                if (r.TimedOut) throw new DomainException("tool_timeout", "Tool timed out");
                if (r.ExitCode != 0) throw new DomainException("tool_failed", $"exit {r.ExitCode}: {Truncate(r.Stderr, 2000)}");
                try { output = JsonNode.Parse(r.Stdout); } catch { throw new DomainException("tool_bad_output", "stdout is not JSON: " + Truncate(r.Stdout, 500)); }
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }
        else
        {
            using var http = Egress.CreateClient(HttpHandlerFactory);
            var u = new Uri(J.Req(spec, "url")); Egress.CheckUrl(u); Egress.ResolvePublic(u.Host, ct).GetAwaiter().GetResult();
            using var resp = http.PostAsync(u, new StringContent(J.S(input), Encoding.UTF8, "application/json"), ct).GetAwaiter().GetResult();
            var body = resp.Content.ReadAsStringAsync(ct).GetAwaiter().GetResult();
            if (!resp.IsSuccessStatusCode) throw new DomainException("tool_failed", $"HTTP {(int)resp.StatusCode}");
            try { output = JsonNode.Parse(body); } catch { throw new DomainException("tool_bad_output", "response is not JSON"); }
        }
        var outErr = JsonSchema.Errors(J.P((string)version["output_schema"]!), output);
        if (outErr.Count > 0) throw new DomainException("contract_violation", "output: " + string.Join("; ", outErr.Take(5)));
        return output;
    }

    internal static string Truncate(string s, int n) => s.Length > n ? s[..n] + "…" : s;

    private JsonObject Search(string query, int count)
    {
        var kind = Setting("search.kind");
        var url = Setting("search.url");
        if (string.IsNullOrEmpty(kind)) throw new DomainException("search_unavailable", "No search connector configured. The owner can set search.kind (searxng|brave) via settings.set; meanwhile use web.fetch on URLs provided by people.", 503);
        using var http = Egress.CreateClient(HttpHandlerFactory);
        JsonArray results = new();
        if (kind == "brave")
        {
            var key = Secrets.Get(Setting("search.secret_ref") ?? "brave") ?? throw new DomainException("search_unavailable", "Brave search key not configured", 503);
            using var req = new HttpRequestMessage(HttpMethod.Get, "https://api.search.brave.com/res/v1/web/search?count=" + count + "&q=" + Uri.EscapeDataString(query));
            req.Headers.Add("X-Subscription-Token", key);
            using var resp = http.Send(req);
            var j = J.O(resp.Content.ReadAsStringAsync().Result);
            if (!resp.IsSuccessStatusCode) throw new DomainException("search_failed", $"Search returned {(int)resp.StatusCode}", 502);
            foreach (var r in (j["web"]?["results"] as JsonArray) ?? []) results.Add(new JsonObject { ["title"] = r?["title"]?.ToString(), ["url"] = r?["url"]?.ToString(), ["snippet"] = r?["description"]?.ToString() });
        }
        else
        {
            var u = new Uri((url ?? throw new DomainException("search_unavailable", "search.url not set", 503)).TrimEnd('/') + "/search?format=json&q=" + Uri.EscapeDataString(query));
            Egress.CheckUrl(u); Egress.ResolvePublic(u.Host, CancellationToken.None).GetAwaiter().GetResult();
            using var resp = http.GetAsync(u).Result;
            if (!resp.IsSuccessStatusCode) throw new DomainException("search_failed", $"Search returned {(int)resp.StatusCode}", 502);
            var j = J.O(resp.Content.ReadAsStringAsync().Result);
            foreach (var r in ((j["results"] as JsonArray) ?? []).Take(count)) results.Add(new JsonObject { ["title"] = r?["title"]?.ToString(), ["url"] = r?["url"]?.ToString(), ["snippet"] = r?["content"]?.ToString() });
        }
        return new JsonObject { ["query"] = query, ["connector"] = kind, ["retrieved_at"] = Ids.Ts(Clock.Now), ["results"] = results };
    }
}
