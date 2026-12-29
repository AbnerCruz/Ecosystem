using System.Globalization;
using System.Text.Json.Nodes;
using Institution.Core.Storage;
using Microsoft.Data.Sqlite;

namespace Institution.Core.Application;

public sealed partial class Platform
{
    public static decimal Dec(object? v) => v switch { null => 0m, string s => decimal.Parse(s, CultureInfo.InvariantCulture), _ => Convert.ToDecimal(v, CultureInfo.InvariantCulture) };
    public static string DecS(decimal d) => d.ToString(CultureInfo.InvariantCulture);

    private void RegisterResources()
    {
        // ---------- Providers ----------
        var providerSchema = Sch.Obj(["name", "base_url"], ("name", Sch.Str(max: 120)), ("base_url", Sch.Str("OpenAI-compatible base URL, e.g. https://openrouter.ai/api/v1", 500)),
            ("secret_ref", Sch.Str("Name of a secret set with secrets.set", 64)), ("default_model", Sch.Str(max: 200)), ("supports_tools", Sch.Bool()),
            ("currency", Sch.Str("Unit of the prices, e.g. USD", 12)), ("price_in_per_mtok", Sch.Str("Decimal price per million input tokens", 40)), ("price_out_per_mtok", Sch.Str(max: 40)),
            ("cost_policy", Sch.Enum("'priced' (prices above), 'declared_free' (owner asserts zero monetary cost), 'unknown' (runs blocked)", "priced", "declared_free", "unknown")));
        Add(new("providers.create", "Register a model provider endpoint (credentials stay on the server, referenced by name).", providerSchema, Mode.Mutate, Auth.Owner, (x, a) =>
        {
            ValidateProvider(a);
            var id = Ids.New("prv");
            Db.Exec(x.C, x.Tx, "INSERT INTO providers(id,name,base_url,secret_ref,default_model,supports_tools,currency,price_in_per_mtok,price_out_per_mtok,cost_policy,created_at,updated_at) VALUES($i,$n,$u,$s,$m,$t,$c,$pi,$po,$cp,$now,$now)",
                ("$i", id), ("$n", J.Req(a, "name")), ("$u", J.Req(a, "base_url").TrimEnd('/')), ("$s", J.Opt(a, "secret_ref")), ("$m", J.Opt(a, "default_model")), ("$t", J.Bool(a, "supports_tools", true) ? 1 : 0),
                ("$c", J.Opt(a, "currency")), ("$pi", J.Opt(a, "price_in_per_mtok")), ("$po", J.Opt(a, "price_out_per_mtok")), ("$cp", J.Opt(a, "cost_policy") ?? "unknown"), ("$now", x.Now));
            x.Event("provider.created", id, null, new JsonObject { ["name"] = J.Req(a, "name") });
            return J.RowToJson(Must(x.C, x.Tx, "providers", id));
        }, AgentTool: false));
        Add(new("providers.update", "Change a provider endpoint, model, prices or state without rebuilding.", (JsonObject)Sch.Obj(["id"], ("id", Sch.Str()), ("name", Sch.Str(max: 120)), ("base_url", Sch.Str(max: 500)),
            ("secret_ref", Sch.Str(max: 64)), ("default_model", Sch.Str(max: 200)), ("currency", Sch.Str(max: 12)), ("price_in_per_mtok", Sch.Str(max: 40)), ("price_out_per_mtok", Sch.Str(max: 40)),
            ("cost_policy", Sch.Enum("", "priced", "declared_free", "unknown")), ("state", Sch.Enum("", "active", "disabled")), ("supports_tools", Sch.Bool())), Mode.Mutate, Auth.Owner, (x, a) =>
            {
                var row = Must(x.C, x.Tx, "providers", J.Req(a, "id")); CheckVersion(row, a);
                var merged = J.RowToJson(row); foreach (var (k, v) in a) merged[k] = v?.DeepClone();
                ValidateProvider(merged);
                Db.Exec(x.C, x.Tx, """
                    UPDATE providers SET name=COALESCE($n,name), base_url=COALESCE($u,base_url), secret_ref=COALESCE($s,secret_ref), default_model=COALESCE($m,default_model), currency=COALESCE($c,currency),
                      price_in_per_mtok=COALESCE($pi,price_in_per_mtok), price_out_per_mtok=COALESCE($po,price_out_per_mtok), cost_policy=COALESCE($cp,cost_policy), state=COALESCE($st,state),
                      supports_tools=COALESCE($t,supports_tools), cooldown_until=NULL, last_error=NULL, updated_at=$now, version=version+1 WHERE id=$i
                    """, ("$n", J.Opt(a, "name")), ("$u", J.Opt(a, "base_url")?.TrimEnd('/')), ("$s", J.Opt(a, "secret_ref")), ("$m", J.Opt(a, "default_model")), ("$c", J.Opt(a, "currency")),
                    ("$pi", J.Opt(a, "price_in_per_mtok")), ("$po", J.Opt(a, "price_out_per_mtok")), ("$cp", J.Opt(a, "cost_policy")), ("$st", J.Opt(a, "state")),
                    ("$t", a["supports_tools"] is null ? null : J.Bool(a, "supports_tools") ? 1 : 0), ("$now", x.Now), ("$i", row["id"]));
                // Runs waiting for this provider (cooldown/credentials) may now proceed.
                foreach (var r in Db.Rows(x.C, x.Tx, "SELECT id FROM executions WHERE state='waiting' AND provider_id=$p", ("$p", row["id"]))) ResumeExecution(x.C, x.Tx!, (string)r["id"]!, "provider updated");
                x.Event("provider.updated", (string)row["id"]!, null, new JsonObject());
                return J.RowToJson(Must(x.C, x.Tx, "providers", (string)row["id"]!));
            }, AgentTool: false));
        Add(new("providers.list", "Providers and their state (no secrets).", Sch.Obj([]), Mode.Query, Auth.Self, (x, a) =>
            new JsonArray(Db.Rows(x.C, null, "SELECT * FROM providers ORDER BY name").Select(r =>
            {
                var j = J.RowToJson(r); j["secret_configured"] = r["secret_ref"] is string s && Secrets.Get(s) != null; return (JsonNode)j;
            }).ToArray())));
        Add(new("providers.test", "Check connectivity and credentials by listing the provider's models (no inference cost).", Sch.Obj(["id"], ("id", Sch.Str())), Mode.External, Auth.Owner, (x, a) =>
        {
            var row = Must(x.C, null, "providers", J.Req(a, "id"));
            var adapter = Runtime.ChatCompletionsAdapter.For(this, row);
            return adapter.ListModels(CancellationToken.None).GetAwaiter().GetResult();
        }, AgentTool: false));

        // ---------- Secrets (write-only) ----------
        Add(new("secrets.set", "Store a secret value on the server (write-only; never returned).", Sch.Obj(["name", "value"], ("name", Sch.Str(max: 64)), ("value", Sch.Str(max: 10000))), Mode.External, Auth.Owner, (x, a) =>
        {
            Secrets.Set(J.Req(a, "name"), J.Req(a, "value"));
            return new JsonObject { ["name"] = J.Req(a, "name"), ["stored"] = true };
        }, AgentTool: false));
        Add(new("secrets.delete", "Delete a secret.", Sch.Obj(["name"], ("name", Sch.Str(max: 64))), Mode.External, Auth.Owner, (x, a) => new JsonObject { ["deleted"] = Secrets.Delete(J.Req(a, "name")) }, AgentTool: false));
        Add(new("secrets.list", "Secret names only.", Sch.Obj([]), Mode.Query, Auth.Owner, (x, a) => new JsonArray(Secrets.Names().Select(n => (JsonNode)n).ToArray()), AgentTool: false));

        // ---------- Resource accounts ----------
        Add(new("resources.create_account", "Create a resource account (budget/limit/quota) for a scope: 'instance', 'org:<id>' or 'agent:<id>'. Units never mix (e.g. USD, BRL, tokens).",
            Sch.Obj(["scope", "unit", "amount"], ("scope", Sch.Str(max: 120)), ("unit", Sch.Str(max: 40)), ("amount", Sch.Str("Exact decimal", 40)), ("kind", Sch.Enum("", "limit", "credit", "quota", "subscription_quota")), ("hard", Sch.Bool())),
            Mode.Mutate, Auth.Owner, (x, a) =>
            {
                var amount = ParseDec(J.Req(a, "amount"));
                var id = Ids.New("acc");
                Db.Exec(x.C, x.Tx, "INSERT INTO resource_accounts(id,scope,unit,kind,balance,hard,created_by,created_at) VALUES($i,$s,$u,$k,$b,$h,$c,$n)",
                    ("$i", id), ("$s", J.Req(a, "scope")), ("$u", J.Req(a, "unit")), ("$k", J.Opt(a, "kind") ?? "limit"), ("$b", DecS(amount)), ("$h", J.Bool(a, "hard", true) ? 1 : 0), ("$c", x.Actor.PrincipalId), ("$n", x.Now));
                Db.Exec(x.C, x.Tx, "INSERT INTO usage_entries(id,account_id,unit,amount,kind,source,note,at) VALUES($i,$a,$u,$m,'credit','owner','initial',$n)", ("$i", Ids.New("use")), ("$a", id), ("$u", J.Req(a, "unit")), ("$m", DecS(amount)), ("$n", x.Now));
                if (LocalMissions != null && amount > 0 && J.Req(a, "unit") == "tokens" &&
                    J.Bool(a, "hard", true) && (J.Opt(a, "kind") ?? "limit") == "limit")
                    foreach (var run in Db.Rows(x.C, x.Tx, """
                        SELECT id FROM executions WHERE state='waiting' AND wait_reason='budget_required: hard agent tokens'
                        AND 'agent:' || agent_id=$scope AND json_extract(checkpoint,'$.input.worker_pin')=$pin
                        """, ("$scope", J.Req(a, "scope")), ("$pin", WorkerPin)))
                        ResumeExecution(x.C, x.Tx!, (string)run["id"]!, "mission budget created");
                x.Event("resource.account_created", id, null, new JsonObject { ["scope"] = J.Req(a, "scope"), ["unit"] = J.Req(a, "unit") });
                return new JsonObject { ["id"] = id };
            }, AgentTool: false));
        Add(new("resources.adjust", "Add (positive) or remove (negative) balance from an account; suspend/resume it.", Sch.Obj(["id"], ("id", Sch.Str()), ("delta", Sch.Str(max: 40)), ("note", Sch.Str(max: 500)), ("state", Sch.Enum("", "active", "suspended"))),
            Mode.Mutate, Auth.Owner, (x, a) =>
            {
                var acc = Must(x.C, x.Tx, "resource_accounts", J.Req(a, "id")); CheckVersion(acc, a);
                if (J.Opt(a, "delta") is string d)
                {
                    var delta = ParseDec(d, allowNegative: true);
                    Db.Exec(x.C, x.Tx, "UPDATE resource_accounts SET balance=$b, version=version+1 WHERE id=$i", ("$b", DecS(Dec(acc["balance"]) + delta)), ("$i", acc["id"]));
                    Db.Exec(x.C, x.Tx, "INSERT INTO usage_entries(id,account_id,unit,amount,kind,source,note,at) VALUES($i,$a,$u,$m,'adjustment','owner',$no,$n)", ("$i", Ids.New("use")), ("$a", acc["id"]), ("$u", acc["unit"]), ("$m", DecS(delta)), ("$no", J.Opt(a, "note")), ("$n", x.Now));
                }
                if (J.Opt(a, "state") is string st) Db.Exec(x.C, x.Tx, "UPDATE resource_accounts SET state=$s, version=version+1 WHERE id=$i", ("$s", st), ("$i", acc["id"]));
                foreach (var r in Db.Rows(x.C, x.Tx, "SELECT id FROM executions WHERE state='waiting' AND wait_reason LIKE 'budget%'")) ResumeExecution(x.C, x.Tx!, (string)r["id"]!, "budget adjusted");
                x.Event("resource.adjusted", (string)acc["id"]!, null, new JsonObject());
                return J.RowToJson(Must(x.C, x.Tx, "resource_accounts", (string)acc["id"]!));
            }, AgentTool: false));
        Add(new("resources.list", "Resource accounts with balance, reserved and available.", Sch.Obj([]), Mode.Query, Auth.Self, (x, a) =>
            new JsonArray(Db.Rows(x.C, null, "SELECT * FROM resource_accounts ORDER BY scope, unit").Select(r =>
            {
                var j = J.RowToJson(r); j["available"] = DecS(Dec(r["balance"]) - Dec(r["reserved"])); return (JsonNode)j;
            }).ToArray())));
        Add(new("resources.usage", "Usage history (inference tokens, cost, adjustments).", Sch.Obj([], ("execution_id", Sch.Str()), ("limit", Sch.Int())), Mode.Query, Auth.Self, (x, a) =>
            new JsonArray(Db.Rows(x.C, null, "SELECT * FROM usage_entries WHERE ($e IS NULL OR execution_id=$e) ORDER BY at DESC LIMIT $l", ("$e", J.Opt(a, "execution_id")), ("$l", Math.Clamp(J.Int(a, "limit", 200), 1, 1000)))
                .Select(r => (JsonNode)J.RowToJson(r)).ToArray())));
    }

    private static decimal ParseDec(string s, bool allowNegative = false)
    {
        if (!decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) || (!allowNegative && d < 0)) throw new DomainException("invalid_argument", $"'{s}' is not a valid decimal");
        return d;
    }

    private static void ValidateProvider(JsonObject a)
    {
        var url = J.Opt(a, "base_url") ?? "";
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) throw new DomainException("invalid_argument", "base_url must be an absolute URL");
        var local = u.IsLoopback;
        if (u.Scheme != "https" && !(u.Scheme == "http" && local)) throw new DomainException("insecure_endpoint", "Provider endpoints must use HTTPS (plain HTTP only on loopback)");
        if ((J.Opt(a, "cost_policy") ?? "unknown") == "priced")
        {
            if (string.IsNullOrEmpty(J.Opt(a, "currency"))) throw new DomainException("invalid_argument", "priced providers need a currency");
            ParseDec(J.Opt(a, "price_in_per_mtok") ?? "x"); ParseDec(J.Opt(a, "price_out_per_mtok") ?? "x");
        }
    }

    // ---------------- Budget: reserve before inference, reconcile after ----------------
    public sealed record Hold(string ReservationId, string AccountId, decimal Amount, string Unit);

    internal static IEnumerable<string> BudgetScopes(SqliteConnection c, SqliteTransaction tx, string agentId)
    {
        yield return "agent:" + agentId;
        if (OrgOf(c, tx, "agents", agentId, "home_org_id") is string home)
            foreach (var o in Authz.Ancestors(c, tx, home)) yield return "org:" + o;
        yield return "instance";
    }

    /// <summary>Atomically reserves the plausible maximum of this step on every applicable account; null + reason if insufficient.</summary>
    internal (List<Hold>? holds, string? reason) Reserve(SqliteConnection c, SqliteTransaction tx, string execId, string agentId, Dictionary<string, object?> provider, int estIn, int maxOut)
    {
        var amounts = new Dictionary<string, decimal> { ["tokens"] = estIn + maxOut };
        var policy = provider["cost_policy"] as string ?? "unknown";
        if (policy is not ("priced" or "declared_free")) return (null, "cost_unknown: provider price is not declared; set cost_policy 'priced' or 'declared_free'");
        if (policy == "priced" && (string.IsNullOrWhiteSpace(provider["currency"] as string) ||
            string.Equals((provider["currency"] as string)?.Trim(), "tokens", StringComparison.OrdinalIgnoreCase) ||
            Cost(provider, estIn, maxOut) <= 0))
            return (null, "cost_unknown: verify pricing or explicitly declare a free provider");
        if (policy == "priced") amounts[(string)provider["currency"]!] = Cost(provider, estIn, maxOut);
        // A refusal is a normal return, so the caller commits the transaction.
        // Validate every scope before writing the first hold.
        var planned = new List<(Dictionary<string, object?> Account, string Unit, decimal Amount)>();
        foreach (var scope in BudgetScopes(c, tx, agentId))
            foreach (var (unit, amt) in amounts)
            {
                var acc = Db.Row(c, tx, "SELECT * FROM resource_accounts WHERE scope=$s AND unit=$u", ("$s", scope), ("$u", unit));
                if (acc == null) continue;
                if ((string)acc["state"]! != "active") return (null, $"budget_suspended: account {acc["id"]} ({scope}, {unit}) is suspended");
                var avail = Dec(acc["balance"]) - Dec(acc["reserved"]);
                if ((long)acc["hard"]! == 1 && avail < amt) return (null, $"budget_insufficient: {scope} has {DecS(avail)} {unit}, step needs up to {DecS(amt)}");
                planned.Add((acc, unit, amt));
            }
        if (policy == "priced" && !planned.Any(a => a.Unit == (string)provider["currency"]! &&
            (long)a.Account["hard"]! == 1))
            return (null, "budget_required: hard monetary account");
        var holds = new List<Hold>();
        foreach (var (acc, unit, amt) in planned)
        {
            var rid = Ids.New("res");
            var updated = Db.Exec(c, tx, "UPDATE resource_accounts SET reserved=$r, version=version+1 WHERE id=$i AND version=$v", ("$r", DecS(Dec(acc["reserved"]) + amt)), ("$i", acc["id"]), ("$v", acc["version"]));
            if (updated != 1) throw new DomainException("version_conflict", "Concurrent reservation; retry", 409);
            Db.Exec(c, tx, "INSERT INTO reservations(id,account_id,amount,execution_id,created_at) VALUES($i,$a,$m,$e,$n)", ("$i", rid), ("$a", acc["id"]), ("$m", DecS(amt)), ("$e", execId), ("$n", Ids.Ts(Clock.Now)));
            holds.Add(new Hold(rid, (string)acc["id"]!, amt, unit));
        }
        return (holds, null);
    }

    // Recheck all applicable limits after reservation, immediately before dispatch.
    internal static bool WorkerHoldsCurrent(SqliteConnection c, SqliteTransaction tx,
        string execution, string agent, List<Hold> holds, string? currency = null)
    {
        var remaining = holds.ToDictionary(h => h.AccountId);
        foreach (var scope in BudgetScopes(c, tx, agent))
        foreach (var unit in currency == null ? new[] { "tokens" } : new[] { "tokens", currency })
        {
            var account = Db.Row(c, tx, """
                SELECT id,state,hard,balance,reserved FROM resource_accounts
                WHERE scope=$scope AND unit=$unit
                """, ("$scope", scope), ("$unit", unit));
            if (account == null) continue;
            if (!remaining.Remove((string)account["id"]!, out var hold) ||
                account["state"] is not "active" || Dec(account["reserved"]) < hold.Amount ||
                (long)account["hard"]! == 1 && Dec(account["balance"]) < Dec(account["reserved"]) ||
                Db.Scalar(c, tx, """
                    SELECT 1 FROM reservations WHERE id=$id AND account_id=$account
                    AND execution_id=$run AND state='held' AND amount=$amount
                    """, ("$id", hold.ReservationId), ("$account", hold.AccountId),
                    ("$run", execution), ("$amount", DecS(hold.Amount))) == null)
                return false;
        }
        return remaining.Count == 0;
    }

    internal static decimal Cost(Dictionary<string, object?> provider, long inTok, long outTok)
        => (Dec(provider["price_in_per_mtok"]) * inTok + Dec(provider["price_out_per_mtok"]) * outTok) / 1_000_000m;

    /// <summary>Releases holds and books actual usage. Unknown usage books the full reservation (never treated as free).</summary>
    internal void Settle(SqliteConnection c, SqliteTransaction tx, string execId, List<Hold> holds, Dictionary<string, object?> provider, long? inTok, long? outTok, decimal? reportedCost)
    {
        var known = inTok != null && outTok != null;
        var actual = new Dictionary<string, decimal>();
        if (known)
        {
            actual["tokens"] = inTok!.Value + outTok!.Value;
            if (provider["cost_policy"] as string == "priced") actual[(string)provider["currency"]!] = reportedCost ?? Cost(provider, inTok.Value, outTok.Value);
        }
        var now = Ids.Ts(Clock.Now);
        foreach (var h in holds)
        {
            // Idempotent: cancel/recovery may already have settled the same hold.
            var state = Db.Scalar(c, tx, "SELECT state FROM reservations WHERE id=$i", ("$i", h.ReservationId)) as string;
            if (state != "held") continue;
            var spend = known ? actual.GetValueOrDefault(h.Unit) : h.Amount;
            var acc = Must(c, tx, "resource_accounts", h.AccountId);
            Db.Exec(c, tx, "UPDATE resource_accounts SET reserved=$r, balance=$b, version=version+1 WHERE id=$i",
                ("$r", DecS(Dec(acc["reserved"]) - h.Amount)), ("$b", DecS(Dec(acc["balance"]) - spend)), ("$i", h.AccountId));
            Db.Exec(c, tx, "UPDATE reservations SET state='settled', settled_at=$n WHERE id=$i", ("$n", now), ("$i", h.ReservationId));
            Db.Exec(c, tx, "INSERT INTO usage_entries(id,account_id,unit,amount,kind,execution_id,source,note,at) VALUES($i,$a,$u,$m,$k,$e,$s,$no,$n)",
                ("$i", Ids.New("use")), ("$a", h.AccountId), ("$u", h.Unit), ("$m", DecS(-spend)), ("$k", known ? "consumption" : "consumption_unknown"), ("$e", execId), ("$s", "provider:" + provider["id"]),
                ("$no", known ? (spend > h.Amount ? $"exceeded reservation by {DecS(spend - h.Amount)}" : null) : "usage not reported; full reservation booked for reconciliation"), ("$n", now));
        }
        // Always record raw usage even without accounts (history; no fictitious charge).
        if (holds.Count == 0 && known)
            Db.Exec(c, tx, "INSERT INTO usage_entries(id,account_id,unit,amount,kind,execution_id,source,at) VALUES($i,NULL,'tokens',$m,'consumption',$e,$s,$n)",
                ("$i", Ids.New("use")), ("$m", DecS(-(inTok!.Value + outTok!.Value))), ("$e", execId), ("$s", "provider:" + provider["id"]), ("$n", now));
    }

    internal void ReleaseHolds(SqliteConnection c, SqliteTransaction tx, List<Hold> holds)
    {
        foreach (var h in holds)
        {
            var state = Db.Scalar(c, tx, "SELECT state FROM reservations WHERE id=$i", ("$i", h.ReservationId)) as string;
            if (state != "held") continue;
            var acc = Must(c, tx, "resource_accounts", h.AccountId);
            Db.Exec(c, tx, "UPDATE resource_accounts SET reserved=$r, version=version+1 WHERE id=$i", ("$r", DecS(Dec(acc["reserved"]) - h.Amount)), ("$i", h.AccountId));
            Db.Exec(c, tx, "UPDATE reservations SET state='released', settled_at=$n WHERE id=$i", ("$n", Ids.Ts(Clock.Now)), ("$i", h.ReservationId));
        }
    }

    /// <summary>
    /// F1 R12: after an expired lease is reclaimed, any still-<c>held</c> reservation for that
    /// execution belongs to a dead fence. Usage is uncertain (the process may have died after the
    /// provider was called), so settle the full hold under the P31 unknown-usage rule — never
    /// release it as free. Leaves <c>reserved</c> coherent without a schema change.
    /// </summary>
    internal void ReconcileOrphanedHolds(SqliteConnection c, SqliteTransaction tx, string execId)
    {
        var rows = Db.Rows(c, tx, """
            SELECT r.id AS reservation_id, r.account_id, r.amount, a.unit
            FROM reservations r
            JOIN resource_accounts a ON a.id = r.account_id
            WHERE r.execution_id = $e AND r.state = 'held'
            """, ("$e", execId));
        if (rows.Count == 0) return;

        var providerId = Db.Scalar(c, tx, "SELECT provider_id FROM executions WHERE id=$i", ("$i", execId)) as string;
        var provider = providerId == null ? null : Db.Row(c, tx, "SELECT * FROM providers WHERE id=$i", ("$i", providerId));
        provider ??= new Dictionary<string, object?> { ["id"] = "unknown", ["cost_policy"] = "unknown" };

        var holds = rows.Select(r => new Hold(
            (string)r["reservation_id"]!,
            (string)r["account_id"]!,
            Dec(r["amount"]),
            (string)r["unit"]!)).ToList();
        Settle(c, tx, execId, holds, provider, null, null, null);

        var usage = J.O(Db.Scalar(c, tx, "SELECT usage FROM executions WHERE id=$i", ("$i", execId)) as string);
        usage["model_calls"] = (usage["model_calls"]?.GetValue<long>() ?? 0) + 1;
        usage["unknown_usage_calls"] = (usage["unknown_usage_calls"]?.GetValue<long>() ?? 0) + 1;
        var now = Ids.Ts(Clock.Now);
        Db.Exec(c, tx, "UPDATE executions SET usage=$u, updated_at=$n, version=version+1 WHERE id=$i",
            ("$u", J.S(usage)), ("$n", now), ("$i", execId));
        LogExec(c, tx, execId, "reservation_reconciled", new JsonObject
        {
            ["held"] = holds.Count,
            ["policy"] = "uncertain_usage",
            ["note"] = "orphaned held reservation settled as uncertain after lease recovery or cancel",
        }, now);
    }
}
