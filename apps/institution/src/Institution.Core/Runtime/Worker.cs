using System.Text.Json.Nodes;
using Institution.Core.Application;
using Institution.Core.Storage;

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
            var max = int.TryParse(p.Setting("runs.max_concurrent"), out var m) ? Math.Clamp(m, 1, 8) : p.Options.MaxConcurrentRuns;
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
                WHERE id=(SELECT id FROM jobs WHERE (state='queued' AND run_at<=$n) OR (state='leased' AND lease_until<$n) ORDER BY priority DESC, run_at LIMIT 1)
                RETURNING id, payload, fence, attempts
                """, ("$w", Id), ("$u", until), ("$n", now));
            if (r == null) return null;
            var exec = J.O((string)r["payload"]!)["execution_id"]!.ToString();
            var prev = Db.Scalar(c, tx, "SELECT state FROM executions WHERE id=$i", ("$i", exec)) as string;
            if (prev is "running" or "acquired") Platform.LogExec(c, tx, exec, "recovered", new JsonObject { ["worker"] = Id, ["fence"] = (long)r["fence"]! }, now);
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
                    if (Db.Scalar(c, tx, "SELECT 1 FROM jobs WHERE id=$j AND fence=$f", ("$j", lease.JobId), ("$f", lease.Fence)) == null) return 0;
                    var failed = lease.Attempts >= 5;
                    Db.Exec(c, tx, "UPDATE jobs SET state=$s, run_at=$r, last_error=$e, lease_owner=NULL, lease_until=NULL WHERE id=$j",
                        ("$s", failed ? "failed" : "queued"), ("$r", Ids.Ts(p.Clock.Now.AddSeconds(15 * lease.Attempts))), ("$e", Platform.Truncate(ex.Message, 500)), ("$j", lease.JobId));
                    if (failed) Db.Exec(c, tx, "UPDATE executions SET state='failed', error=$e WHERE id=$i", ("$e", "internal: " + Platform.Truncate(ex.Message, 300)), ("$i", lease.ExecutionId));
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
        var now = p.Clock.Now;
        if (p.Setting("dispatch.paused") == "true") return;
        foreach (var t in p.Db.Read(c => Db.Rows(c, null, "SELECT * FROM triggers WHERE enabled=1 AND kind IN ('interval','daily') AND next_at<=$n", ("$n", Ids.Ts(now)))))
        {
            // Overlap policy "skip" (as Temporal schedules): while a run started by this trigger, or any run of the same agent, is unfinished,
            // a due timed firing is skipped, never stacked (real-AI run 4: a wake started a 2nd run on the mission the agent was already doing).
            var busy = p.Db.Read(c => Db.Scalar(c, null, "SELECT id FROM executions WHERE (trigger=$t OR agent_id=$a) AND state NOT IN ('completed','failed','cancelled') LIMIT 1", ("$t", $"trigger:{t["kind"]}:{t["id"]}"), ("$a", (string)t["agent_id"]!)) as string);
            if (busy != null)
            {
                var nx = Scheduling.Next((string)t["kind"]!, (string)t["spec"]!, now);
                p.Db.Write((c, tx) =>
                {
                    Db.Exec(c, tx, "UPDATE triggers SET next_at=$nx WHERE id=$i", ("$nx", Ids.Ts(nx!.Value)), ("$i", t["id"]));
                    Journal.Audit(c, tx, p.Clock, null, "triggers.fire", null, new JsonObject { ["trigger"] = (string)t["id"]!, ["skipped_because_running"] = busy }, "skipped:overlap");
                    return 0;
                });
                continue;
            }
            Fire(t, $"trigger:{t["id"]}:{t["next_at"]}", new JsonObject { ["prompt"] = (string)t["prompt"]!, ["scheduled_for"] = (string)t["next_at"]! }, () =>
            {
                var next = Scheduling.Next((string)t["kind"]!, (string)t["spec"]!, now);
                p.Db.Write((c, tx) => Db.Exec(c, tx, "UPDATE triggers SET next_at=$nx, last_fired_at=$n WHERE id=$i", ("$nx", Ids.Ts(next!.Value)), ("$n", Ids.Ts(now)), ("$i", t["id"])));
            });
        }

        var cursor = long.TryParse(p.Setting("triggers.event_cursor"), out var cur) ? cur : p.LastEventSeq();
        var evTriggers = p.Db.Read(c => Db.Rows(c, null, "SELECT * FROM triggers WHERE enabled=1 AND kind='event'"));
        var events = p.Db.Read(c => Db.Rows(c, null, "SELECT seq, type, subject_id, payload, causation_depth, correlation_id, actor_id FROM events WHERE seq>$s ORDER BY seq LIMIT 500", ("$s", cursor)));
        foreach (var e in events)
            foreach (var t in evTriggers.Where(t => Authz.ActionMatches((string)t["spec"]!, (string)e["type"]!) && e["actor_id"] as string != (string)t["agent_id"]!))
            {
                if ((long)e["causation_depth"]! >= p.Options.MaxChainDepth) continue;
                Fire(t, $"trigger:{t["id"]}:evt:{e["seq"]}", new JsonObject { ["prompt"] = (string)t["prompt"]!, ["event"] = new JsonObject { ["type"] = (string)e["type"]!, ["subject_id"] = e["subject_id"] as string, ["payload"] = J.P(e["payload"] as string) } },
                    null, (int)(long)e["causation_depth"]!, e["correlation_id"] as string);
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
            p.Db.Write((c, tx) =>
            {
                Authz.Require(c, tx, p.Clock, actor, "triggers.fire", Platform.OrgOf(c, tx, "agents", (string)t["agent_id"]!, "home_org_id"));
                var trig = new Ctx(p, actor with { Kind = "service" }, c, tx);
                p.EnqueueRun(trig, (string)t["agent_id"]!, null, $"trigger:{t["kind"]}:{t["id"]}", input, dedupe);
                return 0;
            });
            p.NotifyEvents();
        }
        catch (DomainException ex)
        {
            p.Db.Write((c, tx) => { Journal.Audit(c, tx, p.Clock, null, "triggers.fire", null, new JsonObject { ["trigger"] = (string)t["id"]! }, "error:" + ex.Code); return 0; });
        }
        after?.Invoke();
    }

    public void Dispose() { _lock?.Dispose(); }
}
