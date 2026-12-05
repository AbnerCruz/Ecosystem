using System.Text.Json.Nodes;
using Institution.Core;
using Institution.Core.Application;
using Institution.Core.Storage;

namespace Institution.Tests;

/// <summary>
/// Acceptance tests of the SIMULATED cash and fictional payroll (docs/caixa/PLANO.md).
/// No real money, bank, provider or network: the ledger and the payout gateway are internal simulations.
/// </summary>
public class CashTests
{
    private sealed class Cx : IDisposable
    {
        public Inst T { get; } = new();
        public string Org { get; }
        public string Caixa { get; }
        public Cx() { Org = T.Org("Casa"); Caixa = Acc("Caixa", "cash"); }
        public string Acc(string name, string kind = "cash", string cur = "BRL") => T.Id("cash.accounts.create", new() { ["org_id"] = Org, ["name"] = name, ["currency"] = cur, ["kind"] = kind });
        public JsonObject Inflow(string amount, string rf, string src = "doacao fictícia", string? acc = null, Actor? as_ = null)
            => (JsonObject)T.Do("cash.entry.record", new() { ["account_id"] = acc ?? Caixa, ["amount"] = amount, ["source"] = src, ["ref"] = rf }, as_)!;
        public long Bal(string acc) => long.Parse(((JsonObject)T.Do("cash.balance", new() { ["account_id"] = acc })!)["amount_minor"]!.ToString());
        public long LedgerCount() => T.P.Db.Read(c => Convert.ToInt64(Db.Scalar(c, null, "SELECT COUNT(*) FROM cx_transactions")));
        public string Batch(params (string label, string amount)[] items)
            => T.Id("cash.payroll.create_batch", new()
            {
                ["org_id"] = Org, ["from_account_id"] = Caixa, ["period"] = "2026-12",
                ["items"] = new JsonArray(items.Select(i => (JsonNode)new JsonObject { ["label"] = i.label, ["amount"] = i.amount }).ToArray()),
            });
        public JsonObject GetBatch(string id) => (JsonObject)T.Do("cash.payroll.get", new() { ["batch_id"] = id })!;
        public string[] ItemStates(string id) => ((JsonArray)GetBatch(id)["items"]!).Select(i => i!["state"]!.ToString()).ToArray();
        public string ItemId(string batch, int n) => ((JsonArray)GetBatch(batch)["items"]!)[n]!["id"]!.ToString();
        public string Policy(string name, JsonArray then, JsonArray? when = null, string on = "inflow")
            => T.Id("cash.policies.create", new() { ["org_id"] = Org, ["name"] = name, ["on"] = on, ["when"] = when ?? new JsonArray(), ["then"] = then });
        public void Dispose() => T.Dispose();
    }

    [Fact] // Money is exact: integers in minimum units per currency, never floating point
    public void Money_is_exact_integer_minor_units_per_currency()
    {
        Assert.Equal(100000L, Money.Parse("1000.00", "BRL"));
        Assert.Equal(30L, Money.Parse("0.10", "BRL") + Money.Parse("0.20", "BRL"));
        Assert.Equal(1000L, Money.Parse("1000", "JPY")); // JPY has no minor unit
        Assert.Equal(1500L, Money.Parse("1.500", "KWD")); // KWD has three
        Assert.Throws<DomainException>(() => Money.Parse("10.001", "BRL"));
        Assert.Throws<DomainException>(() => Money.Parse("1e3", "BRL"));
        Assert.Throws<DomainException>(() => Money.Parse("-1.00", "BRL"));
        Assert.Throws<DomainException>(() => Money.Parse("1.5", "JPY"));
        Assert.Equal(3333L, Money.Percent(33333, 1000)); // 10% of 333.33 floors to 33.33
        Assert.Equal("R$ 1.000,00", Money.Display(100000, "BRL"));
    }

    [Fact] // No policy: money coming in is recorded and NOTHING is allocated
    public void Inflow_without_a_policy_allocates_nothing()
    {
        using var c = new Cx();
        var reserva = c.Acc("Reserva 10%");
        var r = c.Inflow("1000.00", "pix-001");
        Assert.Equal(100000, c.Bal(c.Caixa));
        Assert.Equal(0, c.Bal(reserva));
        Assert.Empty((JsonArray)r["allocations"]!);
    }

    [Fact] // The owner composes the rule: 10% to a reserve, only because they chose it
    public void Inflow_allocates_10_percent_only_when_the_owner_chose_that_policy()
    {
        using var c = new Cx();
        var reserva = c.Acc("Reserva 10%");
        c.Policy("dízimo da casa", new JsonArray(new JsonObject { ["type"] = "allocate", ["percent_bps"] = 1000, ["to_account_id"] = reserva }));
        var r = c.Inflow("1000.00", "pix-002");
        Assert.Equal(90000, c.Bal(c.Caixa));
        Assert.Equal(10000, c.Bal(reserva));
        Assert.Equal("executed", ((JsonArray)r["allocations"]!)[0]!["state"]!.ToString());
        // The same bank notice delivered twice does not double anything.
        var before = c.LedgerCount();
        var again = c.Inflow("1000.00", "pix-002");
        Assert.True(again["replayed"]!.GetValue<bool>());
        Assert.Equal(before, c.LedgerCount());
        Assert.Equal(90000, c.Bal(c.Caixa)); Assert.Equal(10000, c.Bal(reserva));
    }

    [Fact] // Conditions are part of the rule: a policy only fires when the owner's condition holds
    public void Policy_conditions_gate_the_action()
    {
        using var c = new Cx();
        var reserva = c.Acc("Reserva");
        c.Policy("só entradas grandes", new JsonArray(new JsonObject { ["type"] = "allocate", ["percent_bps"] = 1000, ["to_account_id"] = reserva }),
            when: new JsonArray(new JsonObject { ["field"] = "amount_minor", ["op"] = "gte", ["value"] = 50000 }));
        c.Inflow("200.00", "p1");
        Assert.Equal(0, c.Bal(reserva));
        c.Inflow("500.00", "p2");
        Assert.Equal(5000, c.Bal(reserva));
        // The owner can switch it off.
        var pid = ((JsonArray)c.T.Do("cash.policies.list", new() { ["org_id"] = c.Org })!)[0]!["id"]!.ToString();
        c.T.Do("cash.policies.set_enabled", new() { ["id"] = pid, ["enabled"] = false });
        c.Inflow("900.00", "p3");
        Assert.Equal(5000, c.Bal(reserva));
    }

    [Fact] // Reconciliation compares the ledger with the (simulated) provider and a declared statement
    public void Reconciliation_detects_divergence()
    {
        using var c = new Cx();
        c.Inflow("1000.00", "r1");
        var b = c.Batch(("Pessoa Fictícia A", "100.00"), ("Pessoa Fictícia B", "200.00"));
        c.T.Do("cash.payroll.reserve", new() { ["batch_id"] = b });
        c.T.Do("cash.payroll.approve", new() { ["batch_id"] = b });
        c.T.Do("cash.payroll.send", new() { ["batch_id"] = b });
        var clean = (JsonObject)c.T.Do("cash.reconcile", new() { ["org_id"] = c.Org, ["statement"] = new JsonArray(new JsonObject { ["account_id"] = c.Caixa, ["balance"] = "700.00" }) })!;
        Assert.True(clean["ok"]!.GetValue<bool>(), clean.ToJsonString());
        // The provider says it moved a different amount than the ledger holds.
        c.T.P.Db.Write((cn, tx) => Db.Exec(cn, tx, "UPDATE cx_gateway_calls SET amount_minor=amount_minor+1 WHERE item_id=$i", ("$i", c.ItemId(b, 0))));
        var bad = (JsonObject)c.T.Do("cash.reconcile", new() { ["org_id"] = c.Org, ["statement"] = new JsonArray(new JsonObject { ["account_id"] = c.Caixa, ["balance"] = "650.00" }) })!;
        Assert.False(bad["ok"]!.GetValue<bool>());
        var kinds = ((JsonArray)bad["divergences"]!).Select(d => d!["kind"]!.ToString()).ToList();
        Assert.Contains("gateway_amount_mismatch", kinds);
        Assert.Contains("statement_mismatch", kinds);
    }

    [Fact] // reserve -> approve -> simulated send -> confirm, with one item reversed
    public void Fictional_payroll_goes_through_every_distinct_state_with_one_reversal()
    {
        using var c = new Cx();
        c.Inflow("1000.00", "f1");
        var b = c.Batch(("Pessoa Fictícia A", "100.00"), ("Pessoa Fictícia B", "250.50"), ("Pessoa Fictícia C", "49.50"));
        Assert.Equal(new[] { "draft", "draft", "draft" }, c.ItemStates(b));
        Assert.Equal(100000, c.Bal(c.Caixa)); // drafting moves nothing
        c.T.Do("cash.payroll.reserve", new() { ["batch_id"] = b });
        Assert.Equal(60000, c.Bal(c.Caixa)); // 400.00 held, still ours
        Assert.All(c.ItemStates(b), s => Assert.Equal("reserved", s));
        Ex.Throws(() => c.T.Do("cash.payroll.send", new() { ["batch_id"] = b }), "not_approved");
        c.T.Do("cash.payroll.approve", new() { ["batch_id"] = b });
        c.T.Do("cash.payroll.send", new() { ["batch_id"] = b });
        Assert.All(c.ItemStates(b), s => Assert.Equal("sent", s));
        Assert.Equal(60000, c.Bal(c.Caixa)); // sent is not yet confirmed: money is in transit
        var confirmItems = new JsonArray(c.ItemId(b, 0), c.ItemId(b, 2));
        c.T.Do("cash.payroll.confirm", new() { ["batch_id"] = b, ["item_ids"] = confirmItems });
        Assert.Equal(new[] { "confirmed", "sent", "confirmed" }, c.ItemStates(b));
        c.T.Do("cash.payroll.reverse_item", new() { ["item_id"] = c.ItemId(b, 1), ["reason"] = "dado bancário fictício errado" });
        Assert.Equal(new[] { "confirmed", "reversed", "confirmed" }, c.ItemStates(b));
        Assert.Equal(60000 + 25050, c.Bal(c.Caixa)); // only the reversed item came back
        var rec = (JsonObject)c.T.Do("cash.reconcile", new() { ["org_id"] = c.Org })!;
        Assert.True(rec["ok"]!.GetValue<bool>(), rec.ToJsonString());
        Ex.Throws(() => c.T.Do("cash.payroll.reverse_item", new() { ["item_id"] = c.ItemId(b, 1), ["reason"] = "de novo" }), "invalid_state");
    }

    [Fact] // reserving more than the cash holds is refused and moves nothing
    public void Reserve_without_funds_is_refused_and_changes_nothing()
    {
        using var c = new Cx();
        c.Inflow("100.00", "f2");
        var b = c.Batch(("Pessoa Fictícia A", "100.01"));
        Ex.Throws(() => c.T.Do("cash.payroll.reserve", new() { ["batch_id"] = b }), "insufficient_funds");
        Assert.Equal(10000, c.Bal(c.Caixa));
        Assert.Equal("draft", c.ItemStates(b)[0]);
    }

    [Fact] // a restart in the middle of sending never pays anybody twice
    public void Restart_in_the_middle_of_the_batch_does_not_pay_twice()
    {
        using var c = new Cx();
        c.Inflow("1000.00", "f3");
        var b = c.Batch(("A", "100.00"), ("B", "100.00"), ("C", "100.00"), ("D", "100.00"));
        c.T.Do("cash.payroll.reserve", new() { ["batch_id"] = b });
        c.T.Do("cash.payroll.approve", new() { ["batch_id"] = b });
        var second = c.ItemId(b, 1);
        // Crash window: the provider accepted item 2, the service died before recording it.
        c.T.P.CashFault = stage => { if (stage == "after_gateway:" + second) throw new InvalidOperationException("simulated crash"); };
        Assert.Throws<InvalidOperationException>(() => c.T.Do("cash.payroll.send", new() { ["batch_id"] = b }));
        Assert.Equal(new[] { "sent", "pending", "reserved", "reserved" }, c.ItemStates(b)); // pending = outcome not yet known to us
        Ex.Throws(() => c.T.Do("cash.payroll.reverse_item", new() { ["item_id"] = second, ["reason"] = "x" }), "outcome_unknown");
        // New process on the same data.
        var p2 = new Platform(new PlatformOptions { DataDir = c.T.Dir }, c.T.Clock);
        var owner2 = p2.Authenticate(c.T.OwnerToken)!;
        p2.Execute(owner2, "cash.payroll.send", new JsonObject { ["batch_id"] = b });
        Assert.Equal(new[] { "sent", "sent", "sent", "sent" }, c.ItemStates(b));
        Assert.Equal(4, c.T.P.Db.Read(cn => Convert.ToInt64(Db.Scalar(cn, null, "SELECT COUNT(*) FROM cx_gateway_calls"))));
        Assert.Equal(60000, c.Bal(c.Caixa));
        // Sending again is a no-op for items already sent.
        p2.Execute(owner2, "cash.payroll.send", new JsonObject { ["batch_id"] = b });
        Assert.Equal(4, c.T.P.Db.Read(cn => Convert.ToInt64(Db.Scalar(cn, null, "SELECT COUNT(*) FROM cx_gateway_calls"))));
        Assert.True(((JsonObject)p2.Execute(owner2, "cash.reconcile", new JsonObject { ["org_id"] = c.Org })!)["ok"]!.GetValue<bool>());
    }

    [Fact] // an agent without a grant cannot move money, in any command
    public void Agent_without_grant_cannot_move_money()
    {
        using var c = new Cx();
        c.Inflow("1000.00", "g1");
        var other = c.Acc("Outra");
        var ag = c.T.Agent("Tesoureira", c.Org, "cash.*");
        var a = c.T.As(ag);
        Ex.Throws(() => c.Inflow("5.00", "g2", as_: a), "forbidden");
        Ex.Throws(() => c.T.Do("cash.transfer", new() { ["from_account_id"] = c.Caixa, ["to_account_id"] = other, ["amount"] = "10.00", ["ref"] = "t1", ["reason"] = "x" }, a), "forbidden");
        Ex.Throws(() => c.T.Do("cash.payroll.create_batch", new() { ["org_id"] = c.Org, ["from_account_id"] = c.Caixa, ["period"] = "2026-12", ["items"] = new JsonArray() }, a), "forbidden");
        Ex.Throws(() => c.T.Do("cash.balance", new() { ["account_id"] = c.Caixa }, a), "forbidden");
        Assert.Equal(100000, c.Bal(c.Caixa)); Assert.Equal(0, c.Bal(other));
        // Having the tool is not authority; the grant is, and it is scoped to the organization.
        var outside = c.T.Org("Fora");
        c.T.Grant(ag, "cash.transfer", "org:" + outside);
        Ex.Throws(() => c.T.Do("cash.transfer", new() { ["from_account_id"] = c.Caixa, ["to_account_id"] = other, ["amount"] = "10.00", ["ref"] = "t2", ["reason"] = "x" }, a), "forbidden");
        c.T.Grant(ag, "cash.transfer", "org:" + c.Org);
        var ok = (JsonObject)c.T.Do("cash.transfer", new() { ["from_account_id"] = c.Caixa, ["to_account_id"] = other, ["amount"] = "10.00", ["ref"] = "t3", ["reason"] = "iniciativa" }, a)!;
        Assert.Equal("executed", ok["state"]!.ToString());
        Assert.Equal(1000, c.Bal(other));
        // It cannot approve its own escalations nor resolve intents: that is the owner's.
        Ex.Throws(() => c.T.Do("cash.intents.resolve", new() { ["id"] = "int_x", ["decision"] = "approve" }, a), "forbidden");
    }

    [Fact] // the owner composes escalation: above a limit the agent's initiative waits for the owner
    public void Agent_initiative_escalates_to_the_owner_when_the_policy_says_so()
    {
        using var c = new Cx();
        c.Inflow("1000.00", "e1");
        var other = c.Acc("Projeto");
        var ag = c.T.Agent("Tesoureira", c.Org, "cash.*");
        c.T.Grant(ag, "cash.transfer", "org:" + c.Org);
        var a = c.T.As(ag);
        c.Policy("acima de 100 pergunta ao dono", new JsonArray(new JsonObject { ["type"] = "escalate", ["reason"] = "valor alto" }),
            when: new JsonArray(new JsonObject { ["field"] = "amount_minor", ["op"] = "gt", ["value"] = 10000 }), on: "transfer");
        var small = (JsonObject)c.T.Do("cash.transfer", new() { ["from_account_id"] = c.Caixa, ["to_account_id"] = other, ["amount"] = "100.00", ["ref"] = "s1", ["reason"] = "ok" }, a)!;
        Assert.Equal("executed", small["state"]!.ToString());
        var big = (JsonObject)c.T.Do("cash.transfer", new() { ["from_account_id"] = c.Caixa, ["to_account_id"] = other, ["amount"] = "300.00", ["ref"] = "s2", ["reason"] = "projeto" }, a)!;
        Assert.Equal("pending_owner", big["state"]!.ToString());
        Assert.Equal(10000, c.Bal(other)); // nothing moved yet
        var again = (JsonObject)c.T.Do("cash.transfer", new() { ["from_account_id"] = c.Caixa, ["to_account_id"] = other, ["amount"] = "300.00", ["ref"] = "s2", ["reason"] = "projeto" }, a)!;
        Assert.Equal(big["id"]!.ToString(), again["id"]!.ToString()); // one intent per ref
        var iid = big["id"]!.ToString();
        c.T.Do("cash.intents.resolve", new() { ["id"] = iid, ["decision"] = "approve" });
        Assert.Equal(40000, c.Bal(other));
        Ex.Throws(() => c.T.Do("cash.intents.resolve", new() { ["id"] = iid, ["decision"] = "approve" }), "invalid_state");
        Assert.Equal(40000, c.Bal(other));
    }

    [Fact] // the grant itself can demand the owner's approval, with the existing approval flow
    public void Payroll_send_can_require_an_approval_bound_to_the_exact_parameters()
    {
        using var c = new Cx();
        c.Inflow("1000.00", "ap1");
        var ag = c.T.Agent("Folha", c.Org, "cash.*");
        foreach (var act in new[] { "cash.payroll.create_batch", "cash.payroll.reserve", "cash.payroll.approve" }) c.T.Grant(ag, act, "org:" + c.Org);
        c.T.Grant(ag, "cash.payroll.send", "org:" + c.Org, approval: true);
        var a = c.T.As(ag);
        var b = c.T.Id("cash.payroll.create_batch", new() { ["org_id"] = c.Org, ["from_account_id"] = c.Caixa, ["period"] = "2026-12", ["items"] = new JsonArray(new JsonObject { ["label"] = "A", ["amount"] = "10.00" }) }, a);
        c.T.Do("cash.payroll.reserve", new() { ["batch_id"] = b }, a);
        Ex.Throws(() => c.T.Do("cash.payroll.approve", new() { ["batch_id"] = b }, a), "self_approval"); // creator cannot approve own batch
        c.T.Do("cash.payroll.approve", new() { ["batch_id"] = b });
        var ar = Assert.Throws<ApprovalRequiredException>(() => c.T.Do("cash.payroll.send", new() { ["batch_id"] = b }, a));
        var apr = c.T.P.RequestApproval(a, ar.Action, ar.Scope, ar.Args, "folha fictícia");
        c.T.Do("approvals.decide", new() { ["id"] = apr, ["decision"] = "approved" });
        c.T.Do("cash.payroll.send", new() { ["batch_id"] = b, ["approval_id"] = apr }, a);
        Assert.Equal("sent", c.ItemStates(b)[0]);
    }

    [Fact] // a command replayed with the same idempotency key returns the same result and moves money once
    public void Idempotency_key_on_the_command_prevents_double_posting()
    {
        using var c = new Cx();
        c.Inflow("1000.00", "k1");
        var b = c.Batch(("A", "100.00"));
        var r1 = c.T.P.Execute(c.T.Owner, "cash.payroll.reserve", new JsonObject { ["batch_id"] = b }, "key-1");
        var r2 = c.T.P.Execute(c.T.Owner, "cash.payroll.reserve", new JsonObject { ["batch_id"] = b }, "key-1");
        Assert.Equal(r1!.ToJsonString(), r2!.ToJsonString());
        Assert.Equal(90000, c.Bal(c.Caixa));
        // Without the key, the state machine still refuses to reserve twice.
        Ex.Throws(() => c.T.Do("cash.payroll.reserve", new() { ["batch_id"] = b }), "invalid_state");
        Assert.Equal(90000, c.Bal(c.Caixa));
    }

    [Fact] // everything is labelled SIMULADO and the trail records who did what
    public void Everything_is_labelled_simulated_and_the_trail_is_complete()
    {
        using var c = new Cx();
        var r = c.Inflow("100.00", "l1");
        Assert.True(r["simulated"]!.GetValue<bool>()); Assert.Equal("SIMULADO", r["label"]!.ToString());
        var b = c.Batch(("A", "10.00"));
        c.T.Do("cash.payroll.reserve", new() { ["batch_id"] = b });
        var bal = (JsonObject)c.T.Do("cash.balance", new() { ["account_id"] = c.Caixa })!;
        Assert.Equal("SIMULADO", bal["label"]!.ToString());
        var batch = c.GetBatch(b);
        Assert.Equal("SIMULADO", batch["label"]!.ToString());
        Assert.All((JsonArray)batch["items"]!, i => Assert.Equal("SIMULADO", i!["label"]!.ToString()));
        Assert.All((JsonArray)c.T.Do("cash.accounts.list", new() { ["org_id"] = c.Org })!, i => Assert.Equal("SIMULADO", i!["label"]!.ToString()));
        Assert.All((JsonArray)c.T.Do("cash.ledger", new() { ["account_id"] = c.Caixa })!, i => Assert.Equal("SIMULADO", i!["label"]!.ToString()));
        var trail = (JsonArray)c.T.Do("cash.trail", new() { ["org_id"] = c.Org })!;
        var types = trail.Select(e => e!["type"]!.ToString()).ToList();
        Assert.Contains("cash.entry.recorded", types); Assert.Contains("cash.payroll.reserved", types);
        Assert.All(trail, e => Assert.Equal("SIMULADO", e!["label"]!.ToString()));
        // Postings are append-only and balanced per transaction.
        Assert.ThrowsAny<Exception>(() => c.T.P.Db.Write((cn, tx) => Db.Exec(cn, tx, "UPDATE cx_postings SET amount_minor=1")));
    }
}
