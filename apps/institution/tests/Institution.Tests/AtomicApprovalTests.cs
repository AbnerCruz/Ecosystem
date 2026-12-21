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
