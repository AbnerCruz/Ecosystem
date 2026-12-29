using System.Text.Json.Nodes;
using Institution.Core.Storage;
using Microsoft.Data.Sqlite;

namespace Institution.Core.Application;

public sealed partial class Platform
{
    // Internal composition only. No API command, agent tool or production adapter enables this policy.
    // The owner supplies concrete work, never a turn allowance. Existing executions retain max_steps.
    internal string StartMissionAgenda(Actor owner, string agent, string org, IReadOnlyList<string> titles, Guid intent)
    {
        if (owner is not { Kind: "human", IsOwner: true, ExecutionId: null } || intent == Guid.Empty ||
            WorkerPin != null || ModelAdapterFactory == null)
            throw new UnauthorizedAccessException();
        var items = titles.Select(t => t.Trim()).ToArray();
        if (items.Length == 0 || items.Any(t => t.Length is 0 or > 300 || t.Any(char.IsControl)) ||
            items.Distinct(StringComparer.Ordinal).Count() != items.Length)
            throw new ArgumentException("Expected distinct mission titles.", nameof(titles));
        var plan = new JsonObject { ["owner"] = owner.PrincipalId, ["agent"] = agent, ["org"] = org,
            ["remaining"] = new JsonArray(items.Select(t => (JsonNode)t).ToArray()) };
        var key = "agenda:" + intent.ToString("N");
        var result = ExecuteCore(owner, "executions.start", new() { ["agent_id"] = agent,
            ["prompt"] = "Registrar as missões autorizadas, sem atribuição." }, key, null, agenda: plan);
        return result!["execution_id"]!.ToString();
    }

    private void AttachAgenda(Ctx x, string execution, JsonObject plan)
    {
        var agent = Must(x.C, x.Tx, "agents", J.Req(plan, "agent"));
        var provider = Must(x.C, x.Tx, "providers", agent["provider_id"] as string ?? "");
        plan["agent_version"] = (long)agent["version"]!;
        plan["provider"] = (string)provider["id"]!;
        plan["provider_version"] = (long)provider["version"]!;
        plan["grant"] = Authz.Find(x.C, x.Tx, Clock, J.Req(plan, "agent"), "missions.create", J.Req(plan, "org"))?.Id;
        if (!AgendaCurrent(x.C, x.Tx!, plan, J.Req(plan, "agent")))
            throw new DomainException("agenda_unavailable", "Mission planning unavailable", 403);
        Db.Exec(x.C, x.Tx, "UPDATE executions SET checkpoint=json_set(checkpoint,'$.agenda',json($a)) WHERE id=$e",
            ("$a", J.S(plan)), ("$e", execution));
        LogExec(x.C, x.Tx!, execution, "agenda_bound", new JsonObject() { ["owner"] = x.Actor.PrincipalId,
            ["digest"] = Ids.Sha256(J.Canonical(plan)) }, x.Now);
    }

    internal bool AgendaCurrent(SqliteConnection c, SqliteTransaction tx, JsonObject plan, string agent)
    {
        if (WorkerPin != null || ModelAdapterFactory == null || agent != J.Req(plan, "agent")) return false;
        var org = J.Req(plan, "org");
        var grant = Authz.Find(c, tx, Clock, agent, "missions.create", org);
        if (grant is not { RequiresApproval: false } || grant.Id != J.Opt(plan, "grant")) return false;
        try { Authz.EnsureActive(c, tx, new Actor(agent, false, "agent")); }
        catch (DomainException) { return false; }
        var row = Db.Row(c, tx, """
            SELECT p.* FROM agents a JOIN providers p ON p.id=a.provider_id
            JOIN organizations o ON o.id=a.home_org_id
            WHERE a.id=$agent AND a.version=$av AND o.id=$org AND o.state='active'
              AND p.id=$provider AND p.version=$pv
              AND EXISTS (SELECT 1 FROM principals WHERE id=$owner AND is_owner=1 AND kind='human' AND state='active')
              AND EXISTS (SELECT 1 FROM json_each(a.tools) WHERE value='missions.create')
            """, ("$agent", agent), ("$av", plan["agent_version"]!.GetValue<long>()), ("$org", org),
            ("$provider", J.Req(plan, "provider")), ("$pv", plan["provider_version"]!.GetValue<long>()),
            ("$owner", J.Req(plan, "owner")));
        return row != null && LocalProviderAllowed(row) && LocalModelEndpoint((string)row["base_url"]!);
    }

    internal static JsonObject NextMission(JsonObject plan) => new()
    {
        ["organization_id"] = J.Req(plan, "org"), ["title"] = plan["remaining"]![0]!.ToString()
    };

    // A tool ID, model assertion or successful query cannot satisfy an item.
    internal static bool ConfirmMission(SqliteConnection c, SqliteTransaction tx, JsonObject plan, string execution, string key)
    {
        if (!key.StartsWith(execution + ":", StringComparison.Ordinal)) return false;
        var id = Db.Scalar(c, tx, """
            SELECT m.id FROM idempotency i JOIN missions m ON m.id=json_extract(i.result,'$.id')
            WHERE i.key=$key AND i.principal_id=$agent AND i.command='missions.create'
              AND m.created_by=$agent AND m.organization_id=$org AND m.title=$title
              AND m.assignee_id IS NULL AND m.state='open'
              AND EXISTS (SELECT 1 FROM events v JOIN executions e ON e.correlation_id=v.correlation_id
                          WHERE e.id=$execution AND v.type='mission.created' AND v.subject_id=m.id AND v.actor_id=$agent)
            """, ("$key", key), ("$execution", execution), ("$agent", J.Req(plan, "agent")), ("$org", J.Req(plan, "org")),
            ("$title", plan["remaining"]![0]!.ToString())) as string;
        if (id == null) return false;
        ((JsonArray)plan["remaining"]!).RemoveAt(0);
        return true;
    }
}
