using System.Text.Json.Nodes;
using Institution.Core.Storage;
using Microsoft.Data.Sqlite;

namespace Institution.Core.Application;

/// <summary>
/// SIMULATED cash and fictional payroll. No real money, bank, provider or network: the ledger is internal and the payout
/// gateway (cx_gateway_calls) is a local simulation keyed by idempotency key. Every output is labelled SIMULADO.
/// All state changes are commands in the existing registry (grants, approvals, idempotency, audit).
/// </summary>
public sealed partial class Platform
{
    /// <summary>Test seam: called at named crash windows (e.g. "after_gateway:&lt;item&gt;"); a throw simulates a process crash.</summary>
    public Action<string>? CashFault { get; set; }

    private sealed record Leg(string Account, long Amount);

    private static JsonNode? Label(JsonNode? n, bool top = true)
    {
        if (n is JsonObject o)
        {
            if (top || o.ContainsKey("amount_minor") || o.ContainsKey("state")) { o["simulated"] = true; o["label"] = "SIMULADO"; }
            foreach (var kv in o.ToList()) if (kv.Value is JsonArray or JsonObject) Label(kv.Value, false);
        }
        else if (n is JsonArray a) foreach (var e in a) Label(e, top);
        return n;
    }

    private static JsonObject MoneyJ(JsonObject o, string key, long minor, string cur)
    {
        o[key + "_minor"] = minor; o["currency"] = cur; o[key] = Money.Plain(minor, cur); o[key + "_display"] = Money.Display(minor, cur);
        return o;
    }

    private void AddCash(string name, string desc, JsonObject schema, Mode mode, Auth auth, Func<Ctx, JsonObject, JsonNode?> h,
        Func<SqliteConnection, SqliteTransaction?, JsonObject, string?>? target = null, bool agentTool = true)
        => Add(new(name, "[SIMULADO] " + desc, schema, mode, auth, (x, a) => Label(h(x, a)), target, agentTool));

    private static string? AccOrg(SqliteConnection c, SqliteTransaction? tx, JsonObject a) => OrgOf(c, tx, "cx_accounts", J.Opt(a, "account_id") ?? "", "org_id");
    private static string? BatchOrg(SqliteConnection c, SqliteTransaction? tx, JsonObject a) => OrgOf(c, tx, "cx_batches", J.Opt(a, "batch_id") ?? "", "org_id");

    private static long CxBalance(SqliteConnection c, SqliteTransaction? tx, string acc)
        => Convert.ToInt64(Db.Scalar(c, tx, "SELECT COALESCE(SUM(amount_minor),0) FROM cx_postings WHERE account_id=$a", ("$a", acc)));

    private static string CxSystem(SqliteConnection c, SqliteTransaction tx, Actor actor, string now, string org, string cur, string key, string name, string kind)
    {
        var id = Db.Scalar(c, tx, "SELECT id FROM cx_accounts WHERE org_id=$o AND system_key=$k AND currency=$c", ("$o", org), ("$k", key), ("$c", cur)) as string;
        if (id != null) return id;
        id = Ids.New("cxa");
        Db.Exec(c, tx, "INSERT INTO cx_accounts(id,org_id,name,currency,kind,system_key,created_by,created_at) VALUES($i,$o,$n,$c,$k,$s,$by,$at)",
            ("$i", id), ("$o", org), ("$n", name + " (simulado)"), ("$c", cur), ("$k", kind), ("$s", key), ("$by", actor.PrincipalId), ("$at", now));
        return id;
    }

    /// <summary>Double-entry posting: legs must sum to zero per currency; cash/holding accounts never go negative; idempotent by key.</summary>
    private (string Id, bool Replayed) CxPost(Ctx x, string kind, string? key, string org, string memo, string? reference, string? reversalOf, params Leg[] legs)
    {
        if (key != null && Db.Scalar(x.C, x.Tx, "SELECT id FROM cx_transactions WHERE idem_key=$k", ("$k", key)) is string prior) return (prior, true);
        var byAcc = legs.GroupBy(l => l.Account).ToDictionary(g => g.Key, g => g.Sum(l => l.Amount));
        var sums = new Dictionary<string, long>();
        foreach (var (acc, amt) in byAcc)
        {
            var row = Must(x.C, x.Tx, "cx_accounts", acc);
            var cur = (string)row["currency"]!;
            sums[cur] = checked(sums.GetValueOrDefault(cur) + amt);
            if (amt < 0 && (string)row["kind"]! is "cash" or "holding" && CxBalance(x.C, x.Tx, acc) + amt < 0)
                throw new DomainException("insufficient_funds", $"Account '{row["name"]}' has {Money.Display(CxBalance(x.C, x.Tx, acc), cur)}, needs {Money.Display(-amt, cur)}", 409);
        }
        if (sums.Values.Any(v => v != 0)) throw new DomainException("unbalanced", "Postings must sum to zero per currency", 500);
        var id = Ids.New("cxt");
        Db.Exec(x.C, x.Tx, "INSERT INTO cx_transactions(id,idem_key,kind,memo,ref,reversal_of,org_id,actor_id,at) VALUES($i,$k,$kd,$m,$r,$rv,$o,$a,$at)",
            ("$i", id), ("$k", key), ("$kd", kind), ("$m", memo), ("$r", reference), ("$rv", reversalOf), ("$o", org), ("$a", x.Actor.PrincipalId), ("$at", x.Now));
        foreach (var (acc, amt) in byAcc.Where(p => p.Value != 0))
            Db.Exec(x.C, x.Tx, "INSERT INTO cx_postings(tx_id,account_id,currency,amount_minor) VALUES($t,$a,$c,$m)", ("$t", id), ("$a", acc), ("$c", Must(x.C, x.Tx, "cx_accounts", acc)["currency"]), ("$m", amt));
        return (id, false);
    }

    private static bool PolicyMatches(JsonArray when, Dictionary<string, object?> ev)
    {
        foreach (var cn in when.OfType<JsonObject>())
        {
            var field = J.Req(cn, "field"); var op = J.Req(cn, "op"); var val = cn["value"]?.ToString() ?? "";
            if (!ev.TryGetValue(field, out var actual)) return false;
            int cmp;
            if (actual is long l) { if (!long.TryParse(val, out var v)) return false; cmp = l.CompareTo(v); }
            else cmp = string.CompareOrdinal(actual?.ToString() ?? "", val);
            var ok = op switch { "eq" => cmp == 0, "ne" => cmp != 0, "gt" => cmp > 0, "gte" => cmp >= 0, "lt" => cmp < 0, "lte" => cmp <= 0,
                "contains" => (actual?.ToString() ?? "").Contains(val, StringComparison.OrdinalIgnoreCase), _ => false };
            if (!ok) return false;
        }
        return true;
    }

    private static readonly Dictionary<string, string[]> PolicyFields = new()
    {
        ["inflow"] = ["amount_minor", "currency", "source", "account_id"],
        ["transfer"] = ["amount_minor", "currency", "from_account_id", "to_account_id", "actor_kind"],
    };

    private JsonObject CxIntent(Ctx x, string origin, string org, string from, string to, long amount, string cur, string reason)
    {
        Db.Exec(x.C, x.Tx, "INSERT OR IGNORE INTO cx_intents(id,origin_key,org_id,kind,from_account,to_account,amount_minor,currency,reason,requested_by,created_at) VALUES($i,$o,$org,'transfer',$f,$t,$a,$c,$r,$by,$at)",
            ("$i", Ids.New("int")), ("$o", origin), ("$org", org), ("$f", from), ("$t", to), ("$a", amount), ("$c", cur), ("$r", reason), ("$by", x.Actor.PrincipalId), ("$at", x.Now));
        var row = Must(x.C, x.Tx, "cx_intents", origin, "origin_key");
        x.Event("cash.escalated", (string)row["id"]!, org, new JsonObject { ["reason"] = reason, ["amount_minor"] = amount });
        return IntentJ(row);
    }

    private static JsonObject IntentJ(Dictionary<string, object?> r)
        => MoneyJ(new JsonObject { ["id"] = r["id"]!.ToString(), ["state"] = r["state"]!.ToString(), ["from_account_id"] = r["from_account"]!.ToString(), ["to_account_id"] = r["to_account"]!.ToString(), ["reason"] = r["reason"]!.ToString(), ["tx_id"] = r["tx_id"]?.ToString() },
            "amount", (long)r["amount_minor"]!, (string)r["currency"]!);

    private JsonArray CxAllocations(Ctx x, string txId)
    {
        var res = new JsonArray();
        var like = $"policy:%:{txId}:%";
        foreach (var t in Db.Rows(x.C, x.Tx, "SELECT t.id, t.idem_key, p.account_id, p.amount_minor, p.currency FROM cx_transactions t JOIN cx_postings p ON p.tx_id=t.id WHERE t.idem_key LIKE $l AND p.amount_minor>0", ("$l", like)))
            res.Add(MoneyJ(new JsonObject { ["state"] = "executed", ["policy_id"] = ((string)t["idem_key"]!).Split(':')[1], ["to_account_id"] = t["account_id"]!.ToString(), ["tx_id"] = t["id"]!.ToString() }, "amount", (long)t["amount_minor"]!, (string)t["currency"]!));
        foreach (var i in Db.Rows(x.C, x.Tx, "SELECT * FROM cx_intents WHERE origin_key LIKE $l", ("$l", like)))
        { var j = IntentJ(i); j["policy_id"] = ((string)i["origin_key"]!).Split(':')[1]; res.Add(j); }
        return res;
    }

    private void RegisterCash()
    {
        var orgScope = (SqliteConnection c, SqliteTransaction? tx, JsonObject a) => J.Opt(a, "org_id");

        // ---------- Accounts ----------
        AddCash("cash.accounts.create", "Create a simulated ledger account in an organization. Kinds: cash and holding never go negative.",
            Sch.Obj(["org_id", "name", "currency", "kind"], ("org_id", Sch.Str()), ("name", Sch.Str(max: 120)), ("currency", Sch.Str("ISO code, e.g. BRL", 3)), ("kind", Sch.Enum("", "cash", "holding", "expense", "external"))),
            Mode.Mutate, Auth.Grant, (x, a) =>
            {
                Must(x.C, x.Tx, "organizations", J.Req(a, "org_id")); Money.CheckCurrency(J.Req(a, "currency"));
                var id = Ids.New("cxa");
                Db.Exec(x.C, x.Tx, "INSERT INTO cx_accounts(id,org_id,name,currency,kind,created_by,created_at) VALUES($i,$o,$n,$c,$k,$by,$at)",
                    ("$i", id), ("$o", J.Req(a, "org_id")), ("$n", J.Req(a, "name")), ("$c", J.Req(a, "currency")), ("$k", J.Req(a, "kind")), ("$by", x.Actor.PrincipalId), ("$at", x.Now));
                x.Event("cash.account.created", id, J.Req(a, "org_id"), new JsonObject { ["name"] = J.Req(a, "name") });
                return new JsonObject { ["id"] = id, ["name"] = J.Req(a, "name"), ["currency"] = J.Req(a, "currency"), ["kind"] = J.Req(a, "kind") };
            }, orgScope);
        AddCash("cash.accounts.list", "Accounts of an organization with balances.", Sch.Obj(["org_id"], ("org_id", Sch.Str())), Mode.Query, Auth.Grant, (x, a) =>
            new JsonArray(Db.Rows(x.C, null, "SELECT * FROM cx_accounts WHERE org_id=$o ORDER BY rowid", ("$o", J.Req(a, "org_id"))).Select(r =>
                (JsonNode)MoneyJ(new JsonObject { ["id"] = r["id"]!.ToString(), ["name"] = r["name"]!.ToString(), ["kind"] = r["kind"]!.ToString() }, "amount", CxBalance(x.C, null, (string)r["id"]!), (string)r["currency"]!)).ToArray()), orgScope);
        AddCash("cash.balance", "Balance of one account.", Sch.Obj(["account_id"], ("account_id", Sch.Str())), Mode.Query, Auth.Grant, (x, a) =>
        {
            var r = Must(x.C, null, "cx_accounts", J.Req(a, "account_id"));
            return MoneyJ(new JsonObject { ["account_id"] = (string)r["id"]!, ["name"] = (string)r["name"]! }, "amount", CxBalance(x.C, null, (string)r["id"]!), (string)r["currency"]!);
        }, AccOrg);
        AddCash("cash.ledger", "Postings of an account, newest first.", Sch.Obj(["account_id"], ("account_id", Sch.Str()), ("limit", Sch.Int())), Mode.Query, Auth.Grant, (x, a) =>
            new JsonArray(Db.Rows(x.C, null, "SELECT t.id tx_id, t.kind, t.memo, t.reversal_of, t.at, p.amount_minor, p.currency FROM cx_postings p JOIN cx_transactions t ON t.id=p.tx_id WHERE p.account_id=$a ORDER BY p.id DESC LIMIT $l",
                ("$a", J.Req(a, "account_id")), ("$l", Math.Clamp(J.Int(a, "limit", 100), 1, 1000))).Select(r =>
                (JsonNode)MoneyJ(new JsonObject { ["tx_id"] = r["tx_id"]!.ToString(), ["kind"] = r["kind"]!.ToString(), ["memo"] = r["memo"]!.ToString(), ["reversal_of"] = r["reversal_of"]?.ToString(), ["at"] = r["at"]!.ToString() }, "amount", (long)r["amount_minor"]!, (string)r["currency"]!)).ToArray()), AccOrg);
        AddCash("cash.trail", "Auditable trail of cash events of an organization, oldest first.", Sch.Obj(["org_id"], ("org_id", Sch.Str()), ("limit", Sch.Int())), Mode.Query, Auth.Grant, (x, a) =>
            new JsonArray(Db.Rows(x.C, null, "SELECT seq, type, subject_id, actor_id, payload, at FROM events WHERE type LIKE 'cash.%' AND organization_id=$o ORDER BY seq LIMIT $l", ("$o", J.Req(a, "org_id")), ("$l", Math.Clamp(J.Int(a, "limit", 500), 1, 5000)))
                .Select(r => (JsonNode)J.RowToJson(r, "payload")).ToArray()), orgScope);

        // ---------- Policies: the owner composes events, conditions and actions ----------
        AddCash("cash.policies.create", "Owner-defined rule: on an event (inflow|transfer), when conditions hold, then actions (allocate|escalate|notify). There are no default policies.",
            Sch.Obj(["org_id", "name", "on", "then"], ("org_id", Sch.Str()), ("name", Sch.Str(max: 120)), ("on", Sch.Enum("", "inflow", "transfer")),
                ("when", Sch.Arr(Sch.Any("{field, op: eq|ne|gt|gte|lt|lte|contains, value}"))), ("then", Sch.Arr(Sch.Any("{type: allocate (to_account_id + percent_bps|amount) | escalate (reason) | notify (message)}")))),
            Mode.Mutate, Auth.Owner, (x, a) =>
            {
                var org = J.Req(a, "org_id"); Must(x.C, x.Tx, "organizations", org);
                var on = J.Req(a, "on"); var when = a["when"] as JsonArray ?? new JsonArray(); var then = a["then"] as JsonArray ?? new JsonArray();
                if (then.Count == 0) throw new DomainException("invalid_argument", "a policy needs at least one action");
                foreach (var cn in when.OfType<JsonObject>())
                {
                    if (!PolicyFields[on].Contains(J.Req(cn, "field"))) throw new DomainException("invalid_argument", $"field '{J.Opt(cn, "field")}' does not exist for '{on}'");
                    if (J.Req(cn, "op") is not ("eq" or "ne" or "gt" or "gte" or "lt" or "lte" or "contains")) throw new DomainException("invalid_argument", "unknown operator");
                }
                foreach (var ac in then.OfType<JsonObject>())
                {
                    var type = J.Req(ac, "type");
                    if (type == "allocate")
                    {
                        if (on != "inflow") throw new DomainException("invalid_argument", "allocate only applies to inflow");
                        var to = Must(x.C, x.Tx, "cx_accounts", J.Req(ac, "to_account_id"));
                        if (!Authz.Ancestors(x.C, x.Tx, (string)to["org_id"]!).Contains(org) && (string)to["org_id"]! != org) throw new DomainException("invalid_argument", "destination account is outside the policy's organization");
                        var bps = J.Int(ac, "percent_bps", 0);
                        if ((bps < 1 || bps > 10000) && J.Opt(ac, "amount") == null) throw new DomainException("invalid_argument", "allocate needs percent_bps (1..10000) or amount");
                    }
                    else if (type is not ("escalate" or "notify")) throw new DomainException("invalid_argument", $"unknown action '{type}'");
                }
                var id = Ids.New("pol");
                Db.Exec(x.C, x.Tx, "INSERT INTO cx_policies(id,org_id,name,on_event,when_json,then_json,created_by,created_at) VALUES($i,$o,$n,$e,$w,$t,$by,$at)",
                    ("$i", id), ("$o", org), ("$n", J.Req(a, "name")), ("$e", on), ("$w", J.S(when)), ("$t", J.S(then)), ("$by", x.Actor.PrincipalId), ("$at", x.Now));
                x.Event("cash.policy.created", id, org, new JsonObject { ["name"] = J.Req(a, "name"), ["on"] = on });
                return new JsonObject { ["id"] = id };
            }, agentTool: false);
        AddCash("cash.policies.set_enabled", "Switch a policy on or off.", Sch.Obj(["id", "enabled"], ("id", Sch.Str()), ("enabled", Sch.Bool())), Mode.Mutate, Auth.Owner, (x, a) =>
        {
            var p = Must(x.C, x.Tx, "cx_policies", J.Req(a, "id"));
            Db.Exec(x.C, x.Tx, "UPDATE cx_policies SET enabled=$e, version=version+1 WHERE id=$i", ("$e", J.Bool(a, "enabled") ? 1 : 0), ("$i", p["id"]));
            x.Event("cash.policy.toggled", (string)p["id"]!, (string)p["org_id"]!, new JsonObject { ["enabled"] = J.Bool(a, "enabled") });
            return new JsonObject { ["id"] = (string)p["id"]!, ["enabled"] = J.Bool(a, "enabled") };
        }, agentTool: false);
        AddCash("cash.policies.list", "Policies of an organization.", Sch.Obj(["org_id"], ("org_id", Sch.Str())), Mode.Query, Auth.Grant, (x, a) =>
            new JsonArray(Db.Rows(x.C, null, "SELECT * FROM cx_policies WHERE org_id=$o ORDER BY rowid", ("$o", J.Req(a, "org_id"))).Select(r => (JsonNode)J.RowToJson(r, "when_json", "then_json")).ToArray()), orgScope);

        // ---------- Inflow ----------
        AddCash("cash.entry.record", "Record money coming in (simulated). 'ref' identifies the notice: the same ref never posts twice. Owner policies, if any, may allocate.",
            Sch.Obj(["account_id", "amount", "source", "ref"], ("account_id", Sch.Str()), ("amount", Sch.Str("Exact decimal, e.g. 1000.00", 40)), ("source", Sch.Str(max: 200)), ("ref", Sch.Str(max: 120))),
            Mode.Mutate, Auth.Grant, (x, a) =>
            {
                var acc = Must(x.C, x.Tx, "cx_accounts", J.Req(a, "account_id"));
                if ((string)acc["kind"]! is "external" or "expense") throw new DomainException("invalid_argument", "inflow goes to a cash or holding account");
                var cur = (string)acc["currency"]!; var org = (string)acc["org_id"]!;
                var minor = Money.Parse(J.Req(a, "amount"), cur);
                if (minor == 0) throw new DomainException("invalid_amount", "amount must be positive");
                var ext = CxSystem(x.C, x.Tx!, x.Actor, x.Now, org, cur, "external", "Mundo externo", "external");
                var (txId, replayed) = CxPost(x, "inflow", $"entry:{acc["id"]}:{J.Req(a, "ref")}", org, J.Req(a, "source"), J.Req(a, "ref"), null, new Leg((string)acc["id"]!, minor), new Leg(ext, -minor));
                if (!replayed)
                {
                    x.Event("cash.entry.recorded", txId, org, new JsonObject { ["amount_minor"] = minor, ["currency"] = cur, ["source"] = J.Req(a, "source"), ["account_id"] = (string)acc["id"]! });
                    var ev = new Dictionary<string, object?> { ["amount_minor"] = minor, ["currency"] = cur, ["source"] = J.Req(a, "source"), ["account_id"] = (string)acc["id"] };
                    var scopes = Authz.Ancestors(x.C, x.Tx, org);
                    foreach (var p in Db.Rows(x.C, x.Tx, "SELECT * FROM cx_policies WHERE enabled=1 AND on_event='inflow' ORDER BY rowid").Where(p => scopes.Contains((string)p["org_id"]!)))
                    {
                        if (!PolicyMatches(J.A((string)p["when_json"]!), ev)) continue;
                        var actions = J.A((string)p["then_json"]!); var pid = (string)p["id"]!;
                        var escalate = actions.OfType<JsonObject>().FirstOrDefault(o => J.Opt(o, "type") == "escalate");
                        for (int i = 0; i < actions.Count; i++)
                        {
                            var ac = (JsonObject)actions[i]!; var type = J.Req(ac, "type");
                            if (type == "notify") { x.Event("cash.policy.notice", pid, org, new JsonObject { ["message"] = J.Opt(ac, "message") ?? "", ["tx_id"] = txId }); continue; }
                            if (type != "allocate") continue;
                            var to = Must(x.C, x.Tx, "cx_accounts", J.Req(ac, "to_account_id"));
                            var amt = J.Opt(ac, "amount") is string fx ? SafeParse(fx, cur) : Money.Percent(minor, J.Int(ac, "percent_bps", 0));
                            if ((string)to["currency"]! != cur || amt <= 0) { x.Event("cash.policy.skipped", pid, org, new JsonObject { ["why"] = "currency_mismatch_or_zero", ["tx_id"] = txId }); continue; }
                            var origin = $"policy:{pid}:{txId}:{i}";
                            if (escalate != null) CxIntent(x, origin, org, (string)acc["id"]!, (string)to["id"]!, amt, cur, J.Opt(escalate, "reason") ?? $"policy {p["name"]}");
                            else
                            {
                                try { CxPost(x, "allocation", origin, org, $"policy {p["name"]}", null, null, new Leg((string)acc["id"]!, -amt), new Leg((string)to["id"]!, amt)); x.Event("cash.allocated", pid, org, new JsonObject { ["amount_minor"] = amt, ["to"] = (string)to["id"]! }); }
                                catch (DomainException ex) when (ex.Code == "insufficient_funds") { x.Event("cash.policy.skipped", pid, org, new JsonObject { ["why"] = ex.Code, ["tx_id"] = txId }); }
                            }
                        }
                    }
                }
                return MoneyJ(new JsonObject { ["tx_id"] = txId, ["replayed"] = replayed, ["allocations"] = CxAllocations(x, txId) }, "amount", minor, cur);
            }, AccOrg);

        // ---------- Transfer (agent initiative) and owner resolution ----------
        AddCash("cash.transfer", "Move money between two accounts of the same currency. Owner policies on 'transfer' may escalate it to the owner (state pending_owner). 'ref' makes it idempotent.",
            Sch.Obj(["from_account_id", "to_account_id", "amount", "ref", "reason"], ("from_account_id", Sch.Str()), ("to_account_id", Sch.Str()), ("amount", Sch.Str(max: 40)), ("ref", Sch.Str(max: 120)), ("reason", Sch.Str(max: 500))),
            Mode.Mutate, Auth.Grant, (x, a) =>
            {
                var from = Must(x.C, x.Tx, "cx_accounts", J.Req(a, "from_account_id")); var to = Must(x.C, x.Tx, "cx_accounts", J.Req(a, "to_account_id"));
                var cur = (string)from["currency"]!; var org = (string)from["org_id"]!;
                if ((string)to["currency"]! != cur) throw new DomainException("currency_mismatch", "Accounts have different currencies; no implicit conversion", 409);
                if ((string)to["org_id"]! != org && !Authz.Ancestors(x.C, x.Tx, (string)to["org_id"]!).Contains(org) && !Authz.Ancestors(x.C, x.Tx, org).Contains((string)to["org_id"]!)) throw new DomainException("forbidden", "Destination is outside this organization's tree", 403);
                var minor = Money.Parse(J.Req(a, "amount"), cur);
                if (minor == 0) throw new DomainException("invalid_amount", "amount must be positive");
                var origin = $"transfer:{from["id"]}:{J.Req(a, "ref")}";
                if (Db.Row(x.C, x.Tx, "SELECT * FROM cx_intents WHERE origin_key=$o", ("$o", origin)) is { } prior) return IntentJ(prior);
                if (Db.Scalar(x.C, x.Tx, "SELECT id FROM cx_transactions WHERE idem_key=$k", ("$k", origin)) is string ptx)
                    return MoneyJ(new JsonObject { ["id"] = ptx, ["state"] = "executed", ["replayed"] = true }, "amount", minor, cur);
                var ev = new Dictionary<string, object?> { ["amount_minor"] = minor, ["currency"] = cur, ["from_account_id"] = (string)from["id"], ["to_account_id"] = (string)to["id"], ["actor_kind"] = x.Actor.Kind };
                if (!x.Actor.IsOwner)
                {
                    var scopes = Authz.Ancestors(x.C, x.Tx, org);
                    foreach (var p in Db.Rows(x.C, x.Tx, "SELECT * FROM cx_policies WHERE enabled=1 AND on_event='transfer' ORDER BY rowid").Where(p => scopes.Contains((string)p["org_id"]!)))
                        if (PolicyMatches(J.A((string)p["when_json"]!), ev) && J.A((string)p["then_json"]!).OfType<JsonObject>().FirstOrDefault(o => J.Opt(o, "type") == "escalate") is { } esc)
                            return CxIntent(x, origin, org, (string)from["id"]!, (string)to["id"]!, minor, cur, J.Opt(esc, "reason") ?? J.Req(a, "reason"));
                }
                var (id, _) = CxPost(x, "transfer", origin, org, J.Req(a, "reason"), J.Req(a, "ref"), null, new Leg((string)from["id"]!, -minor), new Leg((string)to["id"]!, minor));
                x.Event("cash.transferred", id, org, new JsonObject { ["amount_minor"] = minor, ["reason"] = J.Req(a, "reason") });
                return MoneyJ(new JsonObject { ["id"] = id, ["state"] = "executed" }, "amount", minor, cur);
            }, (c, tx, a) => OrgOf(c, tx, "cx_accounts", J.Opt(a, "from_account_id") ?? "", "org_id"));
        AddCash("cash.intents.resolve", "Owner decision on an escalated movement: approve posts it once; reject discards it.",
            Sch.Obj(["id", "decision"], ("id", Sch.Str()), ("decision", Sch.Enum("", "approve", "reject"))), Mode.Mutate, Auth.Owner, (x, a) =>
            {
                var i = Must(x.C, x.Tx, "cx_intents", J.Req(a, "id"));
                if ((string)i["state"]! != "pending_owner") throw new DomainException("invalid_state", $"Intent is {i["state"]}", 409);
                string? tx = null; var state = J.Req(a, "decision") == "approve" ? "executed" : "rejected";
                if (state == "executed")
                    tx = CxPost(x, "transfer", $"intent:{i["id"]}", (string)i["org_id"]!, "approved by owner: " + i["reason"], null, null, new Leg((string)i["from_account"]!, -(long)i["amount_minor"]!), new Leg((string)i["to_account"]!, (long)i["amount_minor"]!)).Id;
                Db.Exec(x.C, x.Tx, "UPDATE cx_intents SET state=$s, decided_by=$d, decided_at=$n, tx_id=$t WHERE id=$i", ("$s", state), ("$d", x.Actor.PrincipalId), ("$n", x.Now), ("$t", tx), ("$i", i["id"]));
                x.Event("cash.intent." + state, (string)i["id"]!, (string)i["org_id"]!, new JsonObject { ["by"] = x.Actor.PrincipalId });
                return IntentJ(Must(x.C, x.Tx, "cx_intents", (string)i["id"]!));
            }, agentTool: false);

        RegisterPayroll();
    }

    private static long SafeParse(string s, string cur) { try { return Money.Parse(s, cur); } catch (DomainException) { return 0; } }
}
