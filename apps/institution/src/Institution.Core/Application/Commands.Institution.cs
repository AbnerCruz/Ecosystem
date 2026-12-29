using System.Text.Json.Nodes;
using Institution.Core.Storage;
using Microsoft.Data.Sqlite;

namespace Institution.Core.Application;

/// <summary>Tiny JSON Schema builder for command contracts.</summary>
public static class Sch
{
    public static JsonObject Str(string d = "", int max = 20000) => new() { ["type"] = "string", ["description"] = d, ["maxLength"] = max };
    public static JsonObject Int(string d = "") => new() { ["type"] = "integer", ["description"] = d };
    public static JsonObject Bool(string d = "") => new() { ["type"] = "boolean", ["description"] = d };
    public static JsonObject Any(string d = "") => new() { ["description"] = d };
    public static JsonObject Arr(JsonObject items, string d = "") => new() { ["type"] = "array", ["items"] = items, ["description"] = d };
    public static JsonObject Enum(string d, params string[] v) => new() { ["type"] = "string", ["enum"] = new JsonArray(v.Select(x => (JsonNode)x).ToArray()), ["description"] = d };
    public static JsonObject Obj(string[] required, params (string, JsonObject)[] props)
    {
        var p = new JsonObject();
        foreach (var (k, v) in props) p[k] = v.Parent == null ? v : v.DeepClone();
        p["expected_version"] = Int("Optimistic concurrency: fail if the entity version differs");
        return new JsonObject { ["type"] = "object", ["properties"] = p, ["required"] = new JsonArray(required.Select(r => (JsonNode)r).ToArray()), ["additionalProperties"] = false };
    }
}

public sealed partial class Platform
{
    internal static string? OrgOf(SqliteConnection c, SqliteTransaction? tx, string table, string id, string col = "organization_id")
        => Db.Scalar(c, tx, $"SELECT {col} FROM {table} WHERE id=$i", ("$i", id)) as string;

    internal static Dictionary<string, object?> Must(SqliteConnection c, SqliteTransaction? tx, string table, string id, string key = "id")
        => Db.Row(c, tx, $"SELECT * FROM {table} WHERE {key}=$i", ("$i", id)) ?? throw new DomainException("not_found", $"{table} '{id}' not found", 404);

    internal static void CheckVersion(Dictionary<string, object?> row, JsonObject a)
    {
        var ev = J.Ver(a);
        if (ev != null && (long)row["version"]! != ev) throw new DomainException("version_conflict", $"Expected version {ev}, found {row["version"]}", 409);
    }

    private static JsonObject Page(List<JsonObject> rows, int limit, string cursorField)
    {
        var more = rows.Count > limit;
        if (more) rows = rows.Take(limit).ToList();
        return new JsonObject { ["items"] = new JsonArray(rows.Select(r => (JsonNode)r).ToArray()), ["next_cursor"] = more ? rows[^1][cursorField]?.DeepClone() : null };
    }

    private void RegisterAll()
    {
        RegisterInstitution();
        RegisterWork();
        RegisterResources();
        RegisterTools();
        RegisterOperations();
    }

    private void RegisterInstitution()
    {
        // ---------- Instance & principals ----------
        Add(new("instance.status", "Instance health, pause state and counts.", Sch.Obj([]), Mode.Query, Auth.Self, (x, a) =>
        {
            var o = new JsonObject
            {
                ["instance_id"] = Db.Scalar(x.C, null, "SELECT value FROM settings WHERE key='instance.id'") as string,
                ["dispatch_paused"] = Db.Scalar(x.C, null, "SELECT value FROM settings WHERE key='dispatch.paused'") as string == "true",
                ["suspended"] = Db.Scalar(x.C, null, "SELECT value FROM settings WHERE key='instance.suspended'") as string == "true",
                ["you"] = x.Actor.PrincipalId, ["is_owner"] = x.Actor.IsOwner,
            };
            foreach (var t in new[] { "organizations", "agents", "missions", "messages", "executions" })
                o[t] = Convert.ToInt64(Db.Scalar(x.C, null, $"SELECT COUNT(*) FROM {t}"));
            o["sandbox"] = Sandbox.Describe();
            return o;
        }));
        Add(new("instance.set_dispatch", "Pause or resume all dispatch (global stop).", Sch.Obj(["paused"], ("paused", Sch.Bool())), Mode.Mutate, Auth.Owner, (x, a) =>
        {
            var paused = J.Bool(a, "paused");
            SetSetting(x.C, x.Tx!, "dispatch.paused", paused ? "true" : "false");
            if (paused) CancelRunning(x, "global pause");
            x.Event("instance.dispatch", null, null, new JsonObject { ["paused"] = paused });
            return new JsonObject { ["paused"] = paused };
        }, AgentTool: false));
        Add(new("principals.create_human", "Create a human principal (collaborator) and an access token.", Sch.Obj(["name"], ("name", Sch.Str(max: 200))), Mode.Mutate, Auth.Owner, (x, a) =>
        {
            var id = Ids.New("hum");
            Db.Exec(x.C, x.Tx, "INSERT INTO principals(id,kind,name,created_at,updated_at) VALUES($i,'human',$n,$t,$t)", ("$i", id), ("$n", J.Req(a, "name")), ("$t", x.Now));
            var token = IssueToken(x.C, x.Tx!, id, "initial", x.Now);
            return new JsonObject { ["id"] = id, ["token"] = token };
        }, AgentTool: false));
        Add(new("tokens.create", "Issue a new token for a principal (owner).", Sch.Obj(["principal_id"], ("principal_id", Sch.Str()), ("label", Sch.Str(max: 100)), ("days", Sch.Int())), Mode.Mutate, Auth.Owner, (x, a) =>
        {
            Must(x.C, x.Tx, "principals", J.Req(a, "principal_id"));
            var days = J.Int(a, "days", 0);
            return new JsonObject { ["token"] = IssueToken(x.C, x.Tx!, J.Req(a, "principal_id"), J.Opt(a, "label") ?? "", x.Now, days > 0 ? Ids.Ts(Clock.Now.AddDays(days)) : null) };
        }, AgentTool: false));
        Add(new("tokens.revoke", "Revoke a token by id.", Sch.Obj(["token_id"], ("token_id", Sch.Str())), Mode.Mutate, Auth.Owner, (x, a) =>
            new JsonObject { ["revoked"] = Db.Exec(x.C, x.Tx, "UPDATE tokens SET revoked_at=$n WHERE id=$i AND revoked_at IS NULL", ("$n", x.Now), ("$i", J.Req(a, "token_id"))) }, AgentTool: false));
        Add(new("tokens.list", "List tokens (no secrets).", Sch.Obj([]), Mode.Query, Auth.Owner, (x, a) =>
            new JsonArray(Db.Rows(x.C, null, "SELECT id, principal_id, label, created_at, expires_at, revoked_at, last_used_at FROM tokens ORDER BY created_at DESC").Select(r => (JsonNode)J.RowToJson(r)).ToArray()), AgentTool: false));

        // ---------- Organizations ----------
        Add(new("organizations.create", "Create an organization, optionally inside a parent organization (composition is acyclic).",
            Sch.Obj(["name"], ("name", Sch.Str(max: 200)), ("description", Sch.Str()), ("parent_id", Sch.Str("Primary container; omit for an independent organization")), ("metadata", Sch.Any())),
            Mode.Mutate, Auth.Grant, (x, a) =>
            {
                var parent = J.Opt(a, "parent_id");
                if (parent != null) { var p = Must(x.C, x.Tx, "organizations", parent); if ((string)p["state"]! == "archived") throw new DomainException("archived", "Parent is archived"); }
                var id = Ids.New("org");
                Db.Exec(x.C, x.Tx, "INSERT INTO organizations(id,name,description,parent_id,metadata,created_by,created_at,updated_at) VALUES($i,$n,$d,$p,$m,$c,$t,$t)",
                    ("$i", id), ("$n", J.Req(a, "name")), ("$d", J.Opt(a, "description") ?? ""), ("$p", parent), ("$m", J.S(a["metadata"] ?? new JsonObject())), ("$c", x.Actor.PrincipalId), ("$t", x.Now));
                x.Event("organization.created", id, id, new JsonObject { ["name"] = J.Req(a, "name"), ["parent_id"] = parent });
                return GetOrg(x.C, x.Tx, id);
            }, (c, tx, a) => J.Opt(a, "parent_id")));
        Add(new("organizations.update", "Edit name, description or metadata.", Sch.Obj(["id"], ("id", Sch.Str()), ("name", Sch.Str(max: 200)), ("description", Sch.Str()), ("metadata", Sch.Any())),
            Mode.Mutate, Auth.Grant, (x, a) =>
            {
                var id = J.Req(a, "id"); var row = Must(x.C, x.Tx, "organizations", id); CheckVersion(row, a);
                Db.Exec(x.C, x.Tx, "UPDATE organizations SET name=COALESCE($n,name), description=COALESCE($d,description), metadata=COALESCE($m,metadata), updated_at=$t, version=version+1 WHERE id=$i",
                    ("$n", J.Opt(a, "name")), ("$d", J.Opt(a, "description")), ("$m", a["metadata"] is null ? null : J.S(a["metadata"])), ("$t", x.Now), ("$i", id));
                x.Event("organization.updated", id, id, new JsonObject());
                return GetOrg(x.C, x.Tx, id);
            }, (c, tx, a) => J.Opt(a, "id")));
        Add(new("organizations.move", "Move an organization under another parent (or to top level). Cycles are rejected.",
            Sch.Obj(["id"], ("id", Sch.Str()), ("parent_id", Sch.Str("Omit for top level"))), Mode.Mutate, Auth.Grant, (x, a) =>
            {
                var id = J.Req(a, "id"); var parent = J.Opt(a, "parent_id"); var row = Must(x.C, x.Tx, "organizations", id); CheckVersion(row, a);
                if (parent != null)
                {
                    Must(x.C, x.Tx, "organizations", parent);
                    if (Authz.Ancestors(x.C, x.Tx, parent).Contains(id)) throw new DomainException("composition_cycle", "Moving would create a composition cycle", 409);
                    x.Require("organizations.move", parent);
                }
                else if (!x.Actor.IsOwner) x.Require("organizations.move", null);
                Db.Exec(x.C, x.Tx, "UPDATE organizations SET parent_id=$p, updated_at=$t, version=version+1 WHERE id=$i", ("$p", parent), ("$t", x.Now), ("$i", id));
                x.Event("organization.moved", id, id, new JsonObject { ["parent_id"] = parent });
                return GetOrg(x.C, x.Tx, id);
            }, (c, tx, a) => J.Opt(a, "id")));
        Add(new("organizations.set_state", "Archive, suspend or reactivate an organization. History, agents and artifacts are kept.",
            Sch.Obj(["id", "state"], ("id", Sch.Str()), ("state", Sch.Enum("", "active", "suspended", "archived"))), Mode.Mutate, Auth.Grant, (x, a) =>
            {
                var id = J.Req(a, "id"); var st = J.Req(a, "state"); var row = Must(x.C, x.Tx, "organizations", id); CheckVersion(row, a);
                Db.Exec(x.C, x.Tx, "UPDATE organizations SET state=$s, updated_at=$t, version=version+1 WHERE id=$i", ("$s", st), ("$t", x.Now), ("$i", id));
                if (st != "active") CancelRunningInOrg(x, id, "organization " + st);
                x.Event("organization.state", id, id, new JsonObject { ["state"] = st });
                return GetOrg(x.C, x.Tx, id);
            }, (c, tx, a) => J.Opt(a, "id")));
        Add(new("organizations.list", "List organizations visible to you; filter by parent_id ('root' for top level) or search text.",
            Sch.Obj([], ("parent_id", Sch.Str()), ("q", Sch.Str(max: 200)), ("include_archived", Sch.Bool())), Mode.Query, Auth.Self, (x, a) =>
            {
                var parent = J.Opt(a, "parent_id"); var q = J.Opt(a, "q");
                var sql = "SELECT * FROM organizations WHERE 1=1" + (parent == "root" ? " AND parent_id IS NULL" : parent != null ? " AND parent_id=$p" : "")
                    + (q != null ? " AND (name LIKE $q OR description LIKE $q)" : "") + (J.Bool(a, "include_archived") ? "" : " AND state!='archived'") + " ORDER BY name LIMIT 500";
                var rows = Db.Rows(x.C, null, sql, ("$p", parent), ("$q", "%" + q + "%"));
                return new JsonArray(rows.Where(r => x.Allowed("organizations.read", (string)r["id"]!)).Select(r => (JsonNode)OrgJson(x.C, null, r)).ToArray());
            }));
        Add(new("organizations.get", "Organization details with children, members, relations.", Sch.Obj(["id"], ("id", Sch.Str())), Mode.Query, Auth.Grant, (x, a) =>
        {
            var id = J.Req(a, "id"); var o = GetOrg(x.C, null, id);
            o["children"] = new JsonArray(Db.Rows(x.C, null, "SELECT id,name,state FROM organizations WHERE parent_id=$i ORDER BY name", ("$i", id)).Select(r => (JsonNode)J.RowToJson(r)).ToArray());
            o["members"] = new JsonArray(Db.Rows(x.C, null, "SELECT m.id, m.principal_id, p.name, p.kind, m.role FROM memberships m JOIN principals p ON p.id=m.principal_id WHERE m.organization_id=$i", ("$i", id)).Select(r => (JsonNode)J.RowToJson(r)).ToArray());
            o["agents"] = new JsonArray(Db.Rows(x.C, null, "SELECT a.id, p.name, a.state FROM agents a JOIN principals p ON p.id=a.id WHERE a.home_org_id=$i", ("$i", id)).Select(r => (JsonNode)J.RowToJson(r)).ToArray());
            o["relations"] = new JsonArray(Db.Rows(x.C, null, "SELECT * FROM relations WHERE from_id=$i OR to_id=$i", ("$i", id)).Select(r => (JsonNode)J.RowToJson(r, "metadata")).ToArray());
            o["path"] = new JsonArray(Authz.Ancestors(x.C, null, id).AsEnumerable().Reverse().Select(i => (JsonNode)(Db.Scalar(x.C, null, "SELECT name FROM organizations WHERE id=$i", ("$i", i)) as string ?? i)).ToArray());
            return o;
        }, (c, tx, a) => J.Opt(a, "id")));

        // ---------- Relations & memberships ----------
        Add(new("relations.create", "Create a typed relation between two entities (e.g. cooperates_with, funds, reviews). Relations never grant access by themselves.",
            Sch.Obj(["from_id", "to_id", "type"], ("from_id", Sch.Str()), ("to_id", Sch.Str()), ("type", Sch.Str(max: 80)), ("scope", Sch.Str(max: 200)), ("metadata", Sch.Any()), ("valid_until", Sch.Str())),
            Mode.Mutate, Auth.Grant, (x, a) =>
            {
                var id = Ids.New("rel");
                Db.Exec(x.C, x.Tx, "INSERT INTO relations(id,from_id,to_id,type,scope,metadata,valid_until,created_by,created_at) VALUES($i,$f,$to,$ty,$s,$m,$v,$c,$t)",
                    ("$i", id), ("$f", J.Req(a, "from_id")), ("$to", J.Req(a, "to_id")), ("$ty", J.Req(a, "type")), ("$s", J.Opt(a, "scope") ?? ""), ("$m", J.S(a["metadata"] ?? new JsonObject())),
                    ("$v", J.Opt(a, "valid_until")), ("$c", x.Actor.PrincipalId), ("$t", x.Now));
                x.Event("relation.created", id, null, (JsonObject)a.DeepClone());
                return new JsonObject { ["id"] = id };
            }, (c, tx, a) => OrgFromAny(c, tx, J.Opt(a, "from_id"))));
        Add(new("relations.delete", "Delete a relation.", Sch.Obj(["id"], ("id", Sch.Str())), Mode.Mutate, Auth.Grant, (x, a) =>
        {
            var r = Must(x.C, x.Tx, "relations", J.Req(a, "id"));
            Db.Exec(x.C, x.Tx, "DELETE FROM relations WHERE id=$i", ("$i", r["id"]));
            x.Event("relation.deleted", (string)r["id"]!, null, new JsonObject());
            return new JsonObject { ["deleted"] = true };
        }, (c, tx, a) => OrgFromAny(c, tx, Db.Scalar(c, tx, "SELECT from_id FROM relations WHERE id=$i", ("$i", J.Opt(a, "id"))) as string)));
        Add(new("memberships.add", "Associate a principal (agent or human) with an organization under a configurable role. Roles carry no privilege.",
            Sch.Obj(["principal_id", "organization_id"], ("principal_id", Sch.Str()), ("organization_id", Sch.Str()), ("role", Sch.Str(max: 100))), Mode.Mutate, Auth.Grant, (x, a) =>
            {
                Must(x.C, x.Tx, "principals", J.Req(a, "principal_id")); Must(x.C, x.Tx, "organizations", J.Req(a, "organization_id"));
                var id = Ids.New("mem");
                Db.Exec(x.C, x.Tx, "INSERT INTO memberships(id,principal_id,organization_id,role,created_by,created_at) VALUES($i,$p,$o,$r,$c,$t) ON CONFLICT DO NOTHING",
                    ("$i", id), ("$p", J.Req(a, "principal_id")), ("$o", J.Req(a, "organization_id")), ("$r", J.Opt(a, "role") ?? "member"), ("$c", x.Actor.PrincipalId), ("$t", x.Now));
                x.Event("membership.added", J.Req(a, "principal_id"), J.Req(a, "organization_id"), new JsonObject { ["role"] = J.Opt(a, "role") ?? "member" });
                return new JsonObject { ["id"] = id };
            }, (c, tx, a) => J.Opt(a, "organization_id")));
        Add(new("memberships.remove", "Remove an association.", Sch.Obj(["id"], ("id", Sch.Str())), Mode.Mutate, Auth.Grant, (x, a) =>
            new JsonObject { ["removed"] = Db.Exec(x.C, x.Tx, "DELETE FROM memberships WHERE id=$i", ("$i", J.Req(a, "id"))) },
            (c, tx, a) => OrgOf(c, tx, "memberships", J.Opt(a, "id") ?? "")));

        // ---------- Agents ----------
        Add(new("agents.create", "Create an agent: a persistent identity with instructions, provider/model, tool allow-list and activation policy. Grants are separate.",
            Sch.Obj(["name"], ("name", Sch.Str(max: 120)), ("description", Sch.Str()), ("instructions", Sch.Str(max: 50000)), ("home_org_id", Sch.Str()),
                ("provider_id", Sch.Str()), ("model", Sch.Str(max: 200)), ("tools", Sch.Arr(Sch.Str(max: 120), "Tool names or patterns like 'organizations.*'")), ("max_steps", Sch.Int()),
                ("activation", Sch.Any("{on_message:bool,on_mission:bool}"))),
            Mode.Mutate, Auth.Grant, (x, a) =>
            {
                var home = J.Opt(a, "home_org_id"); if (home != null) Must(x.C, x.Tx, "organizations", home);
                var provider = J.Opt(a, "provider_id"); if (provider != null) Must(x.C, x.Tx, "providers", provider);
                var id = Ids.New("agt");
                Db.Exec(x.C, x.Tx, "INSERT INTO principals(id,kind,name,created_at,updated_at) VALUES($i,'agent',$n,$t,$t)", ("$i", id), ("$n", J.Req(a, "name")), ("$t", x.Now));
                Db.Exec(x.C, x.Tx, "INSERT INTO agents(id,home_org_id,description,instructions,provider_id,model,tools,max_steps,activation,created_by,created_at,updated_at) VALUES($i,$h,$d,$in,$p,$m,$tl,$ms,$ac,$c,$t,$t)",
                    ("$i", id), ("$h", home), ("$d", J.Opt(a, "description") ?? ""), ("$in", J.Opt(a, "instructions") ?? ""), ("$p", provider), ("$m", J.Opt(a, "model")),
                    ("$tl", J.S(a["tools"] ?? new JsonArray())), ("$ms", Math.Clamp(J.Int(a, "max_steps", 12), 1, 100)),
                    ("$ac", J.S(a["activation"] ?? new JsonObject { ["on_message"] = true, ["on_mission"] = true })), ("$c", x.Actor.PrincipalId), ("$t", x.Now));
                if (home != null) Db.Exec(x.C, x.Tx, "INSERT INTO memberships(id,principal_id,organization_id,role,created_by,created_at) VALUES($i,$p,$o,'member',$c,$t)",
                    ("$i", Ids.New("mem")), ("$p", id), ("$o", home), ("$c", x.Actor.PrincipalId), ("$t", x.Now));
                x.Event("agent.created", id, home, new JsonObject { ["name"] = J.Req(a, "name") });
                return GetAgent(x.C, x.Tx, id);
            }, (c, tx, a) => J.Opt(a, "home_org_id")));
        Add(new("agents.update", "Edit an agent's configuration (instructions are versioned).",
            Sch.Obj(["id"], ("id", Sch.Str()), ("name", Sch.Str(max: 120)), ("description", Sch.Str()), ("instructions", Sch.Str(max: 50000)), ("provider_id", Sch.Str()), ("model", Sch.Str(max: 200)),
                ("tools", Sch.Arr(Sch.Str(max: 120))), ("max_steps", Sch.Int()), ("activation", Sch.Any("Optional message_fallback_trigger: ID of an event rule for the same reply, skipped when direct work exists."))),
            Mode.Mutate, Auth.Grant, (x, a) =>
            {
                var id = J.Req(a, "id"); var row = Must(x.C, x.Tx, "agents", id); CheckVersion(row, a);
                if (J.Opt(a, "provider_id") is string pid) Must(x.C, x.Tx, "providers", pid);
                var instr = J.Opt(a, "instructions");
                // R49: an agent cannot rewrite its own instructions even with agents.update on its org.
                if (instr != null && id == x.Actor.PrincipalId)
                    throw new DomainException("forbidden", "An agent cannot rewrite its own instructions", 403);
                Db.Exec(x.C, x.Tx, """
                    UPDATE agents SET description=COALESCE($d,description), instructions=COALESCE($in,instructions),
                      instructions_version=instructions_version + (CASE WHEN $in IS NULL OR $in=instructions THEN 0 ELSE 1 END),
                      provider_id=COALESCE($p,provider_id), model=COALESCE($m,model), tools=COALESCE($tl,tools), max_steps=COALESCE($ms,max_steps), activation=COALESCE($ac,activation),
                      updated_at=$t, version=version+1 WHERE id=$i
                    """, ("$d", J.Opt(a, "description")), ("$in", instr), ("$p", J.Opt(a, "provider_id")), ("$m", J.Opt(a, "model")), ("$tl", a["tools"] is null ? null : J.S(a["tools"])),
                    ("$ms", a["max_steps"] is null ? null : Math.Clamp(J.Int(a, "max_steps", 12), 1, 100)), ("$ac", a["activation"] is null ? null : J.S(a["activation"])), ("$t", x.Now), ("$i", id));
                if (J.Opt(a, "name") is string n) Db.Exec(x.C, x.Tx, "UPDATE principals SET name=$n, updated_at=$t WHERE id=$i", ("$n", n), ("$t", x.Now), ("$i", id));
                if (instr != null) Db.Exec(x.C, x.Tx, "INSERT INTO knowledge(id,key,version,scope,author_id,title,content,source,kind,created_at) VALUES($i,$k,(SELECT COALESCE(MAX(version),0)+1 FROM knowledge WHERE key=$k),$s,$a,$ti,$c,'agents.update','instructions',$t)",
                    ("$i", Ids.New("kn")), ("$k", "instructions:" + id), ("$s", "agent:" + id), ("$a", x.Actor.PrincipalId), ("$ti", "Instructions of " + id), ("$c", instr), ("$t", x.Now));
                x.Event("agent.updated", id, row["home_org_id"] as string, new JsonObject());
                return GetAgent(x.C, x.Tx, id);
            }, (c, tx, a) => OrgOf(c, tx, "agents", J.Opt(a, "id") ?? "", "home_org_id")));
        Add(new("agents.set_state", "Activate, suspend or deactivate an agent. Suspension cancels its running work; data is kept.",
            Sch.Obj(["id", "state"], ("id", Sch.Str()), ("state", Sch.Enum("", "active", "suspended", "disabled"))), Mode.Mutate, Auth.Grant, (x, a) =>
            {
                var id = J.Req(a, "id"); var st = J.Req(a, "state"); var row = Must(x.C, x.Tx, "agents", id); CheckVersion(row, a);
                if (id == x.Actor.PrincipalId && st == "active" && (string)row["state"]! != "active") throw new DomainException("forbidden", "An agent cannot reactivate itself", 403);
                Db.Exec(x.C, x.Tx, "UPDATE agents SET state=$s, updated_at=$t, version=version+1 WHERE id=$i", ("$s", st), ("$t", x.Now), ("$i", id));
                if (st != "active") CancelRunningForAgent(x, id, "agent " + st);
                x.Event("agent.state", id, row["home_org_id"] as string, new JsonObject { ["state"] = st });
                return GetAgent(x.C, x.Tx, id);
            }, (c, tx, a) => OrgOf(c, tx, "agents", J.Opt(a, "id") ?? "", "home_org_id")));
        Add(new("agents.list", "List agents visible to you, optionally by organization (home or membership).", Sch.Obj([], ("organization_id", Sch.Str()), ("q", Sch.Str(max: 200))), Mode.Query, Auth.Self, (x, a) =>
        {
            var org = J.Opt(a, "organization_id"); var q = J.Opt(a, "q");
            var rows = Db.Rows(x.C, null, "SELECT a.id FROM agents a JOIN principals p ON p.id=a.id WHERE ($o IS NULL OR a.home_org_id=$o OR a.id IN (SELECT principal_id FROM memberships WHERE organization_id=$o)) AND ($q IS NULL OR p.name LIKE $ql) ORDER BY p.name LIMIT 1000",
                ("$o", org), ("$q", q), ("$ql", "%" + q + "%"));
            return new JsonArray(rows.Select(r => GetAgent(x.C, null, (string)r["id"]!)).Where(g => g["id"]!.ToString() == x.Actor.PrincipalId || x.Allowed("agents.read", g["home_org_id"]?.ToString())).Select(g => (JsonNode)g).ToArray());
        }));
        Add(new("agents.get", "Agent details, memberships and grants.", Sch.Obj(["id"], ("id", Sch.Str())), Mode.Query, Auth.Self, (x, a) =>
        {
            var id = J.Req(a, "id"); var g = GetAgent(x.C, null, id);
            if (id != x.Actor.PrincipalId) x.Require("agents.read", g["home_org_id"]?.ToString());
            g["memberships"] = new JsonArray(Db.Rows(x.C, null, "SELECT m.id, m.organization_id, o.name, m.role FROM memberships m JOIN organizations o ON o.id=m.organization_id WHERE m.principal_id=$i", ("$i", id)).Select(r => (JsonNode)J.RowToJson(r)).ToArray());
            g["grants"] = new JsonArray(Db.Rows(x.C, null, "SELECT * FROM grants WHERE subject_id=$i AND revoked_at IS NULL", ("$i", id)).Select(r => (JsonNode)J.RowToJson(r, "limits")).ToArray());
            return g;
        }));

        // ---------- Grants ----------
        Add(new("grants.create", "Grant authority (action pattern over a scope) to a principal. Non-owners may only delegate within a delegable grant they hold.",
            Sch.Obj(["subject_id", "action", "scope"], ("subject_id", Sch.Str()), ("action", Sch.Str("e.g. 'missions.*', 'organizations.create', '*'", 120)),
                ("scope", Sch.Str("'instance' or 'org:<id>'", 120)), ("delegable", Sch.Bool()), ("requires_approval", Sch.Bool()), ("expires_at", Sch.Str()), ("limits", Sch.Any())),
            Mode.Mutate, Auth.Self, (x, a) =>
            {
                var subject = J.Req(a, "subject_id"); var action = J.Req(a, "action"); var scope = J.Req(a, "scope");
                Must(x.C, x.Tx, "principals", subject);
                if (scope != "instance" && !(scope.StartsWith("org:") && Db.Scalar(x.C, x.Tx, "SELECT 1 FROM organizations WHERE id=$i", ("$i", scope[4..])) != null))
                    throw new DomainException("invalid_scope", "Scope must be 'instance' or 'org:<existing id>'");
                if (subject == x.Actor.PrincipalId && !x.Actor.IsOwner) throw new DomainException("self_elevation", "A principal cannot grant itself authority", 403);
                if (Db.Scalar(x.C, x.Tx, "SELECT is_owner FROM principals WHERE id=$i", ("$i", subject)) is long o && o == 1) throw new DomainException("invalid_argument", "The owner needs no grants");
                string? parent = null; var reqApproval = J.Bool(a, "requires_approval"); var expires = J.Opt(a, "expires_at");
                Authz.EnsureActive(x.C, x.Tx, x.Actor);
                if (!x.Actor.IsOwner)
                {
                    var now = x.Now;
                    var cand = Db.Rows(x.C, x.Tx, "SELECT * FROM grants WHERE subject_id=$s AND delegable=1 AND revoked_at IS NULL", ("$s", x.Actor.PrincipalId))
                        .FirstOrDefault(g => Authz.ActionCovers((string)g["action"]!, action) && Authz.ScopeContains(x.C, x.Tx, (string)g["scope"]!, scope) && Authz.GrantValid(x.C, x.Tx, (string)g["id"]!, now)
                            && (g["expires_at"] is not string pe || (expires != null && string.CompareOrdinal(expires, pe) <= 0)));
                    if (cand == null) throw new DomainException("excessive_grant", "Delegation exceeds the delegator's delegable authority (action, scope or validity)", 403);
                    parent = (string)cand["id"]!;
                    reqApproval |= (long)cand["requires_approval"]! == 1;
                    expires ??= cand["expires_at"] as string;
                }
                var id = Ids.New("grt");
                Db.Exec(x.C, x.Tx, "INSERT INTO grants(id,subject_id,action,scope,delegable,requires_approval,limits,expires_at,granted_by,parent_grant_id,created_at) VALUES($i,$s,$a,$sc,$d,$r,$l,$e,$g,$p,$t)",
                    ("$i", id), ("$s", subject), ("$a", action), ("$sc", scope), ("$d", J.Bool(a, "delegable") ? 1 : 0), ("$r", reqApproval ? 1 : 0), ("$l", J.S(a["limits"] ?? new JsonObject())),
                    ("$e", expires), ("$g", x.Actor.PrincipalId), ("$p", parent), ("$t", x.Now));
                x.Event("grant.created", id, scope.StartsWith("org:") ? scope[4..] : null, new JsonObject { ["subject_id"] = subject, ["action"] = action, ["scope"] = scope });
                return new JsonObject { ["id"] = id, ["requires_approval"] = reqApproval, ["parent_grant_id"] = parent };
            }));
        Add(new("grants.revoke", "Revoke a grant (and implicitly every grant delegated from it). Applies to already queued work.", Sch.Obj(["id"], ("id", Sch.Str())), Mode.Mutate, Auth.Self, (x, a) =>
        {
            var g = Must(x.C, x.Tx, "grants", J.Req(a, "id"));
            Authz.EnsureActive(x.C, x.Tx, x.Actor);
            if (!x.Actor.IsOwner && (string)g["granted_by"]! != x.Actor.PrincipalId) throw new DomainException("forbidden", "Only the grantor or the owner can revoke", 403);
            Db.Exec(x.C, x.Tx, "UPDATE grants SET revoked_at=$n WHERE id=$i AND revoked_at IS NULL", ("$n", x.Now), ("$i", g["id"]));
            x.Event("grant.revoked", (string)g["id"]!, null, new JsonObject { ["subject_id"] = (string)g["subject_id"]! });
            return new JsonObject { ["revoked"] = true };
        }));
        Add(new("grants.list", "List grants (owner: all; others: their own and those they issued).", Sch.Obj([], ("subject_id", Sch.Str())), Mode.Query, Auth.Self, (x, a) =>
        {
            var s = J.Opt(a, "subject_id");
            var rows = Db.Rows(x.C, null, "SELECT g.*, p.name AS subject_name FROM grants g JOIN principals p ON p.id=g.subject_id WHERE ($s IS NULL OR subject_id=$s) AND ($o=1 OR subject_id=$me OR granted_by=$me) ORDER BY created_at DESC",
                ("$s", s), ("$o", x.Actor.IsOwner ? 1 : 0), ("$me", x.Actor.PrincipalId));
            return new JsonArray(rows.Select(r => { var j = J.RowToJson(r, "limits"); j["valid"] = Authz.GrantValid(x.C, null, (string)r["id"]!, x.Now); return (JsonNode)j; }).ToArray());
        }));

        // ---------- Approvals ----------
        Add(new("approvals.request", "Ask for a decision bound to an exact action and parameters. The run waits for the decision.",
            Sch.Obj(["action", "params", "reason"], ("action", Sch.Str(max: 120)), ("params", Sch.Any()), ("reason", Sch.Str(max: 4000))), Mode.External, Auth.Self, (x, a) =>
            {
                var target = Commands.TryGetValue(J.Req(a, "action"), out var def) ? def.Target?.Invoke(x.C, null, (a["params"] as JsonObject) ?? new()) : null;
                var id = RequestApproval(x.Actor, J.Req(a, "action"), target != null ? "org:" + target : "instance", (a["params"] as JsonObject)?.DeepClone() as JsonObject ?? new(), J.Req(a, "reason"));
                return new JsonObject { ["approval_id"] = id, ["state"] = "pending" };
            }));
        Add(new("approvals.decide", "Approve or reject a pending approval.", Sch.Obj(["id", "decision"], ("id", Sch.Str()), ("decision", Sch.Enum("", "approved", "rejected")), ("note", Sch.Str(max: 2000))),
            Mode.Mutate, Auth.Owner, (x, a) =>
            {
                // R49: expire overdue pending approvals (and their waits) before accepting a decision.
                ExpireDueApprovals(x.C, x.Tx!);
                var ap = Must(x.C, x.Tx, "approvals", J.Req(a, "id"));
                if ((string)ap["state"]! == "expired") throw new DomainException("approval_expired", "Approval expired", 403);
                if ((string)ap["state"]! != "pending") throw new DomainException("not_pending", "Approval is not pending", 409);
                if ((string)ap["requester_id"]! == x.Actor.PrincipalId) throw new DomainException("forbidden", "Cannot decide own request", 403);
                if (ap["expires_at"] is string exp && string.CompareOrdinal(exp, x.Now) <= 0)
                    throw new DomainException("approval_expired", "Approval expired", 403);
                Db.Exec(x.C, x.Tx, "UPDATE approvals SET state=$s, decided_by=$d, decided_at=$t, version=version+1 WHERE id=$i", ("$s", J.Req(a, "decision")), ("$d", x.Actor.PrincipalId), ("$t", x.Now), ("$i", ap["id"]));
                x.Event("approval.decided", (string)ap["id"]!, null, new JsonObject { ["decision"] = J.Req(a, "decision"), ["execution_id"] = ap["execution_id"] as string });
                if (ap["execution_id"] is string ex) ResumeExecution(x.C, x.Tx!, ex, "approval " + J.Req(a, "decision"), approvalId: J.Req(a, "id"));
                return new JsonObject { ["state"] = J.Req(a, "decision") };
            }, AgentTool: false));
        Add(new("approvals.list", "List approvals (default: pending).", Sch.Obj([], ("state", Sch.Str())), Mode.Query, Auth.Self, (x, a) =>
            new JsonArray(Db.Rows(x.C, null, "SELECT a.*, p.name AS requester_name FROM approvals a JOIN principals p ON p.id=a.requester_id WHERE a.state=COALESCE($s,'pending') AND ($o=1 OR a.requester_id=$me) ORDER BY a.created_at DESC LIMIT 200",
                ("$s", J.Opt(a, "state")), ("$o", x.Actor.IsOwner ? 1 : 0), ("$me", x.Actor.PrincipalId)).Select(r => (JsonNode)J.RowToJson(r, "params")).ToArray())));

        // ---------- Conversations & messages ----------
        Add(new("conversations.create", "Create a direct or group conversation with participants (principal ids).",
            Sch.Obj(["title", "participants"], ("title", Sch.Str(max: 200)), ("participants", Sch.Arr(Sch.Str())), ("organization_id", Sch.Str()), ("kind", Sch.Enum("", "direct", "group"))),
            Mode.Mutate, Auth.Self, (x, a) =>
            {
                var org = J.Opt(a, "organization_id");
                if (!x.Actor.IsOwner && org != null) x.Require("conversations.create", org);
                var id = Ids.New("cnv");
                Db.Exec(x.C, x.Tx, "INSERT INTO conversations(id,title,kind,organization_id,created_by,created_at) VALUES($i,$t,$k,$o,$c,$n)",
                    ("$i", id), ("$t", J.Req(a, "title")), ("$k", J.Opt(a, "kind") ?? "group"), ("$o", org), ("$c", x.Actor.PrincipalId), ("$n", x.Now));
                var parts = ((JsonArray)a["participants"]!).Select(p => p!.ToString()).Append(x.Actor.PrincipalId).Distinct();
                foreach (var p in parts) { Must(x.C, x.Tx, "principals", p); Db.Exec(x.C, x.Tx, "INSERT OR IGNORE INTO participants VALUES($c,$p)", ("$c", id), ("$p", p)); }
                x.Event("conversation.created", id, org, new JsonObject { ["title"] = J.Req(a, "title") });
                return new JsonObject { ["id"] = id };
            }));
        Add(new("conversations.list", "Conversations you participate in (owner: all).", Sch.Obj([]), Mode.Query, Auth.Self, (x, a) =>
            new JsonArray(Db.Rows(x.C, null, """
                SELECT c.*, (SELECT body FROM messages m WHERE m.conversation_id=c.id ORDER BY seq DESC LIMIT 1) AS last_body,
                  (SELECT created_at FROM messages m WHERE m.conversation_id=c.id ORDER BY seq DESC LIMIT 1) AS last_at,
                  (SELECT group_concat(p.name, ', ') FROM participants pp JOIN principals p ON p.id=pp.principal_id WHERE pp.conversation_id=c.id) AS participant_names
                FROM conversations c WHERE $o=1 OR c.id IN (SELECT conversation_id FROM participants WHERE principal_id=$me) ORDER BY COALESCE(last_at, c.created_at) DESC LIMIT 300
                """, ("$o", x.Actor.IsOwner ? 1 : 0), ("$me", x.Actor.PrincipalId)).Select(r => (JsonNode)J.RowToJson(r)).ToArray())));
        Add(new("conversations.add_participant", "Add a participant to a conversation you belong to.", Sch.Obj(["conversation_id", "principal_id"], ("conversation_id", Sch.Str()), ("principal_id", Sch.Str())),
            Mode.Mutate, Auth.Self, (x, a) =>
            {
                RequireParticipant(x, J.Req(a, "conversation_id")); Must(x.C, x.Tx, "principals", J.Req(a, "principal_id"));
                Db.Exec(x.C, x.Tx, "INSERT OR IGNORE INTO participants VALUES($c,$p)", ("$c", J.Req(a, "conversation_id")), ("$p", J.Req(a, "principal_id")));
                return new JsonObject { ["ok"] = true };
            }));
        Add(new("messages.send", "Send a message as yourself to a conversation (or directly to a principal via to_principal_id). Authorship is the authenticated caller.",
            Sch.Obj(["body"], ("conversation_id", Sch.Str()), ("to_principal_id", Sch.Str()), ("body", Sch.Str(max: 100000)), ("refs", Sch.Arr(Sch.Str(), "artifact/mission/knowledge ids"))),
            Mode.Mutate, Auth.Self, (x, a) =>
            {
                var conv = J.Opt(a, "conversation_id");
                if (conv == null)
                {
                    var to = J.Opt(a, "to_principal_id") ?? throw new DomainException("invalid_argument", "conversation_id or to_principal_id is required");
                    var toName = Db.Scalar(x.C, x.Tx, "SELECT name FROM principals WHERE id=$i", ("$i", to)) as string ?? throw new DomainException("not_found", "Unknown principal", 404);
                    conv = Db.Scalar(x.C, x.Tx, "SELECT c.id FROM conversations c WHERE kind='direct' AND (SELECT COUNT(*) FROM participants WHERE conversation_id=c.id)=2 AND EXISTS(SELECT 1 FROM participants WHERE conversation_id=c.id AND principal_id=$a) AND EXISTS(SELECT 1 FROM participants WHERE conversation_id=c.id AND principal_id=$b) LIMIT 1",
                        ("$a", x.Actor.PrincipalId), ("$b", to)) as string;
                    if (conv == null)
                    {
                        conv = Ids.New("cnv");
                        var me = Db.Scalar(x.C, x.Tx, "SELECT name FROM principals WHERE id=$i", ("$i", x.Actor.PrincipalId)) as string;
                        Db.Exec(x.C, x.Tx, "INSERT INTO conversations(id,title,kind,created_by,created_at) VALUES($i,$t,'direct',$c,$n)", ("$i", conv), ("$t", $"{me} ↔ {toName}"), ("$c", x.Actor.PrincipalId), ("$n", x.Now));
                        Db.Exec(x.C, x.Tx, "INSERT INTO participants VALUES($c,$p)", ("$c", conv), ("$p", x.Actor.PrincipalId));
                        Db.Exec(x.C, x.Tx, "INSERT INTO participants VALUES($c,$p)", ("$c", conv), ("$p", to));
                    }
                }
                return SendMessage(x, conv, J.Req(a, "body"), (a["refs"] as JsonArray) ?? new JsonArray());
            }));
        Add(new("messages.list", "Paginated history. Pass after_seq for newer messages or before_seq for older ones.",
            Sch.Obj(["conversation_id"], ("conversation_id", Sch.Str()), ("after_seq", Sch.Int()), ("before_seq", Sch.Int()), ("limit", Sch.Int())), Mode.Query, Auth.Self, (x, a) =>
            {
                var conv = J.Req(a, "conversation_id"); RequireParticipant(x, conv);
                var limit = Math.Clamp(J.Int(a, "limit", 50), 1, 200);
                var before = a["before_seq"] != null;
                var rows = Db.Rows(x.C, null, $"SELECT m.*, p.name AS sender_name, p.kind AS sender_kind FROM messages m JOIN principals p ON p.id=m.sender_id WHERE conversation_id=$c AND seq > $after AND seq < $before ORDER BY seq {(before ? "DESC" : "ASC")} LIMIT $l",
                    ("$c", conv), ("$after", J.Int(a, "after_seq", 0)), ("$before", J.Int(a, "before_seq", int.MaxValue)), ("$l", limit + 1));
                var items = rows.Select(r => J.RowToJson(r, "refs")).ToList();
                var more = items.Count > limit; if (more) items = items.Take(limit).ToList();
                if (before) items.Reverse();
                return new JsonObject { ["items"] = new JsonArray(items.Select(i => (JsonNode)i).ToArray()), ["has_more"] = more };
            }));
    }

    public static string IssueToken(SqliteConnection c, SqliteTransaction tx, string principal, string label, string now, string? expires = null)
    {
        var raw = "inst_" + Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        Db.Exec(c, tx, "INSERT INTO tokens(id,principal_id,hash,label,created_at,expires_at) VALUES($i,$p,$h,$l,$n,$e)",
            ("$i", Ids.New("tok")), ("$p", principal), ("$h", Ids.Sha256(raw)), ("$l", label), ("$n", now), ("$e", expires));
        return raw;
    }

    private static void RequireParticipant(Ctx x, string conv)
    {
        Must(x.C, x.Tx, "conversations", conv);
        if (x.Actor.IsOwner) return;
        if (Db.Scalar(x.C, x.Tx, "SELECT 1 FROM participants WHERE conversation_id=$c AND principal_id=$p", ("$c", conv), ("$p", x.Actor.PrincipalId)) == null)
            throw new DomainException("forbidden", "Not a participant of this conversation", 403);
    }

    private static JsonObject ConfirmLegacyMessageReceipt(Ctx x, JsonObject args, JsonNode? previous)
    {
        var conv = previous?["conversation_id"]?.GetValue<string>();
        var id = previous?["id"]?.GetValue<string>();
        if (conv is null || id is null) throw MessageRetryConflict();
        RequireParticipant(x, conv);

        var requested = J.Opt(args, "conversation_id");
        if (requested is not null)
        {
            if (!string.Equals(requested, conv, StringComparison.Ordinal)) throw MessageRetryConflict();
        }
        else
        {
            var target = J.Opt(args, "to_principal_id");
            if (target is null || target == x.Actor.PrincipalId || Db.Scalar(x.C, x.Tx, """
                SELECT 1 FROM conversations c WHERE c.id=$c AND kind='direct'
                    AND (SELECT COUNT(*) FROM participants WHERE conversation_id=c.id)=2
                    AND EXISTS(SELECT 1 FROM participants WHERE conversation_id=c.id AND principal_id=$a)
                    AND EXISTS(SELECT 1 FROM participants WHERE conversation_id=c.id AND principal_id=$b)
                """, ("$c", conv), ("$a", x.Actor.PrincipalId), ("$b", target)) is null)
                throw MessageRetryConflict();
        }

        var stored = Db.Row(x.C, x.Tx, "SELECT id,seq,body,refs FROM messages WHERE id=$i AND conversation_id=$c AND sender_id=$s",
            ("$i", id), ("$c", conv), ("$s", x.Actor.PrincipalId)) ?? throw MessageRetryConflict();
        return MessageReceipt(conv, stored, J.Req(args, "body"), J.S(args["refs"] as JsonArray ?? new JsonArray()));
    }

    private static DomainException MessageRetryConflict() =>
        new("idempotency_conflict", "Retry id already used for a different message", 409);

    private static JsonObject MessageReceipt(string conv, Dictionary<string, object?> stored, string body, string refsJson)
    {
        if (!string.Equals(body, (string)stored["body"]!, StringComparison.Ordinal) ||
            !string.Equals(refsJson, (string)stored["refs"]!, StringComparison.Ordinal))
            throw MessageRetryConflict();
        return new JsonObject { ["id"] = (string)stored["id"]!, ["conversation_id"] = conv, ["seq"] = (long)stored["seq"]! };
    }

    // Deliberately narrow: complete acknowledgements only, never questions,
    // approvals, instructions, inline evidence or messages with references.
    private static bool Acknowledgement(string text) =>
        text.Trim().TrimEnd('.', '!').TrimEnd().ToUpperInvariant() is
            "ENTENDIDO" or "RECEBIDO" or "CIENTE" or "COMPREENDIDO" or "OK" or "ACKNOWLEDGED" or "UNDERSTOOD";

    private static bool AckExchange(Ctx x, string run, string room, string chain, string body, JsonArray refs) =>
        refs.Count == 0 && Acknowledgement(body) && Db.Scalar(x.C, x.Tx, """
            SELECT m.body FROM executions e JOIN messages m ON m.id=json_extract(e.checkpoint,'$.input.message_id')
            JOIN principals p ON p.id=m.sender_id AND p.kind='agent'
            WHERE e.id=$run AND e.trigger='message:'||m.id AND m.conversation_id=$room
              AND m.correlation_id=$chain AND m.refs='[]'
            """, ("$run", run), ("$room", room), ("$chain", chain)) is string source && Acknowledgement(source);

    private JsonObject SendMessage(Ctx x, string conv, string body, JsonArray refs)
    {
        RequireParticipant(x, conv);
        if (x.Actor.IsOwner) Db.Exec(x.C, x.Tx, "INSERT OR IGNORE INTO participants VALUES($c,$p)", ("$c", conv), ("$p", x.Actor.PrincipalId));
        var seq = Convert.ToInt64(Db.Scalar(x.C, x.Tx, "UPDATE conversations SET last_seq=last_seq+1 WHERE id=$c RETURNING last_seq", ("$c", conv)));
        var id = Ids.New("msg");
        Db.Exec(x.C, x.Tx, "INSERT INTO messages(id,conversation_id,seq,sender_id,body,refs,correlation_id,created_at) VALUES($i,$c,$s,$p,$b,$r,$co,$t)",
            ("$i", id), ("$c", conv), ("$s", seq), ("$p", x.Actor.PrincipalId), ("$b", body), ("$r", J.S(refs)), ("$co", x.Actor.CorrelationId), ("$t", x.Now));
        x.Event("message.created", id, Db.Scalar(x.C, x.Tx, "SELECT organization_id FROM conversations WHERE id=$c", ("$c", conv)) as string,
            new JsonObject { ["conversation_id"] = conv, ["seq"] = seq, ["sender_id"] = x.Actor.PrincipalId });
        // Keep delivery and its receipt. Suppress only another automatic wake
        // for a repeated question/answer pair in this chain. A different
        // question may legitimately have the same answer.
        if (x.Actor is { Kind: "agent", ExecutionId: { } run, CorrelationId: { } chain, Depth: > 0 } &&
            (AckExchange(x, run, conv, chain, body, refs) || Db.Scalar(x.C, x.Tx, """
                SELECT 1 FROM executions e
                JOIN messages src ON src.id=json_extract(e.checkpoint,'$.input.message_id')
                JOIN principals p ON p.id=src.sender_id AND p.kind='agent'
                JOIN messages prior ON prior.conversation_id=src.conversation_id AND prior.seq<src.seq
                    AND prior.sender_id=src.sender_id AND prior.body=src.body AND prior.refs=src.refs
                JOIN jobs j ON j.dedupe_key='msg:'||prior.id||':'||$sender
                JOIN idempotency i ON i.key=json_extract(j.payload,'$.execution_id')||':final'
                    AND i.command='messages.send' AND i.principal_id=$sender
                JOIN messages answer ON answer.id=json_extract(i.result,'$.id')
                WHERE e.id=$run AND e.trigger='message:'||src.id AND src.conversation_id=$room
                  AND src.correlation_id=$chain AND prior.correlation_id=$chain
                  AND answer.conversation_id=$room AND answer.correlation_id=$chain
                  AND answer.sender_id=$sender AND answer.body=$body AND answer.refs=$refs
                  AND prior.seq>COALESCE((
                      SELECT h.seq FROM messages h JOIN principals who ON who.id=h.sender_id
                      WHERE h.conversation_id=$room AND who.kind='human' ORDER BY h.seq DESC LIMIT 1
                  ),0)
                LIMIT 1
                """, ("$room", conv), ("$sender", x.Actor.PrincipalId), ("$chain", chain),
                ("$body", body), ("$refs", J.S(refs)), ("$run", run)) != null))
        {
            LogExec(x.C, x.Tx!, run, "message_echo_stopped", new JsonObject { ["message_id"] = id }, x.Now);
            return new JsonObject { ["id"] = id, ["conversation_id"] = conv, ["seq"] = seq };
        }
        // Message trigger: wake each agent participant (not the sender) whose policy allows it. No broadcast of the whole conversation.
        foreach (var r in Db.Rows(x.C, x.Tx, "SELECT a.id, a.activation FROM participants p JOIN agents a ON a.id=p.principal_id WHERE p.conversation_id=$c AND a.id!=$me AND a.state='active'", ("$c", conv), ("$me", x.Actor.PrincipalId)))
        {
            if (!J.Bool(J.O(r["activation"] as string), "on_message", true)) continue;
            var input = new JsonObject { ["conversation_id"] = conv, ["message_id"] = id };
            if (!AdmitMessage(x, (string)r["id"]!, conv, input)) continue;
            try { EnqueueRun(x, (string)r["id"]!, null, $"message:{id}", input, dedupe: $"msg:{id}:{r["id"]}"); }
            catch (DomainException ex) when (x.Actor.ExecutionId != null && ex.Code is "chain_limit" or "fanout_limit")
            {
                // Both checks precede any enqueue write. Delivery succeeded even
                // though this execution cannot start additional work.
                LogExec(x.C, x.Tx!, x.Actor.ExecutionId, "message_wake_skipped",
                    new JsonObject { ["message_id"] = id, ["reason"] = ex.Code }, x.Now);
                break;
            }
        }
        return new JsonObject { ["id"] = id, ["conversation_id"] = conv, ["seq"] = seq };
    }

    internal static string? OrgFromAny(SqliteConnection c, SqliteTransaction? tx, string? id)
    {
        if (id == null) return null;
        if (id.StartsWith("org_")) return id;
        if (id.StartsWith("agt_")) return OrgOf(c, tx, "agents", id, "home_org_id");
        if (id.StartsWith("mis_")) return OrgOf(c, tx, "missions", id);
        return null;
    }

    private static JsonObject OrgJson(SqliteConnection c, SqliteTransaction? tx, Dictionary<string, object?> r)
    {
        var o = J.RowToJson(r, "metadata");
        o["child_count"] = Convert.ToInt64(Db.Scalar(c, tx, "SELECT COUNT(*) FROM organizations WHERE parent_id=$i AND state!='archived'", ("$i", r["id"])));
        o["agent_count"] = Convert.ToInt64(Db.Scalar(c, tx, "SELECT COUNT(DISTINCT principal_id) FROM memberships m JOIN principals p ON p.id=m.principal_id WHERE organization_id=$i AND p.kind='agent'", ("$i", r["id"])));
        return o;
    }
    internal static JsonObject GetOrg(SqliteConnection c, SqliteTransaction? tx, string id) => OrgJson(c, tx, Must(c, tx, "organizations", id));

    internal static JsonObject GetAgent(SqliteConnection c, SqliteTransaction? tx, string id)
    {
        var r = Db.Row(c, tx, "SELECT a.*, p.name, p.kind FROM agents a JOIN principals p ON p.id=a.id WHERE a.id=$i", ("$i", id)) ?? throw new DomainException("not_found", $"agent '{id}' not found", 404);
        return J.RowToJson(r, "tools", "activation");
    }
}
