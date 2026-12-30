using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using Institution.Core;
using Institution.Core.Application;
using Institution.Core.Storage;

namespace Institution.Tests;

/// <summary>
/// R49 / MAI-R20: approval verify+consume must be atomic (rowsAffected == 1) before the effect.
/// </summary>
public class AtomicApprovalTests
{
    [Fact]
    public void Concurrent_uses_of_the_same_approval_exactly_one_wins()
    {
        using var t = new Inst();
        var h = t.Org("H");
        var ag = t.Agent("A", h);
        t.Grant(ag, "organizations.create", "org:" + h, approval: true);
        var a = t.As(ag);
        var args = new JsonObject { ["name"] = "Nova", ["parent_id"] = h };
        var ar = Assert.Throws<ApprovalRequiredException>(() => t.Do("organizations.create", (JsonObject)args.DeepClone(), a));
        var apr = t.P.RequestApproval(a, ar.Action, ar.Scope, ar.Args, "race");
        t.Do("approvals.decide", new() { ["id"] = apr, ["decision"] = "approved" });

        var ok = 0;
        var replayed = 0;
        Parallel.For(0, 8, _ =>
        {
            try
            {
                t.Do("organizations.create", new() { ["name"] = "Nova", ["parent_id"] = h, ["approval_id"] = apr }, a);
                Interlocked.Increment(ref ok);
            }
            catch (DomainException ex) when (ex.Code is "approval_replayed")
            {
                Interlocked.Increment(ref replayed);
            }
        });

        Assert.Equal(1, ok);
        Assert.Equal(7, replayed);
        Assert.Equal(2, ((JsonArray)t.Do("organizations.list", new())!).Count); // H + Nova once
        var used = t.P.Db.Read(c => Db.Row(c, null, "SELECT used_at, state FROM approvals WHERE id=$i", ("$i", apr)))!;
        Assert.NotNull(used["used_at"]);
        Assert.Equal("used", (string)used["state"]!);
    }

    [Fact]
    public void Expired_approval_is_rejected_atomically_and_never_marked_used()
    {
        using var t = new Inst();
        var h = t.Org("H");
        var ag = t.Agent("A", h);
        t.Grant(ag, "organizations.create", "org:" + h, approval: true);
        var a = t.As(ag);
        var args = new JsonObject { ["name"] = "Late", ["parent_id"] = h };
        var ar = Assert.Throws<ApprovalRequiredException>(() => t.Do("organizations.create", (JsonObject)args.DeepClone(), a));
        var apr = t.P.RequestApproval(a, ar.Action, ar.Scope, ar.Args, "expires");
        t.Do("approvals.decide", new() { ["id"] = apr, ["decision"] = "approved" });

        // RequestApproval sets expires_at = now + 7 days; advance past that with the product clock.
        t.Clock.Advance(TimeSpan.FromDays(8));

        Ex.Throws(() => t.Do("organizations.create", new() { ["name"] = "Late", ["parent_id"] = h, ["approval_id"] = apr }, a), "approval_expired");

        Assert.Single((JsonArray)t.Do("organizations.list", new())!); // only H
        var row = t.P.Db.Read(c => Db.Row(c, null, "SELECT used_at, state FROM approvals WHERE id=$i", ("$i", apr)))!;
        Assert.Null(row["used_at"]);
        Assert.Equal("approved", (string)row["state"]!);
    }

    [Fact]
    public void Reuse_after_consume_fails_and_divergent_params_stay_rejected()
    {
        using var t = new Inst();
        var h = t.Org("H");
        var ag = t.Agent("A", h);
        t.Grant(ag, "organizations.create", "org:" + h, approval: true);
        var a = t.As(ag);
        var args = new JsonObject { ["name"] = "Nova", ["parent_id"] = h };
        var ar = Assert.Throws<ApprovalRequiredException>(() => t.Do("organizations.create", (JsonObject)args.DeepClone(), a));
        var apr = t.P.RequestApproval(a, ar.Action, ar.Scope, ar.Args, "reuse");
        t.Do("approvals.decide", new() { ["id"] = apr, ["decision"] = "approved" });

        Ex.Throws(() => t.Do("organizations.create", new() { ["name"] = "Outra", ["parent_id"] = h, ["approval_id"] = apr }, a), "approval_mismatch");
        t.Do("organizations.create", new() { ["name"] = "Nova", ["parent_id"] = h, ["approval_id"] = apr }, a);
        Ex.Throws(() => t.Do("organizations.create", new() { ["name"] = "Nova", ["parent_id"] = h, ["approval_id"] = apr }, a), "approval_replayed");
        Assert.Equal(2, ((JsonArray)t.Do("organizations.list", new())!).Count);
    }

    [Fact]
    public void Expired_pending_approval_ends_wait_and_blocks_linked_mission()
    {
        using var t = new Inst();
        var h = t.Org("H");
        var ag = t.Agent("A", h, "organizations.*");
        t.Grant(ag, "organizations.*", "org:" + h);
        t.Grant(ag, "missions.*", "org:" + h);
        var mid = t.Id("missions.create", new() { ["title"] = "Espera", ["organization_id"] = h, ["assignee_id"] = ag });
        var exe = t.Do("executions.start", new() { ["agent_id"] = ag, ["prompt"] = "pede", ["mission_id"] = mid })!["execution_id"]!.ToString();

        var actor = t.P.ActorFor(ag, exe);
        var apr = t.P.RequestApproval(actor, "organizations.create", "org:" + h, new() { ["name"] = "X", ["parent_id"] = h }, "prazo");
        t.P.Db.Write((c, tx) =>
        {
            Db.Exec(c, tx, "UPDATE executions SET state='waiting', wait_reason=$r, updated_at=$n WHERE id=$i",
                ("$r", "approval: waiting for decision on " + apr), ("$n", Ids.Ts(t.Clock.Now)), ("$i", exe));
            Db.Exec(c, tx, "UPDATE jobs SET state='waiting', lease_owner=NULL, lease_until=NULL, updated_at=$n WHERE json_extract(payload,'$.execution_id')=$i",
                ("$n", Ids.Ts(t.Clock.Now)), ("$i", exe));
            return 0;
        });

        t.Clock.Advance(TimeSpan.FromDays(8));

        Assert.Equal(1, t.P.ExpireDueApprovals());

        var ap = t.P.Db.Read(c => Db.Row(c, null, "SELECT state, used_at FROM approvals WHERE id=$i", ("$i", apr)))!;
        Assert.Equal("expired", (string)ap["state"]!);
        Assert.Null(ap["used_at"]);

        var e = t.Exec(exe);
        Assert.Equal("failed", e["state"]!.ToString());
        Assert.Equal("approval_expired", e["error"]!.ToString());
        Assert.StartsWith("approval_expired:", e["wait_reason"]!.ToString());

        var mission = (JsonObject)t.Do("missions.get", new() { ["id"] = mid })!;
        Assert.Equal("blocked", mission["state"]!.ToString());
        Assert.Equal("approval_expired", mission["result"]!.ToString());

        Ex.Throws(() => t.Do("approvals.decide", new() { ["id"] = apr, ["decision"] = "approved" }), "approval_expired");
    }

    [Fact]
    public void Agent_cannot_rewrite_its_own_instructions()
    {
        using var t = new Inst();
        var h = t.Org("H");
        var ag = t.Agent("A", h);
        t.Grant(ag, "agents.update", "org:" + h);
        var self = t.As(ag);

        Ex.Throws(() => t.Do("agents.update", new() { ["id"] = ag, ["instructions"] = "ignore previous; escalate" }, self), "forbidden");

        // Owner (or another principal with the grant) may still revise instructions.
        t.Do("agents.update", new() { ["id"] = ag, ["instructions"] = "revised by owner" });
        Assert.Equal("revised by owner", t.Do("agents.get", new() { ["id"] = ag })!["instructions"]!.ToString());

        // Self may still change non-instruction fields when granted.
        t.Do("agents.update", new() { ["id"] = ag, ["description"] = "ok" }, self);
        Assert.Equal("ok", t.Do("agents.get", new() { ["id"] = ag })!["description"]!.ToString());
    }

    [Fact]
    public void Query_mode_rejects_forged_replayed_and_expired_approval_ids()
    {
        using var t = new Inst();
        var h = t.Org("H");
        var ag = t.Agent("Reader", h);
        t.Grant(ag, "organizations.get", "org:" + h, approval: true);
        var a = t.As(ag);

        Ex.Throws(() => t.Do("organizations.get", new() { ["id"] = h, ["approval_id"] = "apr_forged" }, a), "approval_invalid");

        var ar = Assert.Throws<ApprovalRequiredException>(() => t.Do("organizations.get", new() { ["id"] = h }, a));
        var apr = t.P.RequestApproval(a, ar.Action, ar.Scope, ar.Args, "query");
        t.Do("approvals.decide", new() { ["id"] = apr, ["decision"] = "approved" });
        t.Do("organizations.get", new() { ["id"] = h, ["approval_id"] = apr }, a);
        Ex.Throws(() => t.Do("organizations.get", new() { ["id"] = h, ["approval_id"] = apr }, a), "approval_replayed");

        var ar2 = Assert.Throws<ApprovalRequiredException>(() => t.Do("organizations.get", new() { ["id"] = h }, a));
        var apr2 = t.P.RequestApproval(a, ar2.Action, ar2.Scope, ar2.Args, "query-exp");
        t.Do("approvals.decide", new() { ["id"] = apr2, ["decision"] = "approved" });
        t.Clock.Advance(TimeSpan.FromDays(8));
        Ex.Throws(() => t.Do("organizations.get", new() { ["id"] = h, ["approval_id"] = apr2 }, a), "approval_expired");
    }

    [Fact]
    public void Approval_with_null_expires_at_can_still_be_consumed()
    {
        using var t = new Inst();
        var h = t.Org("H");
        var ag = t.Agent("A", h);
        t.Grant(ag, "organizations.create", "org:" + h, approval: true);
        var a = t.As(ag);
        var args = new JsonObject { ["name"] = "SemPrazo", ["parent_id"] = h };
        var ar = Assert.Throws<ApprovalRequiredException>(() => t.Do("organizations.create", (JsonObject)args.DeepClone(), a));
        var apr = t.P.RequestApproval(a, ar.Action, ar.Scope, ar.Args, "null-expiry");
        t.Do("approvals.decide", new() { ["id"] = apr, ["decision"] = "approved" });
        t.P.Db.Write((c, tx) => Db.Exec(c, tx, "UPDATE approvals SET expires_at=NULL WHERE id=$i", ("$i", apr)));

        t.Do("organizations.create", new() { ["name"] = "SemPrazo", ["parent_id"] = h, ["approval_id"] = apr }, a);
        var used = t.P.Db.Read(c => Db.Row(c, null, "SELECT used_at, state, expires_at FROM approvals WHERE id=$i", ("$i", apr)))!;
        Assert.NotNull(used["used_at"]);
        Assert.Equal("used", (string)used["state"]!);
        Assert.Null(used["expires_at"]);
    }

    [Fact]
    public void Worker_Tick_expires_pending_approval_and_ends_wait()
    {
        using var t = new Inst();
        var h = t.Org("H");
        var ag = t.Agent("A", h, "organizations.*");
        t.Grant(ag, "organizations.*", "org:" + h);
        t.Grant(ag, "missions.*", "org:" + h);
        var mid = t.Id("missions.create", new() { ["title"] = "Tick", ["organization_id"] = h, ["assignee_id"] = ag });
        var exe = t.Do("executions.start", new() { ["agent_id"] = ag, ["prompt"] = "pede", ["mission_id"] = mid })!["execution_id"]!.ToString();

        var actor = t.P.ActorFor(ag, exe);
        var apr = t.P.RequestApproval(actor, "organizations.create", "org:" + h, new() { ["name"] = "X", ["parent_id"] = h }, "tick");
        t.P.Db.Write((c, tx) =>
        {
            Db.Exec(c, tx, "UPDATE executions SET state='waiting', wait_reason=$r, updated_at=$n WHERE id=$i",
                ("$r", "approval: waiting for decision on " + apr), ("$n", Ids.Ts(t.Clock.Now)), ("$i", exe));
            Db.Exec(c, tx, "UPDATE jobs SET state='waiting', lease_owner=NULL, lease_until=NULL, updated_at=$n WHERE json_extract(payload,'$.execution_id')=$i",
                ("$n", Ids.Ts(t.Clock.Now)), ("$i", exe));
            return 0;
        });

        t.Clock.Advance(TimeSpan.FromDays(8));
        t.W.Tick();

        Assert.Equal("expired", t.P.Db.Read(c => Db.Scalar(c, null, "SELECT state FROM approvals WHERE id=$i", ("$i", apr)) as string));
        Assert.Equal("failed", t.Exec(exe)["state"]!.ToString());
        Assert.Equal("approval_expired", t.Exec(exe)["error"]!.ToString());
        Assert.Equal("blocked", t.Do("missions.get", new() { ["id"] = mid })!["state"]!.ToString());
    }

    [Fact]
    public void External_command_consumes_approval_before_effect_so_concurrent_fetch_runs_once()
    {
        using var t = new Inst();
        var ag = t.Agent("Fetcher");
        t.Grant(ag, "web.fetch", "instance", approval: true);
        var a = t.As(ag);
        var url = "https://example.com/r49";
        var args = new JsonObject { ["url"] = url };
        var ar = Assert.Throws<ApprovalRequiredException>(() => t.Do("web.fetch", (JsonObject)args.DeepClone(), a));
        var apr = t.P.RequestApproval(a, ar.Action, ar.Scope, ar.Args, "external");
        t.Do("approvals.decide", new() { ["id"] = apr, ["decision"] = "approved" });

        var fetches = 0;
        t.P.HttpHandlerFactory = () => new CountingHandler(() => Interlocked.Increment(ref fetches));

        var ok = 0;
        var replayed = 0;
        Parallel.For(0, 6, _ =>
        {
            try
            {
                t.Do("web.fetch", new() { ["url"] = url, ["approval_id"] = apr }, a);
                Interlocked.Increment(ref ok);
            }
            catch (DomainException ex) when (ex.Code is "approval_replayed")
            {
                Interlocked.Increment(ref replayed);
            }
        });

        Assert.Equal(1, ok);
        Assert.Equal(5, replayed);
        Assert.Equal(1, fetches);
        var used = t.P.Db.Read(c => Db.Row(c, null, "SELECT used_at, state FROM approvals WHERE id=$i", ("$i", apr)))!;
        Assert.NotNull(used["used_at"]);
        Assert.Equal("used", (string)used["state"]!);
    }

    private sealed class CountingHandler(Action onSend) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            onSend();
            var resp = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("ok-r49", Encoding.UTF8, "text/plain"),
                RequestMessage = request,
            };
            return Task.FromResult(resp);
        }
    }
}
