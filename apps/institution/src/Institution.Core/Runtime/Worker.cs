using System.Text.Json.Nodes;
using Institution.Core.Application;
using Institution.Core.Storage;
using Microsoft.Data.Sqlite;

namespace Institution.Core.Runtime;

/// <summary>
/// Durable dispatcher + scheduler. Claims jobs with a lease and a fencing token, runs at most N steps
/// concurrently, renews leases while a step runs, fires schedule/event triggers, and is idle (no inference)
/// when nothing is due. A single instance per data directory (file lock) — never two schedulers on one state.
/// </summary>
public sealed class Worker(Platform p, string? workerId = null) : IDisposable
{
    public string Id { get; } = workerId ?? "wrk_" + Environment.ProcessId + "_" + Guid.NewGuid().ToString("N")[..6];
    public TimeSpan LeaseDuration { get; init; } = TimeSpan.FromSeconds(60);
    private readonly SemaphoreSlim _signal = new(0);
    private FileStream? _lock;
    private readonly AgentRunner _runner = new(p);

    public void Signal() { if (_signal.CurrentCount == 0) _signal.Release(); }

    /// <param name="wait">How long to wait for a previous process (e.g. one being restarted) to release the lock.</param>
    public void AcquireSingleton(TimeSpan wait = default)
    {
        var path = Path.Combine(p.Options.DataDir, "scheduler.lock");
        var until = DateTime.UtcNow + wait;
        while (true)
        {
            try { _lock = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); return; }
            catch (IOException) when (DateTime.UtcNow < until) { Thread.Sleep(500); }
            catch (IOException) { throw new InvalidOperationException("Another scheduler is already running on this data directory."); }
        }
    }

    public async Task RunAsync(CancellationToken stop)
    {
        AcquireSingleton(TimeSpan.FromSeconds(15));
        p.EventAppended += _ => Signal();
        var running = new List<Task>();
        var lastTick = DateTimeOffset.MinValue;
        while (!stop.IsCancellationRequested)
        {
            running.RemoveAll(t => t.IsCompleted);
            if ((p.Clock.Now - lastTick).TotalSeconds >= 5) { try { Tick(); } catch (Exception ex) { Console.Error.WriteLine("scheduler tick: " + ex.Message); } lastTick = p.Clock.Now; }
            var max = p.MessageWorker != null ? 1 : Platform.RunLimit(p.Setting("runs.max_concurrent"), p.Options.MaxConcurrentRuns);
            while (running.Count < max && p.Setting("dispatch.paused") != "true" && TryClaim() is { } lease)
                running.Add(Task.Run(() => RunLeased(lease, stop), CancellationToken.None));
            try { await _signal.WaitAsync(TimeSpan.FromSeconds(2), stop); } catch (OperationCanceledException) { break; }
        }
        await Task.WhenAll(running);
    }

    /// <summary>Runs every due job to quiescence (tests and CLI). Returns the number of steps executed.</summary>
    public async Task<int> DrainAsync(int maxSteps = 200, CancellationToken ct = default)
    {
        var n = 0;
        Tick();
        while (n < maxSteps && p.Setting("dispatch.paused") != "true" && TryClaim() is { } lease) { await RunLeased(lease, ct); n++; Tick(); }
        return n;
    }

    public AgentRunner.Lease? TryClaim()
    {
        var now = Ids.Ts(p.Clock.Now); var until = Ids.Ts(p.Clock.Now + LeaseDuration);
        return p.Db.Write((c, tx) =>
        {
            var r = Db.Row(c, tx, """
                UPDATE jobs SET state='leased', lease_owner=$w, lease_until=$u, fence=fence+1, attempts=attempts+1, updated_at=$n
                WHERE id=(SELECT id FROM jobs j WHERE ((state='queued' AND run_at<=$n) OR (state='leased' AND lease_until<$n))
                    AND (SELECT json_extract(checkpoint,'$.input.worker_pin') FROM executions
                         WHERE id=json_extract(j.payload,'$.execution_id')) IS $pin
                    ORDER BY priority DESC, run_at LIMIT 1)
                  AND NOT EXISTS (SELECT 1 FROM settings WHERE key='dispatch.paused' AND value='true')
                RETURNING id, payload, fence, attempts
                """, ("$pin", p.WorkerPin), ("$w", Id), ("$u", until), ("$n", now));
            if (r == null) return null;
            var exec = J.O((string)r["payload"]!)["execution_id"]!.ToString();
            var prev = Db.Scalar(c, tx, "SELECT state FROM executions WHERE id=$i", ("$i", exec)) as string;
            if (prev is "running" or "acquired") Platform.LogExec(c, tx, exec, "recovered", new JsonObject { ["worker"] = Id, ["fence"] = (long)r["fence"]! }, now);
            // R12: reclaiming a dead fence may leave held reservations; settle as uncertain (P31).
            if (prev == "running") p.ReconcileOrphanedHolds(c, tx, exec);
            if (prev is not ("cancelled" or "completed" or "failed"))
                Db.Exec(c, tx, "UPDATE executions SET state=CASE WHEN state='running' THEN 'running' ELSE 'acquired' END, updated_at=$n WHERE id=$i", ("$n", now), ("$i", exec));
            return new AgentRunner.Lease((string)r["id"]!, exec, (long)r["fence"]!, Id, (int)(long)r["attempts"]!);
        });
    }

    private async Task RunLeased(AgentRunner.Lease lease, CancellationToken stop)
    {
        using var renew = new CancellationTokenSource();
        var renewer = Task.Run(async () =>
        {
            while (!renew.IsCancellationRequested)
            {
                try { await Task.Delay(LeaseDuration / 3, renew.Token); } catch { return; }
                p.Db.Write((c, tx) => Db.Exec(c, tx, "UPDATE jobs SET lease_until=$u WHERE id=$j AND fence=$f AND lease_owner=$w", ("$u", Ids.Ts(p.Clock.Now + LeaseDuration)), ("$j", lease.JobId), ("$f", lease.Fence), ("$w", Id)));
            }
        });
        try { await _runner.RunStepAsync(lease, stop); }
        catch (FenceLostException) { /* another worker took over: our writes were refused */ }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"step {lease.ExecutionId}: {ex}");
            try
            {
                p.Db.Write((c, tx) =>
                {
                    // Cancellation ends the lease without advancing the fence. Only its current holder may retry or fail.
                    var failed = lease.Attempts >= 5;
                    var changed = Db.Exec(c, tx, """
                        UPDATE jobs SET state=$s, run_at=$r, last_error=$e, lease_owner=NULL, lease_until=NULL
                        WHERE id=$j AND fence=$f AND lease_owner=$w AND state='leased'
                        """, ("$s", failed ? "failed" : "queued"), ("$r", Ids.Ts(p.Clock.Now.AddSeconds(15 * lease.Attempts))),
                        ("$e", Platform.Truncate(ex.Message, 500)), ("$j", lease.JobId), ("$f", lease.Fence), ("$w", lease.Worker));
                    if (changed != 1) return 0;
                    if (failed)
                    {
                        var err = "internal: " + Platform.Truncate(ex.Message, 300);
                        Db.Exec(c, tx, "UPDATE executions SET state='failed', error=$e WHERE id=$i", ("$e", err), ("$i", lease.ExecutionId));
                        p.ApplyMissionFromExecution(c, tx, lease.ExecutionId, "failed", err);
                    }
                    return 0;
                });
            }
            catch { }
        }
        finally { renew.Cancel(); await renewer; }
    }

    /// <summary>Fires due schedule triggers and event triggers (by event cursor). Each firing is deduplicated.</summary>
    public void Tick()
    {
        if (p.MessageWorker != null) return; // No schedule or event triggers in this host.
        // R49: pending approvals past expires_at end their waits even when dispatch is paused.
        p.ExpireDueApprovals();
        if (p.LocalMissions != null) return; // Dedicated to pinned mission jobs, no general triggers.
        var now = p.Clock.Now;
        if (p.Setting("dispatch.paused") == "true") return;
        foreach (var t in p.Db.Read(c => Db.Rows(c, null, "SELECT * FROM triggers WHERE enabled=1 AND kind IN ('interval','daily') AND next_at<=$n", ("$n", Ids.Ts(now)))))
            Fire(t, $"trigger:{t["id"]}:{t["next_at"]}", new JsonObject { ["prompt"] = (string)t["prompt"]!, ["scheduled_for"] = (string)t["next_at"]! }, () =>
            {
                var next = Scheduling.Next((string)t["kind"]!, (string)t["spec"]!, now);
                p.Db.Write((c, tx) => Db.Exec(c, tx, "UPDATE triggers SET next_at=$nx, last_fired_at=$n WHERE id=$i", ("$nx", Ids.Ts(next!.Value)), ("$n", Ids.Ts(now)), ("$i", t["id"])));
            });

        var cursor = long.TryParse(p.Setting("triggers.event_cursor"), out var cur) ? cur : p.LastEventSeq();
        var evTriggers = p.Db.Read(c => Db.Rows(c, null, "SELECT * FROM triggers WHERE enabled=1 AND kind='event'"));
        var events = p.Db.Read(c => Db.Rows(c, null, "SELECT seq, type, subject_id, payload, causation_depth, correlation_id, actor_id FROM events WHERE seq>$s ORDER BY seq LIMIT 500", ("$s", cursor)));
        foreach (var e in events)
            foreach (var t in evTriggers.Where(t => Authz.ActionMatches((string)t["spec"]!, (string)e["type"]!) && e["actor_id"] as string != (string)t["agent_id"]!))
            {
                if ((long)e["causation_depth"]! >= p.Options.MaxChainDepth) continue;
                Fire(t, $"trigger:{t["id"]}:evt:{e["seq"]}", new JsonObject { ["prompt"] = (string)t["prompt"]!, ["event"] = new JsonObject { ["type"] = (string)e["type"]!, ["subject_id"] = e["subject_id"] as string, ["payload"] = J.P(e["payload"] as string) } },
                    null, checked((int)(long)e["causation_depth"]! + 1), e["correlation_id"] as string);
            }
        if (events.Count > 0 || p.Setting("triggers.event_cursor") == null)
        {
            var last = events.Count > 0 ? (long)events[^1]["seq"]! : cursor;
            p.Db.Write((c, tx) => Db.Exec(c, tx, "INSERT INTO settings(key,value) VALUES('triggers.event_cursor',$v) ON CONFLICT(key) DO UPDATE SET value=$v", ("$v", last.ToString())));
        }
    }

    private void Fire(Dictionary<string, object?> t, string dedupe, JsonObject input, Action? after, int depth = 0, string? correlation = null)
    {
        try
        {
            var creator = (string)t["created_by"]!;
            var actor = p.ActorFor(creator, null, correlation, depth);
            // Triggers act with their creator's current authority (recomputed now; revoked authority stops them).
            var fired = p.Db.Write((c, tx) =>
            {
                var agent = (string)t["agent_id"]!;
                Authz.Require(c, tx, p.Clock, actor, "triggers.fire", Platform.OrgOf(c, tx, "agents", agent, "home_org_id"));
                // A grant to schedule an agent is not a grant to observe another conversation.
                // Check the current message authority in this same transaction, including for wildcard rules.
                if (input["event"] is JsonObject source)
                    RequireEventAuthority(c, tx, p.Clock, (string)t["id"]!, agent, source, dedupe);
                // Only an explicitly paired fallback shares the direct obligation.
                // The message transaction committed its receipt and direct job together.
                if (input["event"] is JsonObject message && message["type"]?.ToString() == "message.created" &&
                    Db.Scalar(c, tx, """
                        SELECT 1 FROM agents a JOIN jobs j ON j.dedupe_key=$key
                        WHERE a.id=$a AND json_extract(a.activation,'$.message_fallback_trigger')=$rule
                        """, ("$key", $"msg:{message["subject_id"]}:{agent}"), ("$a", agent), ("$rule", t["id"])) != null)
                    return false;
                // Lifecycle notifications (including those without an actor) can
                // recursively schedule their own observer. Follow only persisted
                // event inputs, never a prompt, counter or shared global flag.
                if (input["event"] is JsonObject ev && ev["type"]?.ToString().StartsWith("execution.", StringComparison.Ordinal) == true &&
                    Db.Scalar(c, tx, """
                        WITH RECURSIVE lineage(id) AS (
                            SELECT $source
                            UNION
                            SELECT json_extract(e.checkpoint,'$.input.event.subject_id')
                            FROM lineage l JOIN executions e ON e.id=l.id
                            WHERE e.trigger LIKE 'trigger:event:%'
                              AND json_extract(e.checkpoint,'$.input.event.type') LIKE 'execution.%'
                            UNION
                            SELECT json_extract(e.checkpoint,'$.spawned_by')
                            FROM lineage l JOIN executions e ON e.id=l.id
                            WHERE json_type(e.checkpoint,'$.spawned_by')='text'
                        )
                        SELECT 1 FROM lineage l JOIN executions e ON e.id=l.id WHERE e.trigger=$rule LIMIT 1
                        """, ("$source", ev["subject_id"]?.ToString()), ("$rule", $"trigger:event:{t["id"]}")) != null)
                    return false;
                var trig = new Ctx(p, actor with { Kind = "service" }, c, tx);
                p.EnqueueRun(trig, agent, null, $"trigger:{t["kind"]}:{t["id"]}", input, dedupe);
                return true;
            });
            if (fired) p.NotifyEvents();
        }
        catch (DomainException ex)
        {
            p.Db.Write((c, tx) => { Journal.Audit(c, tx, p.Clock, null, "triggers.fire", null, new JsonObject { ["trigger"] = (string)t["id"]! }, "error:" + ex.Code); return 0; });
        }
        after?.Invoke();
    }

    // A queued event is not a permanent grant. Resolve the originating rule and
    // its creator from the database, never from values inside the event payload.
    internal static void RequireEventAuthority(SqliteConnection c, SqliteTransaction tx, IClock clock,
        string ruleId, string agent, JsonObject? ev, string? dedupe)
    {
        var prefix = $"trigger:{ruleId}:evt:";
        if (ev == null || dedupe == null || !dedupe.StartsWith(prefix, StringComparison.Ordinal) ||
            !long.TryParse(dedupe.AsSpan(prefix.Length), out var seq) || dedupe != prefix + seq)
            throw new DomainException("forbidden", "Missing event binding", 403);
        var row = Db.Row(c, tx, """
            SELECT p.id,p.is_owner,p.kind,t.spec,v.organization_id,v.type,v.subject_id,v.payload
            FROM triggers t JOIN principals p ON p.id=t.created_by AND p.state='active'
            JOIN events v ON v.seq=$seq
            WHERE t.id=$r AND t.agent_id=$a AND t.kind='event' AND t.enabled=1
            """, ("$r", ruleId), ("$a", agent), ("$seq", seq));
        if (row == null || !Authz.ActionMatches((string)row["spec"]!, (string)row["type"]!) ||
            row["type"] as string != ev["type"]?.ToString() || row["subject_id"] as string != ev["subject_id"]?.ToString() ||
            !JsonNode.DeepEquals(J.P((string)row["payload"]!), ev["payload"]))
            throw new DomainException("forbidden", "Missing event authority", 403);
        var creator = new Actor((string)row["id"]!, (long)row["is_owner"]! == 1, (string)row["kind"]!);
        Authz.Require(c, tx, clock, creator, "triggers.fire", Platform.OrgOf(c, tx, "agents", agent, "home_org_id"));
        if (!CanObserveConversationEvent(c, tx, creator, agent, ev, row["organization_id"] as string))
            throw new DomainException("forbidden", "Conversation event is no longer authorized", 403);
    }

    private static bool CanObserveConversationEvent(SqliteConnection c, SqliteTransaction tx, Actor creator, string agent, JsonObject ev, string? org)
    {
        var type = ev["type"]!.GetValue<string>();
        var subject = ev["subject_id"]?.GetValue<string>();
        var home = Platform.OrgOf(c, tx, "agents", agent, "home_org_id");
        if (org != null && org != home) return false;
        if (type.StartsWith("execution.", StringComparison.Ordinal))
        {
            // Default message activation also emits a queue event containing the message id.
            // Resolve the server-written trigger and refuse inconsistent event projections.
            var trigger = Db.Scalar(c, tx, """
                SELECT e.trigger FROM executions e JOIN agents a ON a.id=e.agent_id
                WHERE e.id=$s AND a.home_org_id IS $home AND (e.mission_id IS NULL OR EXISTS
                    (SELECT 1 FROM missions m WHERE m.id=e.mission_id AND m.organization_id=$home))
                """, ("$s", subject), ("$home", home)) as string;
            if (trigger == null || (type == "execution.queued" && ev["payload"]?["trigger"]?.ToString() != trigger)) return false;
            const string prefix = "message:";
            if (!trigger.StartsWith(prefix, StringComparison.Ordinal)) return home != null || creator.IsOwner;
            subject = trigger[prefix.Length..];
        }
        else if (type is not ("conversation.created" or "message.created"))
            return org != null || (home == null && creator.IsOwner && type.StartsWith("custom.", StringComparison.Ordinal));
        // Resolve the actual conversation from its canonical rows, rather than trusting an event payload.
        var conversation = type == "conversation.created"
            ? Db.Scalar(c, tx, "SELECT id FROM conversations WHERE id=$s", ("$s", subject)) as string
            : Db.Scalar(c, tx, "SELECT conversation_id FROM messages WHERE id=$s", ("$s", subject)) as string;
        // A participant-room event cannot activate another rule or bypass its pinned worker.
        if (conversation is null || Platform.ParticipantRoom(c,tx,conversation)) return false;

        bool Member(string principal) => Db.Scalar(c, tx,
            "SELECT 1 FROM participants WHERE conversation_id=$c AND principal_id=$p",
            ("$c", conversation), ("$p", principal)) is not null;
        // The institutional owner can observe conversations, but its agent cannot inherit that privilege.
        return Member(agent) && (creator.IsOwner || Member(creator.PrincipalId));
    }

    public void Dispose() { _lock?.Dispose(); }
}
