using System.Text;
using System.Text.Json.Nodes;
using Institution.Core.Integration;
using Institution.Core.Storage;
using Microsoft.Data.Sqlite;

namespace Institution.Core.Application;

/// <summary>
/// Bridge Mai -> Numa space (ADR-0054, proposto; sem novo runtime). A durable job is an ordinary Mai execution (lease, fencing,
/// checkpoint, approvals, budget, audit); what is new is only: a link between one sync space and one Mai organization, the
/// <c>numa.notes.write</c> tool that delivers a note through the eco-sync wire v1 as the link's scoped principal, a per-job budget scope
/// and a per-job ledger of delivered artifacts. Job state is projected from the execution, never stored twice (NN-001).
/// </summary>
public sealed partial class Platform
{
    public const string NumaJobContract = "eco-job.numa-artifacts.v1";
    private static readonly System.Text.RegularExpressions.Regex Token = new("^[A-Za-z0-9._:-]{1,64}$", System.Text.RegularExpressions.RegexOptions.Compiled);

    private void RegisterNuma()
    {
        Add(new("numa.links.create", "Link one eco-sync space to a Mai organization. Agents may write notes only under path_prefix of that space, with grants scoped to the organization.",
            Sch.Obj(["organization_id", "base_url", "space", "secret_ref"], ("organization_id", Sch.Str()), ("base_url", Sch.Str(max: 500)), ("space", Sch.Str(max: 64)),
                ("secret_ref", Sch.Str("Name of the stored secret holding the sync bearer token of the scoped principal", 64)), ("path_prefix", Sch.Str("Designated folder, default 'Mai/'", 200))),
            Mode.Mutate, Auth.Owner, (x, a) =>
            {
                Must(x.C, x.Tx, "organizations", J.Req(a, "organization_id"));
                var url = J.Req(a, "base_url");
                if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) throw new DomainException("invalid_argument", "base_url must be an absolute URL");
                if (u.Scheme != "https" && !(u.Scheme == "http" && u.IsLoopback)) throw new DomainException("insecure_endpoint", "Sync endpoints must use HTTPS (plain HTTP only on loopback)");
                if (!string.IsNullOrEmpty(u.UserInfo)) throw new DomainException("invalid_argument", "Credentials in the URL are not allowed");
                var space = J.Req(a, "space");
                if (!Token.IsMatch(space)) throw new DomainException("invalid_argument", "space must match [A-Za-z0-9._:-]{1,64}");
                var prefix = J.Opt(a, "path_prefix") ?? "Mai/";
                var profile = EcoSyncProfile ?? throw new DomainException("profile_missing", "No eco-sync write profile is configured for this instance", 409);
                if (profile.PrefixProblem(prefix) is { } pp) throw new DomainException("invalid_argument", "path_prefix: " + pp);
                var id = Ids.New("nlk");
                Db.Exec(x.C, x.Tx, "INSERT INTO numa_links(id,organization_id,base_url,space,secret_ref,replica_id,path_prefix,created_by,created_at,profile_json) VALUES($i,$o,$u,$s,$r,$rep,$p,$c,$n,$pj)",
                    ("$pj", profile.Json), ("$i", id), ("$o", J.Req(a, "organization_id")), ("$u", u.GetLeftPart(UriPartial.Authority) + "/"), ("$s", space), ("$r", J.Req(a, "secret_ref")), ("$rep", "mai-" + id), ("$p", prefix), ("$c", x.Actor.PrincipalId), ("$n", x.Now));
                x.Event("numa.link_created", id, J.Req(a, "organization_id"), new JsonObject { ["space"] = space, ["path_prefix"] = prefix });
                return new JsonObject { ["id"] = id, ["space"] = space, ["path_prefix"] = prefix };
            }, AgentTool: false));
        Add(new("numa.links.revoke", "Revoke a link: no further note is written to its space (jobs already running see the refusal).", Sch.Obj(["id"], ("id", Sch.Str())), Mode.Mutate, Auth.Owner, (x, a) =>
        {
            var l = Must(x.C, x.Tx, "numa_links", J.Req(a, "id"));
            Db.Exec(x.C, x.Tx, "UPDATE numa_links SET state='revoked', revoked_at=$n WHERE id=$i AND state='active'", ("$n", x.Now), ("$i", l["id"]));
            x.Event("numa.link_revoked", (string)l["id"]!, l["organization_id"] as string, new JsonObject());
            return new JsonObject { ["id"] = l["id"]?.ToString(), ["state"] = "revoked" };
        }, AgentTool: false));
        Add(new("numa.links.list", "Links you may use (organization scope).", Sch.Obj([]), Mode.Query, Auth.Self, (x, a) =>
            new JsonArray(Db.Rows(x.C, null, "SELECT id, organization_id, space, path_prefix, state FROM numa_links ORDER BY created_at")
                .Where(r => x.Allowed("numa.notes.write", r["organization_id"] as string) || x.Allowed("numa.jobs.submit", r["organization_id"] as string))
                .Select(r => (JsonNode)J.RowToJson(r)).ToArray())));

        Add(new("numa.jobs.submit", "Submit a durable job: an agent produces notes in the linked Numa space. Same (link_id, job_key) with the same content is the same job (idempotent).",
            Sch.Obj(["job_key", "link_id", "agent_id", "brief"], ("job_key", Sch.Str("Client-chosen idempotency key", 64)), ("link_id", Sch.Str()), ("agent_id", Sch.Str()), ("brief", Sch.Str("What to produce", 20000)),
                ("expected_paths", Sch.Arr(Sch.Str(max: 1024), "Notes the job must deliver (under the link's folder); the job is done only when every one is confirmed written")),
                ("budget", Sch.Arr(Sch.Obj(["unit", "amount"], ("unit", Sch.Str(max: 40)), ("amount", Sch.Str("Exact decimal", 40))), "Hard per-job limits; the job stops when one is exhausted"))),
            Mode.Mutate, Auth.Grant, (x, a) =>
            {
                var key = J.Req(a, "job_key");
                if (!Token.IsMatch(key)) throw new DomainException("invalid_argument", "job_key must match [A-Za-z0-9._:-]{1,64}");
                var link = Must(x.C, x.Tx, "numa_links", J.Req(a, "link_id"));
                if ((string)link["state"]! != "active") throw new DomainException("link_revoked", "The link is revoked", 409);
                var budget = new JsonArray();
                foreach (var b in (a["budget"] as JsonArray) ?? [])
                {
                    var unit = J.Req((JsonObject)b!, "unit"); var amt = ParseDec(J.Req((JsonObject)b!, "amount"));
                    budget.Add(new JsonObject { ["unit"] = unit, ["amount"] = DecS(amt) });
                }
                var ordered = new JsonArray(budget.OrderBy(b => b!["unit"]!.ToString(), StringComparer.Ordinal).Select(b => b!.DeepClone()).ToArray());
                var agentId = J.Req(a, "agent_id");
                var profile = link["profile_json"] is string lpj ? WriteProfile.Parse(lpj) : throw new DomainException("profile_missing", "This link has no write profile", 409);
                var expected = new JsonArray();
                foreach (var e in ((a["expected_paths"] as JsonArray) ?? []).Select(n => n?.GetValue<string>() ?? "").Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
                {
                    if (profile.PathProblem(e) is { } ep) throw new DomainException("invalid_argument", $"expected_paths '{e}': {ep}");
                    if (!e.StartsWith((string)link["path_prefix"]!, StringComparison.Ordinal)) throw new DomainException("path_outside_designated_folder", $"expected_paths '{e}' is outside '{link["path_prefix"]}'", 403);
                    expected.Add(e);
                }
                // Authority is checked BEFORE anything is queued or an earlier job is looked up (no existence leak, no half-made job).
                RequireAgentMayWriteForRequester(x, link, agentId);
                // The key is scoped to its author: another principal using the same key gets its own job and never sees this one.
                var scopedKey = Ids.Sha256(x.Actor.PrincipalId)[..12] + ":" + key;
                var id = "njb_" + Ids.Sha256((string)link["id"]! + "\0" + scopedKey)[..20];
                var spec = Ids.Sha256(J.Canonical(new JsonObject { ["contract"] = NumaJobContract, ["agent_id"] = agentId, ["brief"] = J.Req(a, "brief"), ["budget"] = ordered, ["expected_paths"] = expected }));
                if (Db.Row(x.C, x.Tx, "SELECT spec_hash FROM numa_jobs WHERE id=$i", ("$i", id)) is { } prior)
                {
                    if ((string)prior["spec_hash"]! != spec) throw new DomainException("idempotency_conflict", "This job_key already names a different job", 409);
                    var again = NumaJobJson(x.C, x.Tx, id); again["duplicate"] = true; return again;
                }
                var exec = EnqueueRun(x, agentId, null, "numa.job", new JsonObject { ["prompt"] = NumaJobPrompt(id, link, J.Req(a, "brief")) }, "numa-job:" + id);
                Db.Exec(x.C, x.Tx, "INSERT INTO numa_jobs(id,job_key,link_id,execution_id,agent_id,submitted_by,spec_hash,brief,budget,created_at,expected_paths) VALUES($i,$k,$l,$e,$a,$s,$h,$b,$bd,$n,$xp)",
                    ("$xp", J.S(expected)), ("$i", id), ("$k", scopedKey), ("$l", link["id"]), ("$e", exec), ("$a", agentId), ("$s", x.Actor.PrincipalId), ("$h", spec), ("$b", J.Req(a, "brief")), ("$bd", J.S(ordered)), ("$n", x.Now));
                foreach (var b in ordered)
                {
                    var acc = Ids.New("acc"); var unit = b!["unit"]!.ToString(); var amount = b["amount"]!.ToString();
                    Db.Exec(x.C, x.Tx, "INSERT INTO resource_accounts(id,scope,unit,kind,balance,hard,created_by,created_at) VALUES($i,$s,$u,'limit',$b,1,$c,$n)", ("$i", acc), ("$s", "job:" + id), ("$u", unit), ("$b", amount), ("$c", x.Actor.PrincipalId), ("$n", x.Now));
                    Db.Exec(x.C, x.Tx, "INSERT INTO usage_entries(id,account_id,unit,amount,kind,source,note,at) VALUES($i,$a,$u,$m,'credit','numa.jobs.submit','job budget',$n)", ("$i", Ids.New("use")), ("$a", acc), ("$u", unit), ("$m", amount), ("$n", x.Now));
                }
                x.Event("numa.job_queued", id, link["organization_id"] as string, new JsonObject { ["link_id"] = link["id"]?.ToString(), ["execution_id"] = exec });
                return NumaJobJson(x.C, x.Tx, id);
            }, (c, tx, a) => OrgOf(c, tx, "numa_links", J.Opt(a, "link_id") ?? ""), AgentTool: false));
        Add(new("numa.jobs.get", "State, delivered artifacts, cost and budget of a job.", Sch.Obj(["id"], ("id", Sch.Str())), Mode.Query, Auth.Self, (x, a) =>
        {
            var j = Must(x.C, null, "numa_jobs", J.Req(a, "id"));
            RequireJobRead(x, j);
            return NumaJobJson(x.C, null, (string)j["id"]!);
        }, AgentTool: false));
        Add(new("numa.jobs.list", "Jobs you submitted or may read.", Sch.Obj([], ("link_id", Sch.Str())), Mode.Query, Auth.Self, (x, a) =>
            new JsonArray(Db.Rows(x.C, null, "SELECT id FROM numa_jobs WHERE ($l IS NULL OR link_id=$l) ORDER BY created_at DESC LIMIT 200", ("$l", J.Opt(a, "link_id")))
                .Where(r => { try { RequireJobRead(x, Must(x.C, null, "numa_jobs", (string)r["id"]!)); return true; } catch (DomainException) { return false; } })
                .Select(r => (JsonNode)NumaJobJson(x.C, null, (string)r["id"]!)).ToArray()), AgentTool: false));

        Add(new("numa.notes.write", "Write a Markdown note into the linked Numa space, under the link's designated folder. The note arrives in the person's Numa as a normal editable note by sync. Never overwrites a note the person edited: reports 'conflict' instead.",
            Sch.Obj(["link_id", "path", "body"], ("link_id", Sch.Str()), ("path", Sch.Str("Relative path under the link's folder, ends in .md", 1024)), ("body", Sch.Str("Markdown text of the note", 900_000))),
            Mode.External, Auth.Grant, (x, a) => WriteNumaNote(x, a), (c, tx, a) => OrgOf(c, tx, "numa_links", J.Opt(a, "link_id") ?? "")));
    }

    private const int ScopedKeyPrefix = 13; // 12 hex of the author + ':'

    /// <summary>
    /// Before a job is queued: the agent must hold a valid, unrevoked grant to write in the link's organization, and what the agent may do
    /// must not exceed what the requester may direct (the agent's grant scope is within the requester's submit scope). Rejects without queuing.
    /// </summary>
    private void RequireAgentMayWriteForRequester(Ctx x, Dictionary<string, object?> link, string agentId)
    {
        var org = link["organization_id"] as string;
        var agent = Must(x.C, x.Tx, "agents", agentId);
        if ((string)agent["state"]! != "active") throw new DomainException("agent_inactive", "Agent is not active", 409);
        var g = Authz.Find(x.C, x.Tx, x.P.Clock, agentId, "numa.notes.write", org)
            ?? throw new DomainException("agent_not_authorized", "The agent has no valid grant to write notes in this link's organization", 403);
        if (x.Actor.IsOwner) return;
        var mine = Authz.Find(x.C, x.Tx, x.P.Clock, x.Actor.PrincipalId, "numa.jobs.submit", org)
            ?? throw new DomainException("forbidden", "No grant allows 'numa.jobs.submit'", 403);
        if (!Authz.ScopeContains(x.C, x.Tx, mine.Scope, g.Scope))
            throw new DomainException("delegation_exceeds_requester", "The agent's authority is wider than yours; a job cannot use more authority than its requester has", 403);
    }

    private static void RequireJobRead(Ctx x, Dictionary<string, object?> j)
    {
        if ((string)j["submitted_by"]! == x.Actor.PrincipalId) return;
        x.Require("numa.jobs.read", OrgOf(x.C, null, "numa_links", (string)j["link_id"]!));
    }

    private static string NumaJobPrompt(string jobId, Dictionary<string, object?> link, string brief) => new StringBuilder()
        .AppendLine($"Numa job {jobId} (contract {NumaJobContract}).")
        .AppendLine($"Produce notes in the person's Numa space with the tool numa.notes.write (link_id {link["id"]}). Paths must be under '{link["path_prefix"]}' and end in .md.")
        .AppendLine("The notes arrive in the person's vault as normal, editable notes; a note the person edited is never overwritten (the tool answers 'conflict'). Report honestly what was written and what was not.")
        .AppendLine().AppendLine("Brief:").AppendLine(brief).ToString();

    private JsonNode WriteNumaNote(Ctx x, JsonObject a)
    {
        var link = Must(x.C, null, "numa_links", J.Req(a, "link_id"));
        if ((string)link["state"]! != "active") throw new DomainException("link_revoked", "The link to the Numa space is revoked", 409);
        var job = x.Actor.ExecutionId == null ? null : Db.Row(x.C, null, "SELECT * FROM numa_jobs WHERE execution_id=$e", ("$e", x.Actor.ExecutionId));
        if (job == null || (string)job["link_id"]! != (string)link["id"]!) throw new DomainException("no_job_context", "numa.notes.write only runs inside a Numa job of the same link", 409);
        var profile = link["profile_json"] is string pj ? WriteProfile.Parse(pj) : throw new DomainException("profile_missing", "This link has no write profile; create the link again with a profile configured", 409);
        var path = J.Req(a, "path"); var body = J.Req(a, "body");
        if (profile.PathProblem(path) is { } problem) throw new DomainException("invalid_argument", problem);
        if (!path.StartsWith((string)link["path_prefix"]!, StringComparison.Ordinal))
            throw new DomainException("path_outside_designated_folder", $"Notes of this link go under '{link["path_prefix"]}'", 403);
        var token = Secrets.Get((string)link["secret_ref"]!) ?? throw new DomainException("credentials_missing", "The sync token secret of this link is not set", 409);

        var jobId = (string)job["id"]!; var space = (string)link["space"]!;
        var hash = profile.ContentHash(body);
        var revision = profile.Revision(path, hash);
        var recordId = NoteLedgerIds.RecordId(space, jobId, path);
        var prior = Db.Row(x.C, null, "SELECT * FROM numa_job_artifacts WHERE job_id=$j AND path=$p", ("$j", jobId), ("$p", path));
        var priorWritten = prior != null && (string)prior["outcome"]! == "written";
        JsonObject Result(string outcome, long? seq = null, string? detail = null) => new()
            { ["outcome"] = outcome, ["path"] = path, ["record_id"] = recordId, ["revision"] = revision, ["seq"] = seq, ["detail"] = detail };
        if (priorWritten && (string)prior!["content_sha256"]! == hash) return Result("already_written", prior["seq"] as long?);

        using var http = new HttpClient(HttpHandlerFactory?.Invoke() ?? new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false }) { Timeout = TimeSpan.FromSeconds(30), BaseAddress = new Uri((string)link["base_url"]!) };
        EcoPushResult r;
        try
        {
            r = new EcoSyncWriter(http, space, token, profile).Put((string)link["replica_id"]!, NoteLedgerIds.OpId(recordId, hash), recordId,
                priorWritten ? (string)prior!["revision"]! : null, revision, path, body, hash);
        }
        catch (EcoSyncUnavailableException ex)
        {
            RecordArtifact(jobId, path, recordId, hash, null, null, ex.Code, ex.Message, false);
            throw new DomainException(ex.Code, ex.Message, 502);
        }
        switch (r.Outcome)
        {
            case EcoPushOutcome.Accepted:
            case EcoPushOutcome.Duplicate:
                RecordArtifact(jobId, path, recordId, hash, r.Revision ?? revision, r.Seq, "written", r.Outcome == EcoPushOutcome.Duplicate ? "duplicate (already at the server)" : null, true);
                return Result(r.Outcome == EcoPushOutcome.Duplicate ? "already_written" : "written", r.Seq);
            case EcoPushOutcome.Conflict when r.CanonicalRevision == revision:
                RecordArtifact(jobId, path, recordId, hash, revision, null, "written", "same content already at the server", true);
                return Result("already_written");
            case EcoPushOutcome.Conflict:
                RecordArtifact(jobId, path, recordId, hash, null, null, "conflict", "the note was changed in Numa; not overwritten", false);
                return Result("conflict", null, "The note exists with other content (edited in Numa or written earlier); it was not overwritten. Choose another path.");
            default:
                RecordArtifact(jobId, path, recordId, hash, null, null, "rejected", $"{r.Reason}: {r.Message}", false);
                return Result("rejected", null, $"{r.Reason}: {r.Message}");
        }
    }

    /// <summary>Ledger of one job's deliveries. A 'written' row is never downgraded by a later failure (it only gains a detail).</summary>
    private void RecordArtifact(string jobId, string path, string recordId, string hash, string? revision, long? seq, string outcome, string? detail, bool written)
        => Db.Write((c, tx) =>
        {
            var now = Ids.Ts(Clock.Now);
            if (written)
                Db.Exec(c, tx, """
                    INSERT INTO numa_job_artifacts(job_id,path,record_id,content_sha256,revision,seq,outcome,detail,at) VALUES($j,$p,$r,$h,$v,$s,'written',$d,$n)
                    ON CONFLICT(job_id,path) DO UPDATE SET content_sha256=$h, revision=$v, seq=COALESCE($s,seq), outcome='written', detail=$d, at=$n
                    """, ("$j", jobId), ("$p", path), ("$r", recordId), ("$h", hash), ("$v", revision), ("$s", seq), ("$d", detail), ("$n", now));
            else
            {
                Db.Exec(c, tx, "INSERT OR IGNORE INTO numa_job_artifacts(job_id,path,record_id,content_sha256,revision,seq,outcome,detail,at) VALUES($j,$p,$r,$h,NULL,NULL,$o,$d,$n)",
                    ("$j", jobId), ("$p", path), ("$r", recordId), ("$h", hash), ("$o", outcome), ("$d", detail), ("$n", now));
                Db.Exec(c, tx, "UPDATE numa_job_artifacts SET detail=$o || ': ' || COALESCE($d,''), at=$n WHERE job_id=$j AND path=$p AND outcome='written'", ("$o", outcome), ("$d", detail), ("$n", now), ("$j", jobId), ("$p", path));
            }
            return 0;
        });

    /// <summary>The job as the contract states it: state projected from the execution, artifacts from the ledger, cost from usage entries.</summary>
    internal static JsonObject NumaJobJson(SqliteConnection c, SqliteTransaction? tx, string jobId)
    {
        var j = Must(c, tx, "numa_jobs", jobId);
        var e = Must(c, tx, "executions", (string)j["execution_id"]!);
        var reason = e["wait_reason"] as string;
        var state = (string)e["state"]! switch
        {
            "queued" => "queued",
            "acquired" or "running" => "running",
            "waiting" when reason?.StartsWith("approval:") == true => "waiting-approval",
            "waiting" => "blocked",
            "completed" => "done",
            "failed" => "failed",
            "cancelled" => "cancelled",
            var other => other,
        };
        var ledgerRows = Db.Rows(c, tx, "SELECT path, outcome FROM numa_job_artifacts WHERE job_id=$j", ("$j", jobId));
        var written = ledgerRows.Where(r => (string)r["outcome"]! == "written").Select(r => (string)r["path"]!).ToHashSet(StringComparer.Ordinal);
        var expectedPaths = J.A((string)j["expected_paths"]!).Select(n => n!.ToString()).ToList();
        // "Done" needs persisted confirmation of the delivered set, not the model's final message: the declared set, or (when none was declared)
        // every attempted delivery of the ledger.
        var missing = expectedPaths.Count > 0
            ? expectedPaths.Where(p => !written.Contains(p)).ToList()
            : ledgerRows.Where(r => (string)r["outcome"]! != "written").Select(r => (string)r["path"]!).ToList();
        string? unconfirmed = null;
        if (state == "done" && missing.Count > 0) { state = "failed"; unconfirmed = "artifacts_unconfirmed: " + string.Join(", ", missing); }
        // A job that declared nothing and left no confirmed write has nothing to show for "done": no artifact is not a delivery.
        else if (state == "done" && written.Count == 0) { state = "failed"; unconfirmed = "artifacts_unconfirmed: no artifact was confirmed written"; }
        var accounts = Db.Rows(c, tx, "SELECT id, unit, balance, reserved FROM resource_accounts WHERE scope=$s", ("$s", "job:" + jobId));
        var spendByUnit = new SortedDictionary<string, decimal>(StringComparer.Ordinal);
        var ledger = new JsonArray();
        foreach (var u in Db.Rows(c, tx, "SELECT u.unit, u.amount, u.kind, u.at, a.scope FROM usage_entries u LEFT JOIN resource_accounts a ON a.id=u.account_id WHERE u.execution_id=$e AND u.kind LIKE 'consumption%' ORDER BY u.at, u.id", ("$e", e["id"])))
        {
            ledger.Add(new JsonObject { ["unit"] = u["unit"]?.ToString(), ["amount"] = DecS(-Dec(u["amount"])), ["kind"] = u["kind"]?.ToString(), ["scope"] = u["scope"]?.ToString(), ["at"] = u["at"]?.ToString() });
        }
        // Every account of the execution is charged the same spend: the job's spend per unit is the largest per-account total, never their sum.
        foreach (var g in Db.Rows(c, tx, "SELECT unit, account_id, amount FROM usage_entries WHERE execution_id=$e AND kind LIKE 'consumption%'", ("$e", e["id"])).GroupBy(r => ((string)r["unit"]!, r["account_id"] as string ?? "")))
        {
            var total = g.Sum(r => -Dec(r["amount"]));
            spendByUnit[g.Key.Item1] = Math.Max(spendByUnit.GetValueOrDefault(g.Key.Item1), total);
        }
        var cost = new JsonObject(); foreach (var (unit, v) in spendByUnit) cost[unit] = DecS(v);
        var budget = new JsonArray(accounts.Select(a => (JsonNode)new JsonObject
        {
            ["unit"] = a["unit"]?.ToString(), ["limit"] = (J.A((string)j["budget"]!).OfType<JsonObject>().FirstOrDefault(b => b["unit"]?.ToString() == a["unit"]?.ToString())?["amount"])?.ToString(),
            ["remaining"] = a["balance"]?.ToString(), ["reserved"] = a["reserved"]?.ToString(),
        }).ToArray());
        var usage = J.O(e["usage"] as string);
        return new JsonObject
        {
            ["contract"] = NumaJobContract, ["id"] = jobId, ["job_key"] = ((string)j["job_key"]!)[ScopedKeyPrefix..], ["expected_artifacts"] = new JsonArray(expectedPaths.Select(p => (JsonNode)p).ToArray()), ["missing_artifacts"] = new JsonArray(missing.Select(p => (JsonNode)p).ToArray()), ["link_id"] = j["link_id"]?.ToString(), ["execution_id"] = e["id"]?.ToString(),
            ["state"] = state, ["wait_reason"] = reason, ["error"] = unconfirmed ?? e["error"] as string, ["result"] = e["result"] as string,
            ["pending_approvals"] = new JsonArray(Db.Rows(c, tx, "SELECT id, action, params FROM approvals WHERE execution_id=$e AND state='pending'", ("$e", e["id"])).Select(r => (JsonNode)new JsonObject { ["id"] = r["id"]?.ToString(), ["action"] = r["action"]?.ToString(), ["params"] = J.P(r["params"] as string) }).ToArray()),
            ["artifacts"] = new JsonArray(Db.Rows(c, tx, "SELECT path, record_id, content_sha256, revision, seq, outcome, detail, at FROM numa_job_artifacts WHERE job_id=$j ORDER BY path", ("$j", jobId)).Select(r => (JsonNode)J.RowToJson(r)).ToArray()),
            ["cost"] = cost, ["unknown_usage_calls"] = usage["unknown_usage_calls"]?.GetValue<long>() ?? 0, ["budget"] = budget, ["cost_ledger"] = ledger,
            ["created_at"] = j["created_at"]?.ToString(), ["updated_at"] = e["updated_at"]?.ToString(),
        };
    }
}
