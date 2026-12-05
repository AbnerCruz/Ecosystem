using System.Text.Json.Nodes;
using Institution.Core.Storage;
using Microsoft.Data.Sqlite;

namespace Institution.Core.Application;

public sealed partial class Platform
{
    /// <summary>Who did what in a mission tree: subtasks with author and state, an aggregate progress, and one cost view over all runs.
    /// Read-only: the parent's own state is never changed here (closing stays configurable).</summary>
    internal void AddProgressAndCost(SqliteConnection c, Actor actor, JsonObject m, string missionId)
    {
        var all = Db.Rows(c, null, "SELECT s.id, s.title, s.state, s.result, s.assignee_id, s.created_by, s.organization_id, p.name AS assignee_name, s.updated_at FROM missions s LEFT JOIN principals p ON p.id=s.assignee_id WHERE s.parent_id=$i ORDER BY s.created_at", ("$i", missionId));
        // Being a subtask is not authorization: each one passes the same visibility rule as missions.get.
        var subs = all.Where(r => CanSeeMission(c, null, actor, r)).ToList();
        foreach (var r in subs) { r.Remove("created_by"); r.Remove("organization_id"); }
        if (all.Count > subs.Count) m["hidden_subtasks"] = all.Count - subs.Count;
        m["subtasks"] = new JsonArray(subs.Select(r => (JsonNode)J.RowToJson(r)).ToArray());
        int done = subs.Count(r => r["state"] as string == "done"), review = subs.Count(r => r["state"] as string == "review"), failed = subs.Count(r => r["state"] as string is "failed" or "cancelled");
        m["progress"] = new JsonObject { ["total"] = subs.Count, ["done"] = done, ["in_review"] = review, ["failed_or_cancelled"] = failed, ["open"] = subs.Count - done - review - failed };
        var ids = new List<string> { missionId }; ids.AddRange(subs.Select(r => (string)r["id"]!));
        var usages = new List<JsonObject>();
        foreach (var id in ids)
            foreach (var r in Db.Rows(c, null, "SELECT usage FROM executions WHERE mission_id=$i", ("$i", id)))
                usages.Add(J.O(r["usage"] as string));
        m["cost"] = CostView.Summarize(usages);
    }
}

public sealed partial class Platform
{
    /// <summary>Data the readable export needs: subtasks with author and result, and the review history (accept/reject with feedback and who decided).</summary>
    internal void AddOutcomeData(SqliteConnection c, SqliteTransaction? tx, Actor actor, JsonObject m, string missionId)
    {
        var all = Db.Rows(c, tx, "SELECT s.id, s.title, s.state, s.result, s.assignee_id, s.created_by, s.organization_id, p.name AS assignee_name FROM missions s LEFT JOIN principals p ON p.id=s.assignee_id WHERE s.parent_id=$i ORDER BY s.created_at", ("$i", missionId));
        var vis = all.Where(r => CanSeeMission(c, tx, actor, r)).ToList();
        m["subtasks"] = new JsonArray(vis.Select(r => (JsonNode)new JsonObject { ["id"] = r["id"] as string, ["title"] = r["title"] as string, ["state"] = r["state"] as string, ["result"] = r["result"] as string, ["assignee_name"] = r["assignee_name"] as string }).ToArray());
        if (all.Count > vis.Count) m["hidden_subtasks"] = all.Count - vis.Count;
        m["reviews"] = new JsonArray(Db.Rows(c, tx, "SELECT e.type, e.payload, e.at, p.name AS actor_name FROM events e LEFT JOIN principals p ON p.id=e.actor_id WHERE e.subject_id=$i AND e.type IN ('mission.done','mission.in_progress','mission.review') ORDER BY e.seq", ("$i", missionId))
            .Where(r => r["type"] as string != "mission.in_progress" || J.O(r["payload"] as string)["note"] is JsonValue)
            .Select(r => (JsonNode)new JsonObject
            {
                ["kind"] = (r["type"] as string) switch { "mission.done" => "aceita", "mission.in_progress" => "devolvida", _ => "enviada para revisão" },
                ["by"] = r["actor_name"] as string, ["at"] = r["at"] as string, ["note"] = J.O(r["payload"] as string)["note"]?.ToString(),
            }).ToArray());
    }

    /// <summary>Same rule as missions.list/missions.get: assignee, creator, or a missions.read grant on its organization.</summary>
    internal bool CanSeeMission(SqliteConnection c, SqliteTransaction? tx, Actor actor, Dictionary<string, object?> r)
        => r["assignee_id"] as string == actor.PrincipalId || r["created_by"] as string == actor.PrincipalId || Authz.Allowed(c, tx, Clock, actor, "missions.read", r["organization_id"] as string)
           || (ReviewerOf(c, tx, (string)r["id"]!) == actor.PrincipalId && Authz.Allowed(c, tx, Clock, actor, "missions.review", r["organization_id"] as string));

    /// <summary>Readable outcome section of MISSION.md: result, subtasks (who did what) and review, matching mission.json.</summary>
    internal static void AppendOutcome(System.Text.StringBuilder md, JsonObject m)
    {
        md.AppendLine("## Situação").AppendLine().AppendLine(StateLabel(m["state"]?.ToString())).AppendLine();
        md.AppendLine("## Resultado").AppendLine().AppendLine(m["result"]?.ToString() is { Length: > 0 } r ? r : "(ainda sem resultado)").AppendLine();
        if (m["subtasks"] is JsonArray { Count: > 0 } subs)
        {
            md.AppendLine("## Subtarefas").AppendLine();
            foreach (var s in subs) md.AppendLine($"- **{s?["title"]}**, por {s?["assignee_name"] ?? "(sem responsável)"}: {StateLabel(s?["state"]?.ToString())}" + (s?["result"]?.ToString() is { Length: > 0 } sr ? $"\n  - Resultado: {sr.Replace("\n", " ")}" : ""));
            md.AppendLine();
        }
        if (m["hidden_subtasks"] is JsonNode h) md.AppendLine($"({h} subtarefa(s) sem permissão de leitura para quem exportou; não incluídas.)").AppendLine();
        md.AppendLine("## Revisão").AppendLine();
        if (m["reviews"] is JsonArray { Count: > 0 } revs)
            foreach (var v in revs) md.AppendLine($"- {v?["at"]}: {v?["kind"]}" + (v?["by"] is JsonNode b ? $" por {b}" : "") + (v?["note"]?.ToString() is { Length: > 0 } n ? $": {n}" : ""));
        else md.AppendLine("(sem revisão registrada)");
        md.AppendLine();
    }

    internal static string StateLabel(string? s) => s switch
    {
        "open" => "Aberta", "ready" => "Pronta para começar", "in_progress" => "Em andamento", "waiting_dependency" => "Aguardando outra tarefa",
        "waiting_approval" => "Aguardando aprovação", "blocked" => "Bloqueada", "review" => "Em revisão", "done" => "Concluída", "failed" => "Falhou", "cancelled" => "Cancelada", _ => s ?? "—",
    };
}
