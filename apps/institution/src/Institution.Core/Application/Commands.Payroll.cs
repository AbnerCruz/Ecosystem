using System.Text.Json.Nodes;
using Institution.Core.Storage;
using Microsoft.Data.Sqlite;

namespace Institution.Core.Application;

/// <summary>
/// Fictional payroll (SIMULADO). Item states: draft -> reserved -> pending (sent to the simulated provider, outcome not yet recorded here)
/// -> sent -> confirmed; reversed from reserved/sent/confirmed. 'pending' is resumed with the same provider idempotency key, so a restart never pays twice.
/// </summary>
public sealed partial class Platform
{
    private static JsonObject BatchJ(SqliteConnection c, SqliteTransaction? tx, string id)
    {
        var b = Must(c, tx, "cx_batches", id); var cur = (string)b["currency"]!;
        var items = Db.Rows(c, tx, "SELECT * FROM cx_items WHERE batch_id=$b ORDER BY n", ("$b", id));
        var o = new JsonObject { ["id"] = id, ["org_id"] = (string)b["org_id"]!, ["period"] = (string)b["period"]!, ["state"] = (string)b["state"]!, ["from_account_id"] = (string)b["from_account"]!, ["created_by"] = (string)b["created_by"]!, ["approved_by"] = b["approved_by"]?.ToString() };
        MoneyJ(o, "total", items.Sum(i => (long)i["amount_minor"]!), cur);
        o["items"] = new JsonArray(items.Select(i => (JsonNode)MoneyJ(new JsonObject { ["id"] = (string)i["id"]!, ["n"] = (long)i["n"]!, ["label"] = (string)i["label"]!, ["state"] = (string)i["state"]!, ["reason"] = i["reason"]?.ToString() }, "amount", (long)i["amount_minor"]!, cur)).ToArray());
        return o;
    }

    private static void BatchRecompute(Ctx x, string batchId)
    {
        var states = Db.Rows(x.C, x.Tx, "SELECT DISTINCT state FROM cx_items WHERE batch_id=$b", ("$b", batchId)).Select(r => (string)r["state"]!).ToHashSet();
        string? next = states.IsSubsetOf(["confirmed", "reversed"]) ? "closed" : states.IsSubsetOf(["sent", "confirmed", "reversed"]) ? "sent" : null;
        if (next != null) Db.Exec(x.C, x.Tx, "UPDATE cx_batches SET state=$s, updated_at=$n, version=version+1 WHERE id=$b", ("$s", next), ("$n", x.Now), ("$b", batchId));
    }

    private static Dictionary<string, object?> BatchIn(Ctx x, string id, params string[] states)
    {
        var b = Must(x.C, x.Tx, "cx_batches", id);
        if (!states.Contains((string)b["state"]!)) throw new DomainException("invalid_state", $"Batch is '{b["state"]}', expected {string.Join("/", states)}", 409);
        return b;
    }

    private void RegisterPayroll()
    {
        AddCash("cash.payroll.create_batch", "Draft a fictional payroll batch (moves nothing). Items: label (free text, fictional) and amount.",
            Sch.Obj(["org_id", "from_account_id", "period", "items"], ("org_id", Sch.Str()), ("from_account_id", Sch.Str()), ("period", Sch.Str(max: 40)),
                ("items", Sch.Arr(Sch.Any("{label, amount}")))), Mode.Mutate, Auth.Grant, (x, a) =>
            {
                var acc = Must(x.C, x.Tx, "cx_accounts", J.Req(a, "from_account_id")); var org = J.Req(a, "org_id");
                if ((string)acc["org_id"]! != org || (string)acc["kind"]! != "cash") throw new DomainException("invalid_argument", "from_account_id must be a cash account of org_id");
                var items = a["items"] as JsonArray ?? new JsonArray();
                if (items.Count is 0 or > 500) throw new DomainException("invalid_argument", "a batch has 1 to 500 items");
                var cur = (string)acc["currency"]!; var id = Ids.New("bat");
                var parsed = items.OfType<JsonObject>().Select(i => (label: J.Req(i, "label"), minor: Money.Parse(J.Req(i, "amount"), cur))).ToList();
                if (parsed.Any(p => p.minor <= 0)) throw new DomainException("invalid_amount", "item amounts must be positive");
                Db.Exec(x.C, x.Tx, "INSERT INTO cx_batches(id,org_id,from_account,currency,period,created_by,created_at,updated_at) VALUES($i,$o,$f,$c,$p,$by,$n,$n)",
                    ("$i", id), ("$o", org), ("$f", acc["id"]), ("$c", cur), ("$p", J.Req(a, "period")), ("$by", x.Actor.PrincipalId), ("$n", x.Now));
                for (int n = 0; n < parsed.Count; n++)
                    Db.Exec(x.C, x.Tx, "INSERT INTO cx_items(id,batch_id,n,label,amount_minor,updated_at) VALUES($i,$b,$n,$l,$a,$u)", ("$i", Ids.New("itm")), ("$b", id), ("$n", n), ("$l", parsed[n].label), ("$a", parsed[n].minor), ("$u", x.Now));
                x.Event("cash.payroll.drafted", id, org, new JsonObject { ["items"] = parsed.Count, ["total_minor"] = parsed.Sum(p => p.minor) });
                return new JsonObject { ["id"] = id };
            }, (c, tx, a) => J.Opt(a, "org_id"));
        AddCash("cash.payroll.get", "A batch with its items and their states.", Sch.Obj(["batch_id"], ("batch_id", Sch.Str())), Mode.Query, Auth.Grant, (x, a) => BatchJ(x.C, x.Tx, J.Req(a, "batch_id")), BatchOrg);

        AddCash("cash.payroll.reserve", "Reserve the batch total out of cash into a holding account (still ours; can be released by reversing items).", Sch.Obj(["batch_id"], ("batch_id", Sch.Str())), Mode.Mutate, Auth.Grant, (x, a) =>
        {
            var b = BatchIn(x, J.Req(a, "batch_id"), "draft"); var org = (string)b["org_id"]!; var cur = (string)b["currency"]!;
            var total = Convert.ToInt64(Db.Scalar(x.C, x.Tx, "SELECT SUM(amount_minor) FROM cx_items WHERE batch_id=$b", ("$b", b["id"])));
            var res = CxSystem(x.C, x.Tx!, x.Actor, x.Now, org, cur, "payroll:reserved", "Folha reservada", "holding");
            var (tx, _) = CxPost(x, "payroll.reserve", $"payroll:{b["id"]}:reserve", org, "reserva de folha fictícia", null, null, new Leg((string)b["from_account"]!, -total), new Leg(res, total));
            Db.Exec(x.C, x.Tx, "UPDATE cx_items SET state='reserved', last_tx=$t, updated_at=$n WHERE batch_id=$b", ("$t", tx), ("$n", x.Now), ("$b", b["id"]));
            Db.Exec(x.C, x.Tx, "UPDATE cx_batches SET state='reserved', updated_at=$n, version=version+1 WHERE id=$b", ("$n", x.Now), ("$b", b["id"]));
            x.Event("cash.payroll.reserved", (string)b["id"]!, org, new JsonObject { ["total_minor"] = total, ["tx_id"] = tx });
            return BatchJ(x.C, x.Tx, (string)b["id"]!);
        }, BatchOrg);

        AddCash("cash.payroll.approve", "Approve a reserved batch for sending. The creator cannot approve their own batch (the owner can).", Sch.Obj(["batch_id"], ("batch_id", Sch.Str())), Mode.Mutate, Auth.Grant, (x, a) =>
        {
            var b = BatchIn(x, J.Req(a, "batch_id"), "reserved");
            if ((string)b["created_by"]! == x.Actor.PrincipalId && !x.Actor.IsOwner) throw new DomainException("self_approval", "The creator of a batch cannot approve it", 403);
            Db.Exec(x.C, x.Tx, "UPDATE cx_batches SET state='approved', approved_by=$a, updated_at=$n, version=version+1 WHERE id=$b", ("$a", x.Actor.PrincipalId), ("$n", x.Now), ("$b", b["id"]));
            x.Event("cash.payroll.approved", (string)b["id"]!, (string)b["org_id"]!, new JsonObject { ["by"] = x.Actor.PrincipalId });
            return BatchJ(x.C, x.Tx, (string)b["id"]!);
        }, BatchOrg);

        // External mode: three separate transactions per item (intent -> provider -> record), so a crash between them is a real, resumable state.
        AddCash("cash.payroll.send", "Send the approved batch to the SIMULATED provider. Resumable: items already sent are skipped; 'pending' items are retried with the same provider key (never paid twice).",
            Sch.Obj(["batch_id"], ("batch_id", Sch.Str())), Mode.External, Auth.Grant, (x, a) =>
            {
                var bid = J.Req(a, "batch_id");
                var b = Db.Row(x.C, null, "SELECT * FROM cx_batches WHERE id=$i", ("$i", bid)) ?? throw new DomainException("not_found", "batch not found", 404);
                var st = (string)b["state"]!; var org = (string)b["org_id"]!; var cur = (string)b["currency"]!;
                if (st is "draft" or "reserved") throw new DomainException("not_approved", "The batch must be reserved and approved before sending", 409);
                if (st == "closed") throw new DomainException("invalid_state", "Batch is closed", 409);
                if (st == "approved") Db.Write((c, tx) => { Db.Exec(c, tx, "UPDATE cx_batches SET state='sending', updated_at=$n WHERE id=$b AND state='approved'", ("$n", Ids.Ts(Clock.Now)), ("$b", bid)); return 0; });
                foreach (var itemId in Db.Rows(x.C, null, "SELECT id FROM cx_items WHERE batch_id=$b AND state IN ('reserved','pending') ORDER BY n", ("$b", bid)).Select(r => (string)r["id"]!))
                {
                    var key = Db.Write((c, tx) =>
                    {
                        var it = Must(c, tx, "cx_items", itemId); var s = (string)it["state"]!;
                        if (s == "reserved")
                        {
                            Db.Exec(c, tx, "UPDATE cx_items SET state='pending', gateway_key=$k, updated_at=$n WHERE id=$i", ("$k", $"payroll:{itemId}"), ("$n", Ids.Ts(Clock.Now)), ("$i", itemId));
                            Journal.Event(c, tx, Clock, "cash.payroll.item_pending", x.Actor, itemId, org, new JsonObject { ["gateway_key"] = $"payroll:{itemId}" });
                        }
                        return s is "reserved" or "pending" ? $"payroll:{itemId}" : null;
                    });
                    if (key == null) continue;
                    var amount = Convert.ToInt64(Db.Scalar(x.C, null, "SELECT amount_minor FROM cx_items WHERE id=$i", ("$i", itemId)));
                    // Simulated provider: idempotent by key (like X-Idempotency-Key). A second call returns the first.
                    Db.Write((c, tx) => Db.Exec(c, tx, "INSERT OR IGNORE INTO cx_gateway_calls(key,item_id,amount_minor,currency,at) VALUES($k,$i,$a,$c,$n)", ("$k", key), ("$i", itemId), ("$a", amount), ("$c", cur), ("$n", Ids.Ts(Clock.Now))));
                    CashFault?.Invoke("after_gateway:" + itemId);
                    Db.Write((c, tx) =>
                    {
                        var cx = new Ctx(this, x.Actor, c, tx);
                        if ((string)Must(c, tx, "cx_items", itemId)["state"]! != "pending") return 0;
                        var res = CxSystem(c, tx, x.Actor, cx.Now, org, cur, "payroll:reserved", "Folha reservada", "holding");
                        var transit = CxSystem(c, tx, x.Actor, cx.Now, org, cur, "payroll:transit", "Folha em trânsito", "holding");
                        var (t, _) = CxPost(cx, "payroll.send", $"payroll:{itemId}:send", org, "envio simulado", null, null, new Leg(res, -amount), new Leg(transit, amount));
                        Db.Exec(c, tx, "UPDATE cx_items SET state='sent', last_tx=$t, updated_at=$n WHERE id=$i", ("$t", t), ("$n", cx.Now), ("$i", itemId));
                        cx.Event("cash.payroll.item_sent", itemId, org, new JsonObject { ["tx_id"] = t, ["amount_minor"] = amount });
                        return 0;
                    });
                }
                Db.Write((c, tx) => { BatchRecompute(new Ctx(this, x.Actor, c, tx), bid); return 0; });
                return Db.Read(c => BatchJ(c, null, bid));
            }, BatchOrg);

        AddCash("cash.payroll.confirm", "Confirm sent items (all sent items, or only item_ids): the simulated provider settled them.",
            Sch.Obj(["batch_id"], ("batch_id", Sch.Str()), ("item_ids", Sch.Arr(Sch.Str()))), Mode.Mutate, Auth.Grant, (x, a) =>
            {
                var b = BatchIn(x, J.Req(a, "batch_id"), "sending", "sent"); var org = (string)b["org_id"]!; var cur = (string)b["currency"]!;
                var wanted = (a["item_ids"] as JsonArray)?.Select(i => i!.ToString()).ToHashSet();
                var items = Db.Rows(x.C, x.Tx, "SELECT * FROM cx_items WHERE batch_id=$b ORDER BY n", ("$b", b["id"]));
                if (wanted != null && items.Where(i => wanted.Contains((string)i["id"]!)).Any(i => (string)i["state"]! != "sent")) throw new DomainException("invalid_state", "Only 'sent' items can be confirmed", 409);
                var transit = CxSystem(x.C, x.Tx!, x.Actor, x.Now, org, cur, "payroll:transit", "Folha em trânsito", "holding");
                var paid = CxSystem(x.C, x.Tx!, x.Actor, x.Now, org, cur, "payroll:paid", "Folha paga", "expense");
                foreach (var it in items.Where(i => (string)i["state"]! == "sent" && (wanted == null || wanted.Contains((string)i["id"]!))))
                {
                    var amt = (long)it["amount_minor"]!;
                    var (t, _) = CxPost(x, "payroll.confirm", $"payroll:{it["id"]}:confirm", org, "confirmação simulada", null, (string?)it["last_tx"], new Leg(transit, -amt), new Leg(paid, amt));
                    Db.Exec(x.C, x.Tx, "UPDATE cx_items SET state='confirmed', last_tx=$t, updated_at=$n WHERE id=$i", ("$t", t), ("$n", x.Now), ("$i", it["id"]));
                    Db.Exec(x.C, x.Tx, "UPDATE cx_gateway_calls SET state='settled' WHERE key=$k", ("$k", it["gateway_key"]));
                    x.Event("cash.payroll.item_confirmed", (string)it["id"]!, org, new JsonObject { ["tx_id"] = t });
                }
                BatchRecompute(x, (string)b["id"]!);
                return BatchJ(x.C, x.Tx, (string)b["id"]!);
            }, BatchOrg);

        AddCash("cash.payroll.reverse_item", "Reverse (estorno) one item back to cash from wherever its money is: reserved, sent or confirmed. A 'pending' item must be resolved by sending again first.",
            Sch.Obj(["item_id", "reason"], ("item_id", Sch.Str()), ("reason", Sch.Str(max: 500))), Mode.Mutate, Auth.Grant, (x, a) =>
            {
                var it = Must(x.C, x.Tx, "cx_items", J.Req(a, "item_id")); var b = Must(x.C, x.Tx, "cx_batches", (string)it["batch_id"]!);
                var org = (string)b["org_id"]!; var cur = (string)b["currency"]!; var amt = (long)it["amount_minor"]!; var st = (string)it["state"]!;
                if (st == "pending") throw new DomainException("outcome_unknown", "The provider outcome for this item is unknown; send the batch again to resolve it first", 409);
                var (key, name) = st switch { "reserved" => ("payroll:reserved", "Folha reservada"), "sent" => ("payroll:transit", "Folha em trânsito"), "confirmed" => ("payroll:paid", "Folha paga"), _ => throw new DomainException("invalid_state", $"Item is '{st}'", 409) };
                var src = CxSystem(x.C, x.Tx!, x.Actor, x.Now, org, cur, key, name, st == "confirmed" ? "expense" : "holding");
                var (t, _) = CxPost(x, "payroll.reverse", $"payroll:{it["id"]}:reverse", org, "estorno: " + J.Req(a, "reason"), null, (string?)it["last_tx"], new Leg(src, -amt), new Leg((string)b["from_account"]!, amt));
                Db.Exec(x.C, x.Tx, "UPDATE cx_items SET state='reversed', last_tx=$t, reason=$r, updated_at=$n WHERE id=$i", ("$t", t), ("$r", J.Req(a, "reason")), ("$n", x.Now), ("$i", it["id"]));
                if (it["gateway_key"] is string gk) Db.Exec(x.C, x.Tx, "UPDATE cx_gateway_calls SET state='refunded' WHERE key=$k", ("$k", gk));
                x.Event("cash.payroll.item_reversed", (string)it["id"]!, org, new JsonObject { ["from_state"] = st, ["reason"] = J.Req(a, "reason"), ["tx_id"] = t });
                BatchRecompute(x, (string)b["id"]!);
                return BatchJ(x.C, x.Tx, (string)b["id"]!);
            }, (c, tx, a) => Db.Scalar(c, tx, "SELECT b.org_id FROM cx_items i JOIN cx_batches b ON b.id=i.batch_id WHERE i.id=$i", ("$i", J.Opt(a, "item_id") ?? "")) as string);

        AddCash("cash.reconcile", "Compare the ledger with the simulated provider and an optional declared statement. Reports divergences; changes nothing.",
            Sch.Obj(["org_id"], ("org_id", Sch.Str()), ("statement", Sch.Arr(Sch.Any("{account_id, balance}")))), Mode.Query, Auth.Grant, (x, a) =>
            {
                var org = J.Req(a, "org_id"); var div = new JsonArray();
                void D(string kind, string detail, JsonObject? extra = null) { var o = extra ?? new JsonObject(); o["kind"] = kind; o["detail"] = detail; div.Add(o); }
                foreach (var r in Db.Rows(x.C, null, "SELECT p.tx_id, p.currency, SUM(p.amount_minor) s FROM cx_postings p JOIN cx_transactions t ON t.id=p.tx_id WHERE t.org_id=$o GROUP BY p.tx_id, p.currency HAVING s<>0", ("$o", org)))
                    D("tx_unbalanced", $"transaction {r["tx_id"]} sums to {r["s"]}");
                foreach (var r in Db.Rows(x.C, null, "SELECT i.id, i.state, i.amount_minor, b.currency, g.amount_minor g_amt, g.currency g_cur, g.state g_state FROM cx_items i JOIN cx_batches b ON b.id=i.batch_id LEFT JOIN cx_gateway_calls g ON g.key=i.gateway_key WHERE b.org_id=$o AND i.state IN ('sent','confirmed','reversed') AND i.gateway_key IS NOT NULL", ("$o", org)))
                {
                    if (r["g_amt"] == null) D("gateway_missing", $"item {r["id"]} is {r["state"]} but the provider has no call");
                    else if ((long)r["g_amt"]! != (long)r["amount_minor"]! || (string)r["g_cur"]! != (string)r["currency"]!) D("gateway_amount_mismatch", $"item {r["id"]}: ledger {r["amount_minor"]}, provider {r["g_amt"]}");
                    else if ((string)r["state"]! == "reversed" && (string)r["g_state"]! != "refunded") D("gateway_state_mismatch", $"item {r["id"]} reversed but provider says {r["g_state"]}");
                }
                foreach (var r in Db.Rows(x.C, null, "SELECT g.key FROM cx_gateway_calls g LEFT JOIN cx_items i ON i.id=g.item_id WHERE i.id IS NULL")) D("gateway_orphan", $"provider call {r["key"]} has no item");
                foreach (var (sk, states) in new[] { ("payroll:reserved", "'reserved','pending'"), ("payroll:transit", "'sent'"), ("payroll:paid", "'confirmed'") })
                    foreach (var acc in Db.Rows(x.C, null, "SELECT id, currency FROM cx_accounts WHERE org_id=$o AND system_key=$k", ("$o", org), ("$k", sk)))
                    {
                        var expected = Convert.ToInt64(Db.Scalar(x.C, null, $"SELECT COALESCE(SUM(i.amount_minor),0) FROM cx_items i JOIN cx_batches b ON b.id=i.batch_id WHERE b.org_id=$o AND b.currency=$c AND i.state IN ({states})", ("$o", org), ("$c", acc["currency"])));
                        var actual = CxBalance(x.C, null, (string)acc["id"]!);
                        if (expected != actual) D("holding_mismatch", $"{sk}: items say {expected}, ledger says {actual}");
                    }
                foreach (var s in (a["statement"] as JsonArray)?.OfType<JsonObject>() ?? [])
                {
                    var acc = Must(x.C, null, "cx_accounts", J.Req(s, "account_id")); var cur = (string)acc["currency"]!;
                    var declared = Money.Parse(J.Req(s, "balance"), cur); var actual = CxBalance(x.C, null, (string)acc["id"]!);
                    if (declared != actual) D("statement_mismatch", $"account {acc["name"]}: statement {Money.Display(declared, cur)}, ledger {Money.Display(actual, cur)}", new JsonObject { ["account_id"] = (string)acc["id"]!, ["statement_minor"] = declared, ["ledger_minor"] = actual });
                }
                return new JsonObject { ["ok"] = div.Count == 0, ["divergences"] = div };
            }, (c, tx, a) => J.Opt(a, "org_id"));
    }
}
