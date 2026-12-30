using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Institution.Core.Storage;
using Microsoft.Data.Sqlite;

namespace Institution.Core.Application;

public sealed partial class Platform
{
    /// <summary>Live cancellation handles for runs currently executing in this process.</summary>
    public ConcurrentDictionary<string, CancellationTokenSource> Running { get; } = new();

    public static readonly string[] OpenMissionStates = ["open", "ready", "in_progress", "waiting_dependency", "waiting_approval", "blocked", "review"];

    // Same transaction as the command, including local management. A change of
    // title, status or assignee must never produce a new instruction revision.
    private static void RecordGuidance(Ctx x,string mission,string text)
    {
        Db.Exec(x.C,x.Tx,"""
            INSERT INTO mission_guidance(mission_id,revision,content,author_id,changed_at)
            SELECT $id,COALESCE(MAX(revision),0)+1,$text,$actor,$at FROM mission_guidance WHERE mission_id=$id
            """,("$id",mission),("$text",text),("$actor",x.Actor.PrincipalId),("$at",x.Now));
    }

    private void RegisterWork()
    {
        Add(new("goals.create", "Create a goal (continuous or finite purpose) for an organization.", Sch.Obj(["title"], ("title", Sch.Str(max: 300)), ("description", Sch.Str()), ("organization_id", Sch.Str()), ("priority", Sch.Int())),
            Mode.Mutate, Auth.Grant, (x, a) =>
            {
                var id = Ids.New("gol");
                Db.Exec(x.C, x.Tx, "INSERT INTO goals(id,organization_id,title,description,priority,created_by,created_at) VALUES($i,$o,$t,$d,$p,$c,$n)",
                    ("$i", id), ("$o", J.Opt(a, "organization_id")), ("$t", J.Req(a, "title")), ("$d", J.Opt(a, "description") ?? ""), ("$p", J.Int(a, "priority", 0)), ("$c", x.Actor.PrincipalId), ("$n", x.Now));
                x.Event("goal.created", id, J.Opt(a, "organization_id"), new JsonObject { ["title"] = J.Req(a, "title") });
                return new JsonObject { ["id"] = id };
            }, (c, tx, a) => J.Opt(a, "organization_id")));
        Add(new("goals.list", "List goals.", Sch.Obj([], ("organization_id", Sch.Str())), Mode.Query, Auth.Self, (x, a) =>
            new JsonArray(Db.Rows(x.C, null, "SELECT * FROM goals WHERE ($o IS NULL OR organization_id=$o) ORDER BY priority DESC, created_at", ("$o", J.Opt(a, "organization_id")))
                .Where(r => x.Allowed("goals.read", r["organization_id"] as string)).Select(r => (JsonNode)J.RowToJson(r)).ToArray())));

        Add(new("missions.create", "Create a mission (unit of work) with acceptance criteria, optional assignee and dependencies.",
            Sch.Obj(["title"], ("title", Sch.Str(max: 300)), ("description", Sch.Str(max: 50000)), ("organization_id", Sch.Str()), ("goal_id", Sch.Str()), ("parent_id", Sch.Str()),
                ("acceptance", Sch.Str(max: 10000)), ("requires_evidence", Sch.Bool()), ("requires_human_acceptance", Sch.Bool()), ("assignee_id", Sch.Str()), ("priority", Sch.Int()),
                ("due_at", Sch.Str()), ("depends_on", Sch.Arr(Sch.Str()))),
            Mode.Mutate, Auth.Grant, (x, a) =>
            {
                var id = Ids.New("mis"); var org = J.Opt(a, "organization_id");
                if (org != null) Must(x.C, x.Tx, "organizations", org);
                Db.Exec(x.C, x.Tx, """
                    INSERT INTO missions(id,organization_id,goal_id,parent_id,title,description,acceptance,requires_evidence,requires_human_acceptance,priority,due_at,created_by,created_at,updated_at)
                    VALUES($i,$o,$g,$p,$t,$d,$ac,$re,$rh,$pr,$du,$c,$n,$n)
                    """, ("$i", id), ("$o", org), ("$g", J.Opt(a, "goal_id")), ("$p", J.Opt(a, "parent_id")), ("$t", J.Req(a, "title")), ("$d", J.Opt(a, "description") ?? ""),
                    ("$ac", J.Opt(a, "acceptance") ?? ""), ("$re", J.Bool(a, "requires_evidence") ? 1 : 0), ("$rh", J.Bool(a, "requires_human_acceptance") ? 1 : 0), ("$pr", J.Int(a, "priority", 0)),
                    ("$du", J.Opt(a, "due_at")), ("$c", x.Actor.PrincipalId), ("$n", x.Now));
                foreach (var d in (a["depends_on"] as JsonArray) ?? []) AddDependency(x, id, d!.ToString());
                if (J.Opt(a,"description") is {Length:>0} initial) RecordGuidance(x,id,initial);
                x.Event("mission.created", id, org, new JsonObject { ["title"] = J.Req(a, "title") });
                if (J.Opt(a, "assignee_id") is string who) Assign(x, id, who);
                else Refresh(x, id);
                return VisibleMission(x, GetMission(x.C, x.Tx, id));
            }, (c, tx, a) => J.Opt(a, "organization_id")));
        Add(new("missions.assign", "Assign (or delegate) a mission to a principal. Assigning across organizations requires authority in both.",
            Sch.Obj(["id", "assignee_id"], ("id", Sch.Str()), ("assignee_id", Sch.Str())), Mode.Mutate, Auth.Grant, (x, a) =>
            {
                var row = Must(x.C, x.Tx, "missions", J.Req(a, "id")); CheckVersion(row, a);
                Assign(x, J.Req(a, "id"), J.Req(a, "assignee_id"));
                return VisibleMission(x, GetMission(x.C, x.Tx, J.Req(a, "id")));
            }, (c, tx, a) => OrgOf(c, tx, "missions", J.Opt(a, "id") ?? "")));
        Add(new("missions.update", "Edit title, description, acceptance, priority, due date.", Sch.Obj(["id"], ("id", Sch.Str()), ("title", Sch.Str(max: 300)), ("description", Sch.Str(max: 50000)),
            ("acceptance", Sch.Str(max: 10000)), ("priority", Sch.Int()), ("due_at", Sch.Str())), Mode.Mutate, Auth.Grant, (x, a) =>
            {
                var row = Must(x.C, x.Tx, "missions", J.Req(a, "id")); CheckVersion(row, a);
                Db.Exec(x.C, x.Tx, "UPDATE missions SET title=COALESCE($t,title), description=COALESCE($d,description), acceptance=COALESCE($ac,acceptance), priority=COALESCE($p,priority), due_at=COALESCE($du,due_at), updated_at=$n, version=version+1 WHERE id=$i",
                    ("$t", J.Opt(a, "title")), ("$d", J.Opt(a, "description")), ("$ac", J.Opt(a, "acceptance")), ("$p", a["priority"] is null ? null : J.Int(a, "priority", 0)), ("$du", J.Opt(a, "due_at")), ("$n", x.Now), ("$i", row["id"]));
                if (J.Opt(a,"description") is {} text && text!=row["description"] as string)
                    RecordGuidance(x,(string)row["id"]!,text);
                x.Event("mission.updated", (string)row["id"]!, row["organization_id"] as string, new JsonObject());
                return VisibleMission(x, GetMission(x.C, x.Tx, (string)row["id"]!));
            }, (c, tx, a) => OrgOf(c, tx, "missions", J.Opt(a, "id") ?? "")));
        Add(new("missions.add_dependency", "Mission 'id' depends on 'depends_on'. Cycles are rejected.", Sch.Obj(["id", "depends_on"], ("id", Sch.Str()), ("depends_on", Sch.Str())), Mode.Mutate, Auth.Grant, (x, a) =>
        {
            var id = J.Req(a, "id");
            // A review can keep its state while the plan it covers changes.
            if (AddDependency(x, id, J.Req(a, "depends_on"), a))
            {
                Db.Exec(x.C, x.Tx, "UPDATE missions SET version=version+1, updated_at=$n WHERE id=$i", ("$n", x.Now), ("$i", id));
                Refresh(x, id);
            }
            return VisibleMission(x, GetMission(x.C, x.Tx, J.Req(a, "id")));
        }, (c, tx, a) => OrgOf(c, tx, "missions", J.Opt(a, "id") ?? "")));
        Add(new("missions.cancel", "Cancel a mission and its running executions.", Sch.Obj(["id"], ("id", Sch.Str()), ("reason", Sch.Str(max: 2000))), Mode.Mutate, Auth.Grant, (x, a) =>
        {
            var row = Must(x.C, x.Tx, "missions", J.Req(a, "id")); CheckVersion(row, a);
            if (!OpenMissionStates.Contains((string)row["state"]!)) throw new DomainException("invalid_transition", $"Mission is {row["state"]}", 409);
            SetMissionState(x, (string)row["id"]!, "cancelled", J.Opt(a, "reason"));
            foreach (var e in Db.Rows(x.C, x.Tx, "SELECT id FROM executions WHERE mission_id=$m AND state IN ('queued','acquired','running','waiting')", ("$m", row["id"])))
                CancelExecution(x, (string)e["id"]!, "mission cancelled");
            return VisibleMission(x, GetMission(x.C, x.Tx, (string)row["id"]!));
        }, (c, tx, a) => OrgOf(c, tx, "missions", J.Opt(a, "id") ?? "")));
        Add(new("missions.submit", "Assignee submits a result with evidence (artifact ids, URLs). Completes the mission or sends it to review.",
            Sch.Obj(["id", "result"], ("id", Sch.Str()), ("result", Sch.Str(max: 50000)), ("evidence", Sch.Arr(Sch.Str()))), Mode.Mutate, Auth.Self, (x, a) =>
            {
                var row = Must(x.C, x.Tx, "missions", J.Req(a, "id"));
                if (row["assignee_id"] as string != x.Actor.PrincipalId) x.Require("missions.submit", row["organization_id"] as string);
                if (!OpenMissionStates.Contains((string)row["state"]!) || (string)row["state"]! == "waiting_dependency") throw new DomainException("invalid_transition", $"Mission is {row["state"]}", 409);
                RequireDependenciesDone(x, (string)row["id"]!);
                var ev = (a["evidence"] as JsonArray) ?? new JsonArray();
                if ((long)row["requires_evidence"]! == 1 && ev.Count == 0) throw new DomainException("evidence_required", "This mission requires evidence", 422);
                RequireEvidenceAccess(x, (string)row["id"]!, ev);
                Db.Exec(x.C, x.Tx, "UPDATE missions SET result=$r, evidence=$e, updated_at=$n, version=version+1 WHERE id=$i", ("$r", J.Req(a, "result")), ("$e", J.S(ev)), ("$n", x.Now), ("$i", row["id"]));
                SetMissionState(x, (string)row["id"]!, (long)row["requires_human_acceptance"]! == 1 ? "review" : "done", null);
                return VisibleMission(x, GetMission(x.C, x.Tx, (string)row["id"]!));
            }));
        Add(new("missions.review", "Accept or reject a submitted mission. Rejection returns it to the assignee with feedback.",
            Sch.Obj(["id", "decision"], ("id", Sch.Str()), ("decision", Sch.Enum("", "accept", "reject")), ("feedback", Sch.Str(max: 10000))), Mode.Mutate, Auth.Grant, (x, a) =>
            {
                var row = Must(x.C, x.Tx, "missions", J.Req(a, "id")); CheckVersion(row, a);
                if ((string)row["state"]! != "review") throw new DomainException("invalid_transition", "Mission is not in review", 409);
                if ((long)row["requires_human_acceptance"]! == 1 && Db.Scalar(x.C, x.Tx, "SELECT kind FROM principals WHERE id=$i", ("$i", x.Actor.PrincipalId)) as string != "human")
                    throw new DomainException("human_acceptance_required", "This mission requires acceptance by a human", 403);
                if (row["assignee_id"] as string == x.Actor.PrincipalId) throw new DomainException("forbidden", "The assignee cannot review its own delivery", 403);
                if (J.Req(a, "decision") == "accept")
                {
                    RequireDependenciesDone(x, (string)row["id"]!);
                    RequireEvidenceAccess(x, (string)row["id"]!, J.A(row["evidence"] as string));
                    SetMissionState(x, (string)row["id"]!, "done", J.Opt(a, "feedback"));
                }
                else
                {
                    SetMissionState(x, (string)row["id"]!, "in_progress", J.Opt(a, "feedback"));
                    if (row["assignee_id"] is string asg && asg.StartsWith("agt_"))
                        EnqueueRun(x, asg, (string)row["id"]!, "mission.rejected", new JsonObject { ["feedback"] = J.Opt(a, "feedback") });
                    // Hold the original correction (including feedback) before the job becomes visible.
                    Refresh(x, (string)row["id"]!);
                }
                return VisibleMission(x, GetMission(x.C, x.Tx, (string)row["id"]!));
            }, (c, tx, a) => OrgOf(c, tx, "missions", J.Opt(a, "id") ?? "")));
        Add(new("missions.list", "List missions you can see; filter by state, assignee, organization.",
            Sch.Obj([], ("state", Sch.Str()), ("assignee_id", Sch.Str()), ("organization_id", Sch.Str()), ("open_only", Sch.Bool()), ("q", Sch.Str(max: 200)), ("limit", Sch.Int())), Mode.Query, Auth.Self, (x, a) =>
            {
                var rows = Db.Rows(x.C, null, $"""
                    SELECT m.*, p.name AS assignee_name, o.name AS organization_name FROM missions m LEFT JOIN principals p ON p.id=m.assignee_id LEFT JOIN organizations o ON o.id=m.organization_id
                    WHERE ($s IS NULL OR m.state=$s) AND ($a IS NULL OR m.assignee_id=$a) AND ($o IS NULL OR m.organization_id=$o) AND ($q IS NULL OR m.title LIKE $ql)
                    {(J.Bool(a, "open_only") ? "AND m.state NOT IN ('done','failed','cancelled')" : "")}
                    ORDER BY CASE WHEN m.state IN ('done','cancelled','failed') THEN 1 ELSE 0 END, m.priority DESC, m.updated_at DESC LIMIT $l
                    """, ("$s", J.Opt(a, "state")), ("$a", J.Opt(a, "assignee_id")), ("$o", J.Opt(a, "organization_id")), ("$q", J.Opt(a, "q")), ("$ql", "%" + J.Opt(a, "q") + "%"), ("$l", Math.Clamp(J.Int(a, "limit", 200), 1, 1000)));
                return new JsonArray(rows.Where(r => r["assignee_id"] as string == x.Actor.PrincipalId || r["created_by"] as string == x.Actor.PrincipalId || x.Allowed("missions.read", r["organization_id"] as string))
                    .Select(r => (JsonNode)VisibleMission(x, J.RowToJson(r, "evidence"))).ToArray());
            }));
        Add(new("missions.get", "Mission details with dependencies, executions and artifacts.", Sch.Obj(["id"], ("id", Sch.Str())), Mode.Query, Auth.Self, (x, a) =>
        {
            var m = GetMission(x.C, null, J.Req(a, "id"));
            if (m["assignee_id"]?.ToString() != x.Actor.PrincipalId && m["created_by"]?.ToString() != x.Actor.PrincipalId) x.Require("missions.read", m["organization_id"]?.ToString());
            m["executions"] = new JsonArray(Db.Rows(x.C, null, "SELECT e.id, e.agent_id, p.name AS agent_name, e.state, e.wait_reason, e.step, e.trigger, e.created_at, e.updated_at, e.usage FROM executions e JOIN principals p ON p.id=e.agent_id WHERE e.mission_id=$i ORDER BY e.created_at DESC LIMIT 50", ("$i", J.Req(a, "id"))).Select(r => (JsonNode)J.RowToJson(r, "usage")).ToArray());
            // Sub-missions the team created under this one (status of delegated work at a glance).
            m["children"] = new JsonArray(Db.Rows(x.C, null, "SELECT m.id, m.title, m.state, m.assignee_id, p.name AS assignee_name, m.updated_at FROM missions m LEFT JOIN principals p ON p.id=m.assignee_id WHERE m.parent_id=$i ORDER BY m.created_at", ("$i", J.Req(a, "id"))).Select(r => (JsonNode)J.RowToJson(r)).ToArray());
            m["artifacts"] = new JsonArray(Db.Rows(x.C, null, "SELECT id, name, version, sha256, size, media_type, source FROM artifacts WHERE mission_id=$i ORDER BY created_at", ("$i", J.Req(a, "id"))).Select(r => (JsonNode)J.RowToJson(r)).ToArray());
            return VisibleMission(x, m);
        }));

        // ---------- Executions ----------
        Add(new("executions.start", "Start a run of an agent now with a prompt (manual activation).", Sch.Obj(["agent_id", "prompt"], ("agent_id", Sch.Str()), ("prompt", Sch.Str(max: 50000)), ("mission_id", Sch.Str())),
            Mode.Mutate, Auth.Grant, (x, a) => new JsonObject { ["execution_id"] = EnqueueRun(x, J.Req(a, "agent_id"), J.Opt(a, "mission_id"), "manual", new JsonObject { ["prompt"] = J.Req(a, "prompt") }) },
            (c, tx, a) => OrgOf(c, tx, "agents", J.Opt(a, "agent_id") ?? "", "home_org_id")));
        Add(new("executions.cancel", "Cancel a run: stops dispatch and terminates its subprocesses.", Sch.Obj(["id"], ("id", Sch.Str())), Mode.Mutate, Auth.Grant, (x, a) =>
        {
            CancelExecution(x, J.Req(a, "id"), "cancelled by " + x.Actor.PrincipalId);
            return new JsonObject { ["cancelled"] = true };
        }, (c, tx, a) => OrgOf(c, tx, "agents", Db.Scalar(c, tx, "SELECT agent_id FROM executions WHERE id=$i", ("$i", J.Opt(a, "id"))) as string ?? "", "home_org_id")));
        Add(new("executions.list", "Recent runs (filter by agent, state).", Sch.Obj([], ("agent_id", Sch.Str()), ("state", Sch.Str()), ("limit", Sch.Int())), Mode.Query, Auth.Self, (x, a) =>
            new JsonArray(Db.Rows(x.C, null, "SELECT e.id, e.agent_id, p.name AS agent_name, e.mission_id, e.trigger, e.state, e.wait_reason, e.step, e.error, e.usage, e.created_at, e.updated_at FROM executions e JOIN principals p ON p.id=e.agent_id WHERE ($a IS NULL OR e.agent_id=$a) AND ($s IS NULL OR e.state=$s) ORDER BY e.created_at DESC LIMIT $l",
                ("$a", J.Opt(a, "agent_id")), ("$s", J.Opt(a, "state")), ("$l", Math.Clamp(J.Int(a, "limit", 100), 1, 500)))
                .Where(r => r["agent_id"] as string == x.Actor.PrincipalId || x.Allowed("executions.read", OrgOf(x.C, null, "agents", (string)r["agent_id"]!, "home_org_id")))
                .Select(r => (JsonNode)J.RowToJson(r, "usage")).ToArray())));
        Add(new("executions.log", "Public log of a run: model calls, tool calls, results, decisions (no hidden reasoning). Paginated by after_id.",
            Sch.Obj(["id"], ("id", Sch.Str()), ("after_id", Sch.Int()), ("limit", Sch.Int())), Mode.Query, Auth.Self, (x, a) =>
            {
                var e = Must(x.C, null, "executions", J.Req(a, "id"));
                if (e["agent_id"] as string != x.Actor.PrincipalId) x.Require("executions.read", OrgOf(x.C, null, "agents", (string)e["agent_id"]!, "home_org_id"));
                var head = J.RowToJson(e, "usage");
                head.Remove("checkpoint");
                head["log"] = new JsonArray(Db.Rows(x.C, null, "SELECT id, kind, data, at FROM exec_log WHERE execution_id=$i AND id>$after ORDER BY id LIMIT $l", ("$i", e["id"]), ("$after", J.Int(a, "after_id", 0)), ("$l", Math.Clamp(J.Int(a, "limit", 200), 1, 1000)))
                    .Select(r => (JsonNode)J.RowToJson(r, "data")).ToArray());
                return head;
            }));

        // ---------- Triggers & events ----------
        Add(new("triggers.create", "Wake an agent on a schedule ('interval' seconds >= 60, 'daily' HH:mm UTC) or on an event type ('event', e.g. 'mission.done').",
            Sch.Obj(["agent_id", "kind", "spec", "prompt"], ("agent_id", Sch.Str()), ("kind", Sch.Enum("", "interval", "daily", "event")), ("spec", Sch.Str(max: 120)), ("prompt", Sch.Str(max: 10000))),
            Mode.Mutate, Auth.Grant, (x, a) =>
            {
                Must(x.C, x.Tx, "agents", J.Req(a, "agent_id"));
                var kind = J.Req(a, "kind"); var spec = J.Req(a, "spec");
                var next = Scheduling.Next(kind, spec, Clock.Now);
                var id = Ids.New("trg");
                Db.Exec(x.C, x.Tx, "INSERT INTO triggers(id,agent_id,kind,spec,prompt,next_at,created_by,created_at) VALUES($i,$a,$k,$s,$p,$nx,$c,$n)",
                    ("$i", id), ("$a", J.Req(a, "agent_id")), ("$k", kind), ("$s", spec), ("$p", J.Req(a, "prompt")), ("$nx", next is null ? null : Ids.Ts(next.Value)), ("$c", x.Actor.PrincipalId), ("$n", x.Now));
                x.Event("trigger.created", id, null, new JsonObject { ["kind"] = kind, ["spec"] = spec });
                return new JsonObject { ["id"] = id, ["next_at"] = next is null ? null : Ids.Ts(next.Value) };
            }, (c, tx, a) => OrgOf(c, tx, "agents", J.Opt(a, "agent_id") ?? "", "home_org_id")));
        Add(new("triggers.set_enabled", "Enable or disable a trigger.", Sch.Obj(["id", "enabled"], ("id", Sch.Str()), ("enabled", Sch.Bool())), Mode.Mutate, Auth.Grant, (x, a) =>
        {
            var t = Must(x.C, x.Tx, "triggers", J.Req(a, "id"));
            var en = J.Bool(a, "enabled");
            var next = en ? Scheduling.Next((string)t["kind"]!, (string)t["spec"]!, Clock.Now) : null;
            Db.Exec(x.C, x.Tx, "UPDATE triggers SET enabled=$e, next_at=$nx, version=version+1 WHERE id=$i", ("$e", en ? 1 : 0), ("$nx", next is null ? null : Ids.Ts(next.Value)), ("$i", t["id"]));
            return new JsonObject { ["enabled"] = en };
        }, (c, tx, a) => OrgOf(c, tx, "agents", Db.Scalar(c, tx, "SELECT agent_id FROM triggers WHERE id=$i", ("$i", J.Opt(a, "id"))) as string ?? "", "home_org_id")));
        Add(new("triggers.list", "List triggers.", Sch.Obj([], ("agent_id", Sch.Str())), Mode.Query, Auth.Self, (x, a) =>
            new JsonArray(Db.Rows(x.C, null, "SELECT t.*, p.name AS agent_name FROM triggers t JOIN principals p ON p.id=t.agent_id WHERE ($a IS NULL OR agent_id=$a) ORDER BY created_at DESC", ("$a", J.Opt(a, "agent_id")))
                .Where(r => r["agent_id"] as string == x.Actor.PrincipalId || x.Allowed("triggers.read", OrgOf(x.C, null, "agents", (string)r["agent_id"]!, "home_org_id")))
                .Select(r => (JsonNode)J.RowToJson(r)).ToArray())));
        Add(new("events.emit", "Record an explicit institutional event (type + payload); event triggers may react to it.",
            Sch.Obj(["type"], ("type", Sch.Str(max: 120)), ("organization_id", Sch.Str()), ("payload", Sch.Any())), Mode.Mutate, Auth.Grant, (x, a) =>
            {
                var type = J.Req(a, "type");
                if (!type.StartsWith("custom.")) type = "custom." + type;
                var seq = x.Event(type, null, J.Opt(a, "organization_id"), a["payload"]?.DeepClone() ?? new JsonObject());
                return new JsonObject { ["seq"] = seq, ["type"] = type };
            }, (c, tx, a) => J.Opt(a, "organization_id")));
        Add(new("events.list", "Institutional event stream (owner), after a cursor.", Sch.Obj([], ("after", Sch.Int()), ("limit", Sch.Int())), Mode.Query, Auth.Owner, (x, a) =>
            new JsonArray(Db.Rows(x.C, null, "SELECT * FROM events WHERE seq>$a ORDER BY seq LIMIT $l", ("$a", J.Int(a, "after", 0)), ("$l", Math.Clamp(J.Int(a, "limit", 200), 1, 1000))).Select(r => (JsonNode)J.RowToJson(r, "payload")).ToArray()), AgentTool: false));
        Add(new("audit.list", "Append-only audit trail (owner).", Sch.Obj([], ("before", Sch.Int()), ("limit", Sch.Int()), ("actor_id", Sch.Str())), Mode.Query, Auth.Owner, (x, a) =>
            new JsonArray(Db.Rows(x.C, null, "SELECT a.*, p.name AS actor_name FROM audit a LEFT JOIN principals p ON p.id=a.actor_id WHERE seq<$b AND ($ac IS NULL OR actor_id=$ac) ORDER BY seq DESC LIMIT $l",
                ("$b", J.Int(a, "before", int.MaxValue)), ("$ac", J.Opt(a, "actor_id")), ("$l", Math.Clamp(J.Int(a, "limit", 100), 1, 500))).Select(r => (JsonNode)J.RowToJson(r, "params")).ToArray()), AgentTool: false));
    }

    // ---------------- Mission helpers ----------------
    // A fresh assignment creates a fresh effect ledger. An earlier external
    // intent cannot be resolved by changing the assignee or cancelling a job.
    public static bool UncertainMissionEffect(Ctx x,string mission)
    {
        if (Db.Scalar(x.C,x.Tx,"""
            SELECT 1 FROM executions e WHERE e.mission_id=$m AND (
              EXISTS(SELECT 1 FROM json_each(e.checkpoint,'$.effects') f
                     WHERE json_extract(f.value,'$.status')='indeterminate')
              OR EXISTS(SELECT 1 FROM events t WHERE t.subject_id=e.id AND t.type='execution.reconcile_required'))
            LIMIT 1
            """,("$m",mission))!=null) return true;
        foreach(var call in Db.Rows(x.C,x.Tx,"""
            SELECT json_extract(p.value,'$.fn') AS fn FROM executions e,json_each(e.checkpoint,'$.pending') p
            WHERE e.mission_id=$m AND json_extract(p.value,'$.state')='started'
            """,("$m",mission)))
        {
            if(call["fn"] is not string fn || !x.P.Commands.TryGetValue(fn.Replace("__","."),out var command)
                || command.Mode==Mode.External) return true;
        }
        return false;
    }

    private static bool PriorMissionOutput(Ctx x,string mission) =>
        Db.Scalar(x.C,x.Tx,"""
            SELECT 1 FROM executions e JOIN artifacts a ON a.source='principal:'||e.agent_id||'/exec:'||e.id
            WHERE e.mission_id=$m AND e.state IN ('failed','cancelled','waiting','running','queued','acquired')
            LIMIT 1
            """,("$m",mission))!=null;

    private static DomainException NeedsReconciliation() =>
        new("reconciliation_required","Review the prior mission effect before starting new work",409);

    private void Assign(Ctx x, string missionId, string assignee)
    {
        var m = Must(x.C, x.Tx, "missions", missionId);
        if (m["state"] is "review" or "done" or "cancelled")
            throw new DomainException("invalid_transition", "Cannot change the assignee of a submitted or closed mission", 409);
        var p = Must(x.C, x.Tx, "principals", assignee);
        if (UncertainMissionEffect(x,missionId))
            throw NeedsReconciliation();
        if ((string)p["kind"]! == "agent")
        {
            var home = OrgOf(x.C, x.Tx, "agents", assignee, "home_org_id");
            var morg = m["organization_id"] as string;
            // Cross-organization delegation needs explicit authority in the assignee's organization too.
            if (home != null && (morg == null || !Authz.Ancestors(x.C, x.Tx, home).Contains(morg))) x.Require("missions.assign", home);
        }
        var prev = (string)m["state"]!;
        var prevAssignee = m["assignee_id"] as string;
        if (prev == "blocked" && p["kind"] is "agent")
            Authz.EnsureActive(x.C, x.Tx, new Actor(assignee, false, "agent"));
        if (prevAssignee == assignee && prev == "ready" && PendingActivation(x, missionId, assignee) != null)
            return; // Repeating a live assignment must not create a new version and wake.
        if (p["kind"] is "agent" && PriorMissionOutput(x,missionId))
        {
            // A provider pause may continue its own checkpoint. Never dispatch a fresh run.
            if (prevAssignee==assignee && prev=="blocked" && x.Actor.Kind=="human")
            {
                var waiting=Db.Rows(x.C,x.Tx,$"""
                    SELECT e.id FROM executions e WHERE e.mission_id=$m AND e.agent_id=$a AND {SameAssignment}
                      AND e.state='waiting' AND e.wait_reason GLOB 'provider_*'
                      AND NOT EXISTS (SELECT 1 FROM executions other WHERE other.mission_id=e.mission_id
                          AND other.id<>e.id AND other.state IN ('waiting','queued','acquired','running'))
                    """,("$m",missionId),("$a",assignee));
                if(waiting.Count==1)
                {
                    var id=(string)waiting[0]["id"]!;
                    ResumeExecution(x.C,x.Tx!,id,"provider recovery");
                    if(Db.Scalar(x.C,x.Tx,"SELECT state FROM executions WHERE id=$i",("$i",id)) is "queued") return;
                }
            }
            throw NeedsReconciliation();
        }
        if (prevAssignee != null && prevAssignee != assignee)
            foreach (var run in UnstartedActivations(x, missionId, prevAssignee))
                CancelExecution(x, run, "mission reassigned");
        Db.Exec(x.C, x.Tx, "UPDATE missions SET assignee_id=$a, updated_at=$n, version=version+1 WHERE id=$i", ("$a", assignee), ("$n", x.Now), ("$i", missionId));
        x.Event("mission.assigned", missionId, m["organization_id"] as string, new JsonObject { ["assignee_id"] = assignee });
        // Reassignment after failure/block reopens from preserved progress (checkpoint stays on prior executions).
        // Resume only the waiting run of the same assignee; a different agent gets a fresh wake via Refresh.
        if (prev is "failed" or "blocked" or "waiting_approval")
        {
            if (prevAssignee == assignee)
            {
                var waiting = Db.Rows(x.C, x.Tx, $"SELECT id FROM executions e WHERE mission_id=$m AND state='waiting' AND agent_id=$a AND {SameAssignment}", ("$m", missionId), ("$a", assignee));
                if (waiting.Count > 0)
                {
                    foreach (var e in waiting) ResumeExecution(x.C, x.Tx!, (string)e["id"]!, "mission reassigned", replan: x.Actor.Kind == "human");
                }
                else
                {
                    SetMissionState(x, missionId, "ready", "reassigned after " + prev);
                    Db.Exec(x.C, x.Tx, "UPDATE missions SET result=NULL WHERE id=$i", ("$i", missionId));
                }
            }
            else
            {
                foreach (var e in Db.Rows(x.C, x.Tx, "SELECT id FROM executions WHERE mission_id=$m AND state='waiting'", ("$m", missionId)))
                    CancelExecution(x, (string)e["id"]!, "mission reassigned to " + assignee);
                SetMissionState(x, missionId, "ready", "reassigned after " + prev);
                Db.Exec(x.C, x.Tx, "UPDATE missions SET result=NULL WHERE id=$i", ("$i", missionId));
            }
        }
        Refresh(x, missionId, wake: true);
    }

    // A reference never grants access. Standalone organization files can be shared,
    // but a mission attachment stays with that mission even within the same team.
    private bool CanUseEvidence(Ctx x, string mission, string reference)
    {
        if (!reference.StartsWith("art_", StringComparison.Ordinal)) return true;
        var file = Db.Row(x.C, x.Tx, """
            SELECT a.owner_id,a.mission_id,a.organization_id FROM artifacts a JOIN missions m ON m.id=$m
            WHERE a.id=$id AND a.organization_id IS m.organization_id
              AND (a.mission_id=m.id OR (a.mission_id IS NULL AND m.organization_id IS NOT NULL))
            """, ("$m", mission), ("$id", reference));
        return file != null && CanReadArtifact(x, file);
    }

    private void RequireEvidenceAccess(Ctx x, string mission, JsonArray evidence)
    {
        if (evidence.Any(e => !CanUseEvidence(x, mission, e!.ToString())))
            throw new DomainException("invalid_evidence", "Evidence unavailable for this mission", 422);
    }

    // Redact only the returned projection. Preserve the original material and receipt.
    private JsonObject VisibleMission(Ctx x, JsonObject mission)
    {
        if (mission["evidence"] is JsonArray evidence &&
            evidence.Any(e => !CanUseEvidence(x, mission["id"]!.ToString(), e!.ToString())))
        {
            mission["evidence"] = new JsonArray();
            mission["result"] = null;
        }
        return mission;
    }

    private bool AddDependency(Ctx x, string id, string dep, JsonObject? change = null)
    {
        var mission = Must(x.C, x.Tx, "missions", id);
        if (change != null) CheckVersion(mission, change);
        if (!OpenMissionStates.Contains((string)mission["state"]!))
            throw new DomainException("invalid_transition", "Cannot change dependencies of a closed mission", 409);
        Must(x.C, x.Tx, "missions", dep);
        if (id == dep || Reachable(x.C, x.Tx, dep, id)) throw new DomainException("dependency_cycle", "Dependency would create a cycle", 409);
        return Db.Exec(x.C, x.Tx, "INSERT OR IGNORE INTO mission_deps(mission_id, depends_on) VALUES($m,$d)", ("$m", id), ("$d", dep)) > 0;
    }

    private static bool Reachable(SqliteConnection c, SqliteTransaction? tx, string from, string to)
    {
        var seen = new HashSet<string>(); var stack = new Stack<string>(); stack.Push(from);
        while (stack.Count > 0)
        {
            var cur = stack.Pop();
            if (cur == to) return true;
            if (!seen.Add(cur)) continue;
            foreach (var r in Db.Rows(c, tx, "SELECT depends_on FROM mission_deps WHERE mission_id=$m", ("$m", cur))) stack.Push((string)r["depends_on"]!);
        }
        return false;
    }

    // Only automatic dispatches before their first model call belong to the scheduling
    // decision. Never repurpose manual runs, in-flight calls or approval/budget waits.
    private static IEnumerable<string> UnstartedActivations(Ctx x, string mission, string agent) =>
        Db.Rows(x.C, x.Tx, """
            SELECT id FROM executions WHERE mission_id=$m AND agent_id=$a
            AND trigger IN ('mission.assigned','dependency.resolved','mission.rejected') AND step=0
            AND (state IN ('queued','acquired') OR (state='waiting' AND wait_reason='mission_dependency'))
            AND NOT EXISTS (SELECT 1 FROM exec_log WHERE execution_id=executions.id AND kind='model_call')
            """, ("$m", mission), ("$a", agent)).Select(row => (string)row["id"]!);

    // A lease identifies a job, not an assignment. Use the committed event order
    // even across restarts and equal timestamps. Repeating A alone is not a handoff.
    private const string SameAssignment = """
        EXISTS (SELECT 1 FROM events q WHERE q.type='execution.queued' AND q.subject_id=e.id
          AND NOT EXISTS (SELECT 1 FROM events a WHERE a.type='mission.assigned'
            AND a.subject_id=e.mission_id AND a.seq>q.seq
            AND json_extract(a.payload,'$.assignee_id') IS NOT e.agent_id))
        """;

    internal static bool CurrentAssignment(SqliteConnection c, SqliteTransaction tx, string execution) =>
        Db.Scalar(c, tx, $"""
            SELECT 1 FROM executions e JOIN missions m ON m.id=e.mission_id
            WHERE e.id=$i AND (m.assignee_id IS NULL OR m.assignee_id=e.agent_id) AND {SameAssignment}
            """, ("$i", execution)) != null;

    private static Dictionary<string, object?>? PendingActivation(Ctx x, string mission, string agent) =>
        Db.Row(x.C, x.Tx, $"""
            SELECT id,wait_reason FROM executions e WHERE mission_id=$m AND agent_id=$a AND {SameAssignment}
            AND trigger IN ('mission.assigned','dependency.resolved','mission.rejected')
            AND state IN ('queued','acquired','running','waiting')
            ORDER BY (wait_reason IS 'mission_dependency') DESC, rowid DESC LIMIT 1
            """, ("$m", mission), ("$a", agent));

    private static void HoldActivation(Ctx x, string run)
    {
        // The same transaction changes the mission and invalidates any outstanding lease.
        // Keep the checkpoint, worker pin, retry schedule and original job identity.
        if (Db.Exec(x.C, x.Tx, """
            UPDATE jobs SET state='waiting', fence=fence+1, lease_owner=NULL, lease_until=NULL, updated_at=$n
            WHERE json_extract(payload,'$.execution_id')=$e AND state IN ('queued','leased')
            """, ("$n", x.Now), ("$e", run)) == 0) return;
        Db.Exec(x.C, x.Tx, """
            UPDATE executions SET state='waiting', wait_reason='mission_dependency', updated_at=$n, version=version+1
            WHERE id=$e
            """, ("$n", x.Now), ("$e", run));
        var reason = new JsonObject { ["reason"] = "mission_dependency" };
        LogExec(x.C, x.Tx!, run, "waiting", reason, x.Now);
        x.Event("execution.waiting", run, null, reason);
    }

    private static bool HasPendingDependency(Ctx x, string id) =>
        Db.Scalar(x.C, x.Tx, """
            SELECT 1 FROM mission_deps d LEFT JOIN missions p ON p.id=d.depends_on
            WHERE d.mission_id=$i AND p.state IS NOT 'done' LIMIT 1
            """, ("$i", id)) != null;

    // Review and execution holds retain their own state even when the graph changes.
    private static void RequireDependenciesDone(Ctx x, string id)
    {
        if (HasPendingDependency(x, id))
            throw new DomainException("invalid_transition", "A mission dependency is not complete", 409);
    }

    /// <summary>Recompute readiness from dependencies; wakes the assignee when it becomes ready.</summary>
    private void Refresh(Ctx x, string id, bool wake = false)
    {
        var m = Must(x.C, x.Tx, "missions", id);
        var st = (string)m["state"]!;
        if (!OpenMissionStates.Contains(st) || st is "review" or "waiting_approval" or "blocked") return;
        var assignee = m["assignee_id"] as string;
        var target = HasPendingDependency(x, id) ? "waiting_dependency" : st == "in_progress" ? "in_progress" : assignee != null ? "ready" : "open";
        bool? automatic = null;
        if (target == "ready" && (wake || st == "waiting_dependency") && assignee != null && assignee.StartsWith("agt_"))
        {
            var act = J.O(Db.Scalar(x.C, x.Tx, "SELECT activation FROM agents WHERE id=$i", ("$i", assignee)) as string);
            automatic = J.Bool(act, "on_mission", true);
            // One unavailable successor must not roll back acceptance or its siblings.
            if (automatic.Value && st == "waiting_dependency")
            {
                try { Authz.EnsureActive(x.C, x.Tx, new Actor(assignee, false, "agent")); }
                catch (DomainException e) when (e.Code is "agent_suspended" or "principal_inactive" or "org_suspended")
                {
                    SetMissionState(x, id, "blocked", e.Code);
                    return;
                }
            }
        }
        if (target != st) SetMissionState(x, id, target, null);
        if (target == "waiting_dependency" && assignee != null && st != target)
            foreach (var run in UnstartedActivations(x, id, assignee)) HoldActivation(x, run);
        if (automatic is bool enabled && assignee != null)
        {
            if (PendingActivation(x, id, assignee) is { } existing)
            {
                if (existing["wait_reason"] as string == "mission_dependency")
                {
                    if (enabled)
                        ResumeExecution(x.C, x.Tx!, (string)existing["id"]!, "dependency resolved", dependencyReleased: true);
                    else CancelExecution(x, (string)existing["id"]!, "automatic activation disabled");
                }
                return;
            }
            if (enabled) EnqueueRun(x, assignee, id, st == "waiting_dependency" ? "dependency.resolved" : "mission.assigned", new JsonObject(), dedupe: $"mission:{id}:{assignee}:{m["version"]}");
        }
    }

    private void SetMissionState(Ctx x, string id, string state, string? note)
    {
        Db.Exec(x.C, x.Tx, "UPDATE missions SET state=$s, updated_at=$n, version=version+1 WHERE id=$i", ("$s", state), ("$n", x.Now), ("$i", id));
        x.Event("mission." + state, id, OrgOf(x.C, x.Tx, "missions", id), new JsonObject { ["note"] = note });
        if (state == "done")
            foreach (var r in Db.Rows(x.C, x.Tx, "SELECT mission_id FROM mission_deps WHERE depends_on=$i", ("$i", id))) Refresh(x, (string)r["mission_id"]!);
    }

    /// <summary>
    /// Propagates an execution outcome onto its mission (R10): failed → failed, approval wait → waiting_approval,
    /// other waits → blocked, resume → in_progress. Cause is stored in missions.result (no schema change).
    /// Checkpoint and progress on the execution are left untouched.
    /// </summary>
    internal void ApplyMissionFromExecution(SqliteConnection c, SqliteTransaction tx, string executionId, string outcome, string? cause)
    {
        // A recovered run can own its job after the mission changed hands.
        // Keep its outcome on the run without changing another assignee's mission.
        var m = Db.Row(c, tx, $"""
            SELECT m.id, m.state, m.result FROM missions m
            JOIN executions e ON e.mission_id=m.id
            WHERE e.id=$i AND (m.assignee_id IS NULL OR m.assignee_id=e.agent_id) AND {SameAssignment}
            """, ("$i", executionId));
        if (m == null) return;
        var mid = (string)m["id"]!;
        var st = (string)m["state"]!;
        if (st is "done" or "cancelled" or "review") return;

        string target;
        string? persistCause;
        if (outcome == "failed")
        {
            target = "failed";
            persistCause = cause;
        }
        else if (outcome == "waiting")
        {
            target = cause != null && cause.StartsWith("approval:", StringComparison.Ordinal) ? "waiting_approval" : "blocked";
            persistCause = cause;
        }
        else if (outcome == "resumed")
        {
            if (st is not ("blocked" or "waiting_approval")) return;
            target = "in_progress";
            persistCause = null;
        }
        else return;

        var prevCause = m["result"] as string;
        if (target == st && string.Equals(prevCause, persistCause, StringComparison.Ordinal)) return;

        Db.Exec(c, tx, "UPDATE missions SET state=$s, result=$r, updated_at=$n, version=version+1 WHERE id=$i",
            ("$s", target), ("$r", persistCause), ("$n", Ids.Ts(Clock.Now)), ("$i", mid));
        Journal.Event(c, tx, Clock, "mission." + target, null, mid, OrgOf(c, tx, "missions", mid),
            new JsonObject { ["note"] = cause, ["execution_id"] = executionId, ["outcome"] = outcome });
    }

    internal static JsonObject GetMission(SqliteConnection c, SqliteTransaction? tx, string id)
    {
        var m = J.RowToJson(Must(c, tx, "missions", id), "evidence");
        m["depends_on"] = new JsonArray(Db.Rows(c, tx, "SELECT d.depends_on AS id, o.title, o.state FROM mission_deps d JOIN missions o ON o.id=d.depends_on WHERE d.mission_id=$i", ("$i", id)).Select(r => (JsonNode)J.RowToJson(r)).ToArray());
        m["assignee_name"] = Db.Scalar(c, tx, "SELECT name FROM principals WHERE id=$i", ("$i", m["assignee_id"]?.ToString())) as string;
        return m;
    }

    // ---------------- Execution helpers ----------------
    internal string EnqueueRun(Ctx x, string agentId, string? missionId, string trigger, JsonObject input, string? dedupe = null)
    {
        var agent = Must(x.C, x.Tx, "agents", agentId);
        if ((string)agent["state"]! != "active") throw new DomainException("agent_inactive", "Agent is not active", 409);
        if (dedupe != null && Db.Scalar(x.C, x.Tx,
            "SELECT json_extract(payload,'$.execution_id') FROM jobs WHERE dedupe_key=$d", ("$d", dedupe)) is string existing)
            return existing;
        if (missionId!=null && trigger=="manual" &&
            (UncertainMissionEffect(x,missionId) || PriorMissionOutput(x,missionId))) throw NeedsReconciliation();
        var depth = x.Actor.Depth + (x.Actor.Kind == "agent" ? 1 : 0);
        if (depth > Options.MaxChainDepth) throw new DomainException("chain_limit", $"Causal chain depth limit ({Options.MaxChainDepth}) reached; not waking {agentId}", 429);
        if (x.Actor.ExecutionId != null)
        {
            var spawned = Convert.ToInt64(Db.Scalar(x.C, x.Tx, "SELECT COUNT(*) FROM exec_log WHERE execution_id=$e AND kind='spawn'", ("$e", x.Actor.ExecutionId)));
            if (spawned >= Options.MaxFanOutPerRun) throw new DomainException("fanout_limit", $"Fan-out limit ({Options.MaxFanOutPerRun}) reached for this run", 429);
        }
        var id = Ids.New("exe");
        // Bind at enqueue, never on retry. An ordinary worker cannot adopt this job after restart.
        if (missionId != null && LocalMissions != null) input["worker_pin"] = WorkerPin;
        var cp = new JsonObject { ["input"] = input, ["messages"] = new JsonArray() };
        // Server-owned causal link, outside the agent-provided input. It survives
        // a lease change and avoids scanning the entire execution log on every event.
        if (x.Actor.ExecutionId is {} parent) cp["spawned_by"] = parent;
        Db.Exec(x.C, x.Tx, "INSERT INTO executions(id,agent_id,mission_id,trigger,correlation_id,depth,provider_id,model,checkpoint,created_at,updated_at) VALUES($i,$a,$m,$t,$c,$d,$p,$mo,$cp,$n,$n)",
            ("$i", id), ("$a", agentId), ("$m", missionId), ("$t", trigger), ("$c", x.Actor.CorrelationId ?? Ids.New("cor")), ("$d", depth),
            ("$p", agent["provider_id"]), ("$mo", agent["model"]), ("$cp", J.S(cp)), ("$n", x.Now));
        Db.Exec(x.C, x.Tx, "INSERT INTO jobs(id,kind,payload,dedupe_key,run_at,created_at,updated_at) VALUES($i,'run_step',$p,$d,$n,$n,$n)",
            ("$i", Ids.New("job")), ("$p", J.S(new JsonObject { ["execution_id"] = id })), ("$d", dedupe), ("$n", x.Now));
        if (x.Actor.ExecutionId != null) LogExec(x.C, x.Tx!, x.Actor.ExecutionId, "spawn", new JsonObject { ["execution_id"] = id, ["agent_id"] = agentId }, x.Now);
        x.Event("execution.queued", id, agent["home_org_id"] as string, new JsonObject { ["agent_id"] = agentId, ["trigger"] = trigger, ["mission_id"] = missionId });
        return id;
    }

    internal static void LogExec(SqliteConnection c, SqliteTransaction tx, string exec, string kind, JsonNode data, string now)
        => Db.Exec(c, tx, "INSERT INTO exec_log(execution_id,kind,data,at) VALUES($e,$k,$d,$n)", ("$e", exec), ("$k", kind), ("$d", J.S(data)), ("$n", now));

    internal void CancelExecution(Ctx x, string id, string reason)
    {
        var e = Must(x.C, x.Tx, "executions", id);
        var state = (string)e["state"]!;
        if (state is "completed" or "failed" or "cancelled") return;
        // R12: cancelled jobs are never reclaimed by TryClaim. If a local runner is still
        // tracked it will settle/release under the fence (P31); otherwise settle held now.
        if (state == "running" && !Running.ContainsKey(id)) ReconcileOrphanedHolds(x.C, x.Tx!, id);
        Db.Exec(x.C, x.Tx, "UPDATE executions SET state='cancelled', error=$r, updated_at=$n, version=version+1 WHERE id=$i", ("$r", reason), ("$n", x.Now), ("$i", id));
        Db.Exec(x.C, x.Tx, "UPDATE jobs SET state='cancelled', updated_at=$n WHERE json_extract(payload,'$.execution_id')=$i AND state IN ('queued','waiting','leased')", ("$n", x.Now), ("$i", id));
        LogExec(x.C, x.Tx!, id, "cancelled", new JsonObject { ["reason"] = reason }, x.Now);
        x.Event("execution.cancelled", id, null, new JsonObject { ["reason"] = reason });
        if (Running.TryGetValue(id, out var cts)) cts.Cancel();
    }

    private void CancelRunning(Ctx x, string reason)
    {
        foreach (var r in Db.Rows(x.C, x.Tx, "SELECT id FROM executions WHERE state IN ('acquired','running')")) CancelExecution(x, (string)r["id"]!, reason);
    }
    private void CancelRunningForAgent(Ctx x, string agent, string reason)
    {
        foreach (var r in Db.Rows(x.C, x.Tx, "SELECT id FROM executions WHERE agent_id=$a AND state IN ('queued','acquired','running','waiting')", ("$a", agent))) CancelExecution(x, (string)r["id"]!, reason);
    }
    private void CancelRunningInOrg(Ctx x, string org, string reason)
    {
        foreach (var r in Db.Rows(x.C, x.Tx, "SELECT e.id, a.home_org_id FROM executions e JOIN agents a ON a.id=e.agent_id WHERE e.state IN ('queued','acquired','running','waiting') AND a.home_org_id IS NOT NULL"))
            if (Authz.Ancestors(x.C, x.Tx, (string)r["home_org_id"]!).Contains(org)) CancelExecution(x, (string)r["id"]!, reason);
    }

    internal static string ApprovalWait(string id) => "approval: waiting for decision on " + id;

    private static bool WaitingOnApproval(SqliteConnection c, SqliteTransaction tx, string execId, string id) =>
        Db.Scalar(c, tx, """
            SELECT 1 FROM executions e JOIN approvals a ON a.execution_id=e.id AND a.requester_id=e.agent_id
            WHERE e.id=$i AND a.id=$a AND e.state='waiting' AND e.wait_reason=$r
            """, ("$i", execId), ("$a", id), ("$r", ApprovalWait(id))) != null;

    internal void ResumeExecution(SqliteConnection c, SqliteTransaction tx, string execId, string why, bool dependencyReleased = false, string? approvalId = null, bool replan = false)
    {
        if (approvalId != null && !WaitingOnApproval(c, tx, execId, approvalId)) return;
        // Provider or assignment updates cannot substitute for an approval decision.
        var n = Db.Exec(c, tx, """
            UPDATE jobs SET state='queued', run_at=CASE WHEN $dep THEN MAX(run_at,$n) ELSE $n END, updated_at=$n
            WHERE json_extract(payload,'$.execution_id')=$i AND state='waiting'
            AND EXISTS (SELECT 1 FROM executions WHERE id=$i AND state='waiting'
                        AND ($replan OR wait_reason IS NOT 'progress_required')
                        AND ($approval IS NOT NULL OR COALESCE(wait_reason,'') NOT LIKE 'approval:%')
                        AND (wait_reason IS 'mission_dependency')=$dep)
            """, ("$n", Ids.Ts(Clock.Now)), ("$i", execId), ("$replan", replan ? 1 : 0), ("$approval", approvalId), ("$dep", dependencyReleased ? 1 : 0));
        if (n > 0)
        {
            Db.Exec(c, tx, "UPDATE executions SET state='queued', wait_reason=NULL, updated_at=$n, version=version+1 WHERE id=$i AND state='waiting'", ("$n", Ids.Ts(Clock.Now)), ("$i", execId));
            LogExec(c, tx, execId, "resumed", new JsonObject { ["why"] = why }, Ids.Ts(Clock.Now));
            ApplyMissionFromExecution(c, tx, execId, "resumed", why);
        }
    }

    /// <summary>
    /// R49: pending approvals with <c>expires_at &lt;= now</c> become <c>expired</c> (no schema change — TEXT state),
    /// waiting jobs/executions end explicitly, and a linked open mission is set to <c>blocked</c> with cause <c>approval_expired</c>.
    /// </summary>
    internal int ExpireDueApprovals(SqliteConnection c, SqliteTransaction tx)
    {
        var now = Ids.Ts(Clock.Now);
        var due = Db.Rows(c, tx, """
            SELECT id, execution_id FROM approvals
            WHERE state='pending' AND expires_at IS NOT NULL AND expires_at <= $n
            """, ("$n", now));
        var count = 0;
        foreach (var a in due)
        {
            var id = (string)a["id"]!;
            var marked = Db.Exec(c, tx, "UPDATE approvals SET state='expired', version=version+1 WHERE id=$i AND state='pending'", ("$i", id));
            if (marked != 1) continue;
            count++;
            Journal.Event(c, tx, Clock, "approval.expired", null, id, null, new JsonObject { ["execution_id"] = a["execution_id"] as string });
            if (a["execution_id"] is string ex) EndWaitingForExpiredApproval(c, tx, ex, id, now);
        }
        return count;
    }

    private void EndWaitingForExpiredApproval(SqliteConnection c, SqliteTransaction tx, string execId, string approvalId, string now)
    {
        if (!WaitingOnApproval(c, tx, execId, approvalId)) return;
        var ended = Db.Exec(c, tx, """
            UPDATE jobs SET state='done', lease_owner=NULL, lease_until=NULL, updated_at=$n
            WHERE json_extract(payload,'$.execution_id')=$i AND state='waiting'
            """, ("$n", now), ("$i", execId));
        if (ended > 0)
        {
            Db.Exec(c, tx, """
                UPDATE executions SET state='failed', error=$e, wait_reason=$w, updated_at=$n, version=version+1
                WHERE id=$i AND state='waiting'
                """, ("$e", "approval_expired"), ("$w", "approval_expired:" + approvalId), ("$n", now), ("$i", execId));
            LogExec(c, tx, execId, "approval_expired", new JsonObject { ["approval_id"] = approvalId }, now);
            Journal.Event(c, tx, Clock, "execution.failed", null, execId, null, new JsonObject { ["error"] = "approval_expired", ["approval_id"] = approvalId });
        }

        if (ended == 0 || !CurrentAssignment(c, tx, execId)) return;
        var mid = Db.Scalar(c, tx, "SELECT mission_id FROM executions WHERE id=$i", ("$i", execId)) as string;
        if (mid == null) return;
        var m = Db.Row(c, tx, "SELECT state, organization_id FROM missions WHERE id=$i", ("$i", mid));
        if (m == null) return;
        var st = (string)m["state"]!;
        if (!OpenMissionStates.Contains(st) || st == "blocked") return;
        Db.Exec(c, tx, """
            UPDATE missions SET state='blocked', result=$r, updated_at=$n, version=version+1 WHERE id=$i
            """, ("$r", "approval_expired"), ("$n", now), ("$i", mid));
        Journal.Event(c, tx, Clock, "mission.blocked", null, mid, m["organization_id"] as string,
            new JsonObject { ["note"] = "approval_expired", ["approval_id"] = approvalId, ["execution_id"] = execId });
    }
}

public static class Scheduling
{
    public static DateTimeOffset? Next(string kind, string spec, DateTimeOffset now)
    {
        switch (kind)
        {
            case "interval":
                if (!int.TryParse(spec, out var s) || s < 60) throw new DomainException("invalid_argument", "interval spec must be seconds >= 60");
                return now.AddSeconds(s);
            case "daily":
                if (!TimeOnly.TryParseExact(spec, "HH:mm", out var t)) throw new DomainException("invalid_argument", "daily spec must be HH:mm (UTC)");
                var today = new DateTimeOffset(now.UtcDateTime.Date + t.ToTimeSpan(), TimeSpan.Zero);
                return today > now ? today : today.AddDays(1);
            case "event":
                if (string.IsNullOrWhiteSpace(spec)) throw new DomainException("invalid_argument", "event spec must be an event type");
                return null;
            default: throw new DomainException("invalid_argument", "unknown trigger kind");
        }
    }
}
