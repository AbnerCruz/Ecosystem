using Institution.Core;
using Institution.Core.Application;
using Institution.Core.Storage;
using Mai.Context;
using Microsoft.Data.Sqlite;

namespace Institution.Server;

// Proposed, opt-in only. No registered host implements this interface. An organization
// or a room membership alone does not bind an execution to a conversation.
internal interface IAgentEvidenceV1 : IContextProof
{
    string? BoundMission(ConfirmedContext session,string room,string organization);
    string? AcceptanceKey(ConfirmedContext session,string room,string mission);
    bool Confirms(ConfirmedContext session,string room,string organization,string mission,string agent,string execution);
}

internal sealed partial class ContextQuery
{
    private ConversationWork AgentEvidence(SqliteConnection c,SqliteTransaction tx,ConversationWork work,
        string? selected,IAgentEvidenceV1 proof,bool load)
    {
        var reviewer=new Actor(Viewer.Participant,false,"human");
        var org=work.OrganizationId;
        var target=proof.BoundMission(bound,work.Room,org);
        var agents=work.Members.Where(p=>p.Agent!=null).Select(p=>p.Id).ToHashSet();
        var eligible=new[]{"missions.review","executions.read","artifacts.read"}.All(a=>Direct(c,tx,reviewer,a,org));
        return work with {Missions=work.Missions.Select(m=>{
            if(m.Responsible is not {} agent || !agents.Contains(agent) || m.State is not ("review" or "done") ||
                selected!=null && selected!=m.Id) return m;
            var hidden=m with {HasResult=false,Parts=null};
            if(!eligible || m.Id!=target) return hidden;
            // Only completed worker submissions in the current assignment. Never infer
            // submission from a file, text message, tool intent or model completion.
            var done=m.State=="done";
            var key=done ? proof.AcceptanceKey(bound,work.Room,m.Id) : null;
            if(done && string.IsNullOrWhiteSpace(key)) return hidden;
            var rows=Db.Rows(c,tx,"""
                SELECT e.id, a.id AS file,a.name,a.version,a.sha256,
                  json_extract(i.result,'$.result') AS summary,json_extract(i.result,'$.version') AS revision,
                  (m.result=json_extract(i.result,'$.result') AND m.evidence=json_extract(i.result,'$.evidence')) AS current
                FROM missions m JOIN agents g ON g.id=m.assignee_id AND g.home_org_id=m.organization_id
                JOIN principals p ON p.id=g.id AND p.kind='agent' AND p.state='active'
                JOIN participants t ON t.principal_id=g.id AND t.conversation_id=$room
                JOIN executions e ON e.mission_id=m.id AND e.agent_id=g.id AND e.state='completed'
                JOIN exec_log l ON l.execution_id=e.id AND l.kind='tool_call' AND json_extract(l.data,'$.tool')='missions.submit'
                JOIN idempotency i ON i.key=json_extract(l.data,'$.key') AND i.principal_id=g.id AND i.command='missions.submit'
                JOIN artifacts a ON a.id=json_extract(i.result,'$.evidence[0]') AND a.owner_id=g.id
                  AND a.mission_id=m.id AND a.organization_id=m.organization_id AND a.media_type='text/plain'
                  AND a.classification='org' AND a.size BETWEEN 1 AND 200000
                  AND a.source='principal:'||g.id||'/exec:'||e.id
                JOIN events q ON q.type='execution.queued' AND q.subject_id=e.id
                WHERE m.id=$id AND m.organization_id=$org AND m.assignee_id=$agent AND m.version=$v AND m.state=$state
                  AND m.requires_human_acceptance=1 AND m.requires_evidence=1
                  AND json_extract(i.result,'$.id')=m.id AND json_extract(i.result,'$.state')='review'
                  AND json_array_length(i.result,'$.evidence')=1
                  AND EXISTS (SELECT 1 FROM memberships b WHERE b.principal_id=g.id AND b.organization_id=$org
                    AND (b.valid_until IS NULL OR b.valid_until>$now))
                  AND NOT EXISTS (SELECT 1 FROM events r WHERE r.type='mission.assigned' AND r.subject_id=m.id
                    AND r.seq>q.seq AND json_extract(r.payload,'$.assignee_id') IS NOT g.id)
                  AND (m.state='review' OR EXISTS (SELECT 1 FROM events d JOIN principals h ON h.id=d.actor_id
                    JOIN idempotency r ON r.key=$key AND r.command='missions.review' AND r.principal_id=h.id
                      AND json_extract(r.result,'$.id')=m.id AND json_extract(r.result,'$.version')=m.version
                      AND json_extract(r.result,'$.state')='done' AND json_extract(r.result,'$.assignee_id')=g.id
                      AND json_extract(r.result,'$.evidence')=m.evidence AND json_extract(r.result,'$.result')=m.result
                    WHERE d.subject_id=m.id AND d.organization_id=$org AND d.type='mission.done' AND d.seq>q.seq
                    AND h.kind='human' AND h.id=$me AND h.id<>g.id))
                ORDER BY revision DESC
                """,("$room",work.Room),("$org",org),("$id",m.Id),("$state",m.State),("$agent",agent),
                ("$key",key),("$me",Viewer.Participant),("$v",m.Version),("$now",Ids.Ts(domain.Clock.Now)));
            if(rows.Count==0 || rows[0]["current"] is not 1L || rows[0]["revision"] is not long revision ||
                revision>m.Version-(done?1:0)) return hidden;
            // A dependency edit advances the mission revision without resubmitting.
            // Require the latest review transition to originate from this run.
            if(Db.Scalar(c,tx,"""
                SELECT 1 FROM executions e JOIN events s ON s.subject_id=e.mission_id
                  AND s.actor_id=e.agent_id AND s.correlation_id=e.correlation_id
                WHERE e.id=$run AND s.organization_id=$org AND s.type='mission.review'
                  AND s.seq=(SELECT MAX(seq) FROM events WHERE subject_id=$id AND type='mission.review')
                """,("$run",rows[0]["id"]),("$org",org),("$id",m.Id))==null) return hidden;
            var remaining=m.Parts?.Select(p=>p.Round).ToHashSet();
            var parts=new List<ResultPart>();
            foreach(var row in rows)
            {
                if(row["name"] as string!=rows[0]["name"] as string ||
                    !proof.Confirms(bound,work.Room,org,m.Id,agent,(string)row["id"]!))
                {
                    if(row==rows[0] || !load && m.Parts?.Any(p=>p.Round==(long)row["version"]!)==true) return hidden;
                    continue;
                }
                remaining?.Remove((long)row["version"]!);
                if(!load || selected!=m.Id) continue;
                // Reuse the canonical artifact reader. Do not serialize a partial
                // document, internal identifier, path, model trace or raw receipt.
                var file=domain.Execute(reviewer,"artifacts.read",new(){["id"]=(string)row["file"]!});
                var text=file?["content"]?.ToString();
                if(file?["classification"]?.ToString()!="org" || file["hash_verified"]?.GetValue<bool>()!=true || file["truncated"]?.GetValue<bool>()!=false ||
                    file["sha256"]?.ToString()!=row["sha256"] as string || text is not {Length:>0 and <=300} ||
                    row["summary"] is not string summary || summary.Length is 0 or >500 ||
                    row["name"] is not string name || name.Length is 0 or >48) return hidden;
                parts.Add(new(name,(long)row["version"]!,summary,text,false,done && row==rows[0]));
            }
            if(remaining?.Count>0) return hidden;
            return m with {HasResult=true,Parts=load && selected==m.Id ? parts.ToArray():null};
        }).ToArray()};
    }
}
