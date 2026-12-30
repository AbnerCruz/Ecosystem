using Microsoft.Data.Sqlite;
using Institution.Core;
using Institution.Core.Application;
using Institution.Core.Storage;
using Mai.Client;

namespace Mai.Local;

// Disposable host only. One scoped, read-only snapshot from the real Mai
// domain. The Android client cannot query a database or select an organization.
internal sealed partial class LocalOrganization(Platform domain,Actor human,MessagesBinding account,
    string room,string organization,Func<bool> live,bool localRoot=false) : IOrganizationActions
{
    public bool Supports(MessagesBinding binding,string chat)=>account==binding && chat==room &&
        human.PrincipalId==binding.PrincipalId && !human.IsOwner && human.Kind=="human";

    public Task<OrgView> ReadAsync(MessagesBinding binding,string chat,CancellationToken ct)=>Task.Run(()=>
        domain.Db.Read(c=>{
            using var tx=c.BeginTransaction(deferred:true);
            return Snapshot(c,tx,binding,chat,ct);
        }),ct);

    private OrgView Snapshot(SqliteConnection c,SqliteTransaction tx,MessagesBinding binding,string chat,CancellationToken ct)
    {
        void Require()
        {
            ct.ThrowIfCancellationRequested();
            if(!live() || !Supports(binding,chat) ||
                Db.Scalar(c,tx,"SELECT value FROM settings WHERE key='instance.id'") as string!=binding.InstanceId) throw new UnauthorizedAccessException();
            foreach(var action in new[]{"organizations.get","missions.read","agents.read"})
            {
                var grant=Authz.Require(c,tx,domain.Clock,human,action,organization);
                if (grant==null || !Authorized(new Ctx(domain,human,c,tx),action))
                    throw new UnauthorizedAccessException();
            }
        }
        Require();
        var name=Db.Scalar(c,tx,"""
            SELECT o.name FROM organizations o JOIN conversations r ON r.organization_id=o.id
            JOIN memberships m ON m.organization_id=o.id AND m.principal_id=$me
            JOIN principals me ON me.id=m.principal_id AND me.kind='human' AND me.state='active' AND me.is_owner=0
            JOIN participants p ON p.conversation_id=r.id AND p.principal_id=m.principal_id
            WHERE o.id=$org AND o.state='active' AND r.id=$room
                AND (m.valid_until IS NULL OR m.valid_until > $now)
            """,("$org",organization),("$room",room),("$me",human.PrincipalId),("$now",Ids.Ts(domain.Clock.Now))) as string
            ?? throw new UnauthorizedAccessException();
        var ancestry=Authz.Ancestors(c,tx,organization);
        if (ancestry.Count>=256 || ancestry.Distinct().Count()!=ancestry.Count) throw new UnauthorizedAccessException();
        foreach(var ancestor in ancestry)
            if(Db.Scalar(c,tx,"SELECT state FROM organizations WHERE id=$id",("$id",ancestor)) as string!="active")
                throw new UnauthorizedAccessException();

        var people=Db.Rows(c,tx,"""
            WITH roles AS (SELECT principal_id,group_concat(role, ' · ' ORDER BY role) AS names
                FROM memberships WHERE organization_id=$o AND (valid_until IS NULL OR valid_until > $now)
                GROUP BY principal_id)
            SELECT p.id,p.name,p.kind,m.names AS role,a.state,a.provider_id IS NOT NULL AS configured,
                json_extract(a.activation,'$.on_mission') AS automatic,
                a.state='active' AND a.provider_id IS NULL AND json_type(a.activation,'$.on_mission')='false'
                AND NOT EXISTS(SELECT 1 FROM executions e WHERE e.agent_id=a.id) AS local_only
            FROM roles m JOIN principals p ON p.id=m.principal_id
            LEFT JOIN agents a ON a.id=p.id AND a.home_org_id=$o
            WHERE p.state='active' AND (p.kind='human' OR a.id IS NOT NULL)
            ORDER BY p.name,p.id LIMIT 101
            """,("$o",organization),("$now",Ids.Ts(domain.Clock.Now))).Select(row=>new OrgMember((string)row["id"]!,(string)row["name"]!,
            row["kind"] is "human" ? row["role"] is "member" ? "Pessoa" : "Pessoa · "+row["role"] :
            row["state"] as string!="active" ? "Agente inativo" :
            row["configured"] is 0L ? "Agente sem provedor" :
            row["automatic"] is 0L ? "Agente sem início automático" : "Agente",row["local_only"] is 1L)).ToArray();
        var members=people.ToDictionary(p=>p.Id,p=>p.Name+" · "+p.Role);
        if(people.Length>100) throw new InvalidDataException();
        // Keep the complete graph for dependency links and draft validation.
        // Read each collection once within the same snapshot, independent of the visible page.
        var rows=Db.Rows(c,tx,"""
            SELECT id,parent_id,title,acceptance,state,assignee_id,version,priority,description,due_at,updated_at,
                EXISTS(SELECT 1 FROM mission_guidance g WHERE g.mission_id=missions.id) AS has_guidance
            FROM missions WHERE organization_id=$o ORDER BY priority DESC,created_at,id
            """,("$o",organization));
        var ids=rows.Select(m=>(string)m["id"]!).ToHashSet();
        var dependencies=Db.Rows(c,tx,"""
            SELECT d.mission_id,d.depends_on FROM mission_deps d JOIN missions m ON m.id=d.mission_id
            WHERE m.organization_id=$o ORDER BY d.mission_id,d.depends_on
            """,("$o",organization)).ToLookup(r=>(string)r["mission_id"]!,r=>(string)r["depends_on"]!);
        var events=Db.Rows(c,tx,"""
            SELECT subject_id,type,seq,json_extract(payload,'$.note') AS note,
                json_extract(payload,'$.original') AS original FROM events
            WHERE organization_id=$o AND type IN ('mission.cancelled','mission.done','mission.failed','mai.mission.replanned')
            ORDER BY seq DESC
            """,("$o",organization)).ToLookup(r=>(string)r["subject_id"]!);
        var tasks=rows.Select(m=>{
            ct.ThrowIfCancellationRequested();
            string id=(string)m["id"]!;
            var state=(string)m["state"]!;
            var transition=events[id].FirstOrDefault(e=>e["type"] as string=="mission."+state);
            var previous=events[id].FirstOrDefault(e=>e["type"] as string=="mai.mission.replanned")?["original"] as string;
            var assignee=m["assignee_id"] as string;
            var hidden=assignee!=null && !members.ContainsKey(assignee);
            return new OrgMission(id,(string)m["title"]!,m["acceptance"] as string??"",
                (string)m["state"]!,assignee!=null ?
                    members.GetValueOrDefault(assignee,"Responsável indisponível") : "Sem responsável",
                dependencies[id].Select(dep=>ids.Contains(dep)?dep:"").ToArray(),
                (long)m["version"]!,hidden?null:assignee,hidden,Convert.ToInt32(m["priority"]),m["description"] as string??"",
                state=="cancelled"?transition?["note"] as string:null,previous,m["due_at"] as string,
                m["updated_at"] as string,transition?["seq"] as long? ?? 0,
                m["parent_id"] is string parent && ids.Contains(parent)?parent:null,HasGuidance:(long)m["has_guidance"]! != 0);
        }).ToArray();
        Require();
        var data=new OrgView(binding,chat,name,people,tasks,null,Plans:ReadPlans(c,tx));
        var controls=Controls(new Ctx(domain,human,c,tx),data);
        Require();
        return data with { Controls=controls };
    }
}

internal sealed partial class LocalOrganization : IMissionHistory
{
    public Task<OrgView> ReadGuidanceAsync(MessagesBinding binding,string chat,string mission,CancellationToken ct)=>Task.Run(()=>
        domain.Db.Read(c=>{
            using var tx=c.BeginTransaction(deferred:true);
            var data=Snapshot(c,tx,binding,chat,ct);
            if(!data.Missions.Any(m=>m.Id==mission && m.HasGuidance)) throw new UnauthorizedAccessException();
            var history=data.Controls?.Allowed.Contains(OrgOp.EditMission)==true;
            var items=Db.Rows(c,tx,"""
                SELECT revision,content,author_id,changed_at FROM mission_guidance
                WHERE mission_id=$id ORDER BY revision DESC LIMIT $count
                """,("$id",mission),("$count",history?6:1)).Select(r=>new Mai.Context.GuidanceRevision(
                    (long)r["revision"]!,(string)r["content"]!,r["author_id"] is string a && data.People.Any(p=>p.Id==a)?a:null,
                    r["changed_at"] as string)).ToArray();
            return data with { Guidance=items };
        }),ct);

    public Task<OrgView> ReadHistoryAsync(MessagesBinding binding,string chat,string mission,CancellationToken ct)=>Task.Run(()=>
        domain.Db.Read(c=>{
            using var tx=c.BeginTransaction(deferred:true);
            var data=Snapshot(c,tx,binding,chat,ct);
            if(!data.Missions.Any(m=>m.Id==mission)) throw new UnauthorizedAccessException();
            var rows=Db.Rows(c,tx,"""
                SELECT seq,at,actor_id,subject_id,type,json_extract(payload,'$.note') AS note,
                    json_extract(payload,'$.title') AS title,json_extract(payload,'$.assignee_id') AS assignee,
                    json_extract(payload,'$.submission') AS submission,json_extract(payload,'$.transition') AS transition,json_extract(payload,'$.original') AS original,
                    json_extract(payload,'$.dependency') AS dependency,json_extract(payload,'$.fields') AS fields,
                    json_extract(payload,'$.to_id') AS team,json_extract(payload,'$.plan') AS plan
                FROM events WHERE (subject_id=$m AND organization_id=$o AND
                    (type LIKE 'mission.%' OR type LIKE 'mai.mission.%'))
                    OR (type='mission.created' AND organization_id=$o AND subject_id IN
                        (SELECT id FROM missions WHERE organization_id=$o AND parent_id=$m))
                    OR (type='relation.created' AND json_extract(payload,'$.type')='mai.coordinated_by'
                    AND json_extract(payload,'$.from_id')=$m AND json_extract(payload,'$.scope')=$scope)
                ORDER BY seq
                """,("$m",mission),("$o",organization),("$scope","org:"+organization));
            // A receipt supplies context for one native transition, never a second activity.
            var markers=rows.Where(r=>r["transition"] is long).ToLookup(r=>(r["transition"],r["actor_id"]));
            string Person(object? id)=>data.People.FirstOrDefault(p=>p.Id==id as string)?.Name??"Pessoa indisponível";
            string Title(object? id)=>data.Missions.FirstOrDefault(m=>m.Id==id as string)?.Title??"Etapa indisponível";
            var result=new List<OrgActivity>();
            var owner=data.Missions.Single(m=>m.Id==mission).Person;
            var rounds=new Dictionary<long,int>();
            var submissions=new Dictionary<long,int>();
            long? pending=null;
            // Legacy receipts omitted the native sequence. Only associate a single
            // preceding review transition by this assignee within the same round.
            foreach(var r in rows.Where(r=>r["actor_id"] as string==owner && owner!=null))
            {
                if(r["type"] is "mission.review") pending=pending==null?(long)r["seq"]!:0;
                if(r["type"] is not "mai.mission.submitted") continue;
                int number=submissions.Count+1;
                submissions[(long)r["seq"]!]=number;
                if(pending is >0 && (r["transition"]==null || r["transition"] as long?==pending))
                    rounds[pending.Value]=number;
                pending=null;
            }
            foreach(var row in rows)
            {
                ct.ThrowIfCancellationRequested();
                var seq=(long)row["seq"]!;
                var linked=markers[(row["seq"],row["actor_id"])].Where(r=>(long)r["seq"]!>seq).ToArray();
                var decision=linked.FirstOrDefault(r=>r["type"] as string=="mai.mission.reviewed");
                bool reviewed=decision!=null;
                int round=decision?["submission"] is long receipt?submissions.GetValueOrDefault(receipt):rounds.GetValueOrDefault(seq);
                var note=row["note"] as string??"";
                string label,detail="";
                switch(row["type"])
                {
                    case "mai.mission.resource.added":
                    case "mai.mission.resource.changed":
                    case "mai.mission.resource.removed":
                        if(row["plan"] is not string json || System.Text.Json.JsonSerializer.Deserialize<ResourcePlan>(json) is not {} plan) continue;
                        label=row["type"] switch { "mai.mission.resource.removed"=>"Recurso retirado do plano",
                            "mai.mission.resource.added"=>"Recurso planejado",_=>"Estimativa alterada"};
                        detail=plan.Summary+" · "+Person(plan.Owner)+" · "+plan.Deadline+"\n"+plan.Purpose;
                        break;
                    case "mission.created": label=row["subject_id"] as string==mission?"Missão criada":"Subtarefa criada"; detail=row["title"] as string??""; break;
                    case "mission.assigned":
                        label=linked.Any(r=>r["type"] is "mai.mission.recovered")?"Missão assumida após falha":"Responsável definido";
                        detail=Person(row["assignee"]);
                        break;
                    case "mission.updated":
                        label="Missão alterada";
                        if(linked.FirstOrDefault(r=>r["type"] as string=="mai.mission.fields")?["fields"] is string fields)
                            detail=string.Join(" · ",System.Text.Json.JsonSerializer.Deserialize<string[]>(fields)??[]);
                        break;
                    case "mission.waiting_dependency":
                        if(linked.Any(r=>r["type"] as string=="mai.mission.dependency")) continue;
                        label="Aguardando etapa"; break;
                    case "mai.mission.dependency": label="Dependência adicionada"; detail=Title(row["dependency"]); break;
                    case "mission.ready": label="Pronta para iniciar"; break;
                    case "mission.review": label=round>0?$"Entrega {round} enviada para revisão":"Enviada para revisão"; break;
                    case "mission.in_progress":
                        label=reviewed?round>0?$"Ajuste solicitado na entrega {round}":"Ajuste solicitado":"Em andamento";
                        if(reviewed) detail=note;
                        break;
                    case "mission.done": label=reviewed?round>0?$"Entrega {round} aceita":"Entrega aceita":"Missão concluída"; if(reviewed) detail=note; break;
                    case "mission.failed": label="Missão falhou"; break;
                    case "mission.blocked": label="Missão bloqueada"; break;
                    case "mission.waiting_approval": label="Aguardando autorização"; break;
                    case "mission.cancelled": label="Missão cancelada"; detail=note; break;
                    case "mai.mission.replanned": label="Plano substituído"; detail=Title(row["original"]); break;
                    case "relation.created":
                        if(data.Controls?.Units.FirstOrDefault(t=>t.Id==row["team"] as string) is not {} team) continue;
                        label="Equipe definida"; detail=team.Name; break;
                    default: continue;
                }
                var author=row["actor_id"]==null?"Sistema":Person(row["actor_id"]);
                result.Add(new(seq,(string)row["at"]!,author,label,detail,round,reviewed && row["type"] is "mission.done",reviewed,
                    round>0 && row["type"] is "mission.review" && row["actor_id"] as string==human.PrincipalId));
            }
            result.Reverse();
            return data with {Activity=result.ToArray()};
        }),ct);
}
