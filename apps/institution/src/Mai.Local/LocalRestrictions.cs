using System.Text.Json.Nodes;
using Institution.Core.Application;
using Institution.Core.Storage;
using Mai.Client;

namespace Mai.Local;

internal sealed partial class LocalOrganization
{
    private OrgRestriction[] Restrictions(Ctx x,OrgView data,OrgOp[] allowed,string[] humans)
    {
        var list=new List<OrgRestriction>();
        var members=data.People.ToDictionary(p=>p.Id);
        bool Eligible(string id)=>members.TryGetValue(id,out var person) &&
            data.People.Count(m=>Same(m.Name,person.Name))==1;
        if(allowed.Contains(OrgOp.Revoke))
        {
            // Only a grant issued by this human to another current participant.
            // Never revoke a parent or a delegable/wildcard/instance grant here.
            var grants=Db.Rows(x.C,x.Tx,"""
                SELECT id,subject_id,action,expires_at FROM grants g
                WHERE scope=$scope AND granted_by=$me AND subject_id<>$me AND delegable=0
                  AND revoked_at IS NULL AND action IN ('missions.read','agents.read','organizations.get')
                  AND NOT EXISTS (SELECT 1 FROM grants child WHERE child.parent_grant_id=g.id)
                ORDER BY subject_id,action,id
                """,("$scope","org:"+organization),("$me",human.PrincipalId));
            foreach(var row in grants)
            {
                string target=(string)row["subject_id"]!,id=(string)row["id"]!;
                if(!humans.Contains(target) || !Eligible(target) ||
                   !Authz.GrantValid(x.C,x.Tx,id,x.Now)) continue;
                string label=row["action"] switch {
                    "missions.read"=>"Leitura de missões","agents.read"=>"Leitura de agentes",_=>"Consulta da organização"};
                if(grants.Any(other=>other!=row && other["subject_id"] as string==target &&
                    other["action"] as string==row["action"] as string))
                    label+=" · ID da permissão "+id;
                list.Add(new(OrgOp.Revoke,id,target,label,0));
            }
        }
        if(allowed.Contains(OrgOp.RemoveTools))
        {
            var agents=Db.Rows(x.C,x.Tx,"""
                SELECT id,version,tools FROM agents a WHERE home_org_id=$o AND state='active'
                  AND provider_id IS NULL AND tools<>'[]'
                  AND json_type(activation,'$.on_message')='false' AND json_type(activation,'$.on_mission')='false'
                  AND NOT EXISTS (SELECT 1 FROM executions e WHERE e.agent_id=a.id)
                  AND NOT EXISTS (SELECT 1 FROM memberships m WHERE m.principal_id=a.id AND m.organization_id<>$o)
                  AND NOT EXISTS (SELECT 1 FROM grants g WHERE g.subject_id=a.id AND g.revoked_at IS NULL)
                ORDER BY id
                """,("$o",organization));
            foreach(var row in agents)
            {
                string id=(string)row["id"]!;
                if(!Eligible(id) || JsonNode.Parse((string)row["tools"]!) is not JsonArray {Count:>0 and <=12} tools) continue;
                if(tools.Any(t=>t is not JsonValue value || !value.TryGetValue<string>(out var cmd) ||
                    !Creation.Printable(cmd,100) || !domain.Commands.TryGetValue(cmd,out var def) || !def.AgentTool)) continue;
                list.Add(new(OrgOp.RemoveTools,id,id,string.Join(", ",tools.Select(t=>t!.ToString() switch {
                    "missions.get"=>"Consultar missão", "organizations.get"=>"Consultar organização",
                    "agents.get"=>"Consultar agente", "missions.list"=>"Listar missões",var command=>command})),(long)row["version"]!));
            }
        }
        return list.ToArray();
    }
}
