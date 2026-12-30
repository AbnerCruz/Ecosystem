using System.Text.Json;
using System.Text.Json.Nodes;
using Institution.Core;
using Institution.Core.Application;
using Institution.Core.Execution;
using Institution.Core.Storage;
using Mai.Client;

namespace Mai.Local;

internal sealed partial class LocalOrganization
{
    private static string Command(OrgOp op)=>op switch {
        OrgOp.Rename=>"organizations.update", OrgOp.CreateUnit=>"organizations.create",
        OrgOp.Join=>"memberships.add", OrgOp.Leave or OrgOp.Transfer=>"memberships.remove",
        OrgOp.Link or OrgOp.Team=>"relations.create", OrgOp.CreateAgent=>"agents.create", OrgOp.EditAgent=>"agents.update",
        OrgOp.CancelMission=>"missions.cancel", OrgOp.CreateMission or OrgOp.CreateChild or OrgOp.Replan=>"missions.create", OrgOp.EditMission or OrgOp.PlanResource or OrgOp.RemoveResource=>"missions.update",
        OrgOp.Assign or OrgOp.Recover=>"missions.assign", OrgOp.Depend=>"missions.add_dependency",
        OrgOp.Revoke=>"grants.revoke", OrgOp.RemoveTools=>"agents.update",
        OrgOp.Submit=>"missions.submit", OrgOp.Accept or OrgOp.Return=>"missions.review",
        _=>throw new UnauthorizedAccessException()
    };

    private bool Authorized(Ctx x,string action,string? principal=null)
    {
        var g=Authz.Find(x.C,x.Tx,domain.Clock,principal??human.PrincipalId,action,organization);
        return g is {RequiresApproval:false,ParentId:null} && (g.Scope=="org:"+organization || localRoot && g.Scope=="instance") && g.Action==action &&
            Db.Scalar(x.C,x.Tx,"SELECT limits FROM grants WHERE id=$id",("$id",g.Id)) as string=="{}";
    }

    private OrgControls? Controls(Ctx x,OrgView data)
    {
        // A generic worker can fire on any domain event. Never enable
        // management for such a host, even when the dispatcher is paused.
        bool triggers=Db.Scalar(x.C,x.Tx,"SELECT 1 FROM triggers WHERE kind='event' AND enabled=1 LIMIT 1")!=null;
        OrgOp[] allowed=triggers ? [] : Enum.GetValues<OrgOp>().Where(op=>Authorized(x,Command(op)) &&
            (op!=OrgOp.Recover || Authorized(x,"executions.read") && Authorized(x,"missions.submit")) &&
            (op!=OrgOp.Replan || Authorized(x,"missions.cancel") && Authorized(x,"missions.add_dependency")) &&
            (op!=OrgOp.Transfer || Authorized(x,"memberships.add")) &&
            (op!=OrgOp.Revoke || Authorized(x,"grants.list")) &&
            (op!=OrgOp.RemoveTools || Authorized(x,"tools.list"))).ToArray();
        bool balances=Authorized(x,"resources.list");
        if (allowed.Length==0 && !balances) return null;
        var c=x.C; var tx=x.Tx;
        var units=Db.Rows(c,tx,"SELECT id,name,version FROM organizations WHERE parent_id=$o AND state='active' ORDER BY id LIMIT 101",("$o",organization));
        // Work stays in the conversation's organization. The most recent
        // relation assigns coordination, without changing team membership.
        var routing=Db.Rows(c,tx,"""
            SELECT r.from_id,r.to_id FROM relations r JOIN missions m ON m.id=r.from_id
            WHERE m.organization_id=$o AND r.scope=$scope AND r.type='mai.coordinated_by'
              AND (r.valid_until IS NULL OR r.valid_until>$now)
            ORDER BY r.rowid DESC
            """,("$o",organization),("$scope","org:"+organization),("$now",x.Now))
            .DistinctBy(r=>r["from_id"]).ToArray();
        var visible=data.People.Select(p=>p.Id).ToHashSet();
        var seats=Db.Rows(c,tx,"""
            SELECT m.id,m.organization_id,m.principal_id,m.role,m.valid_until FROM memberships m
            JOIN organizations o ON o.id=m.organization_id
            WHERE o.parent_id=$o AND o.state='active' AND (m.valid_until IS NULL OR m.valid_until>$now)
            ORDER BY m.id
            """,("$o",organization),("$now",x.Now)).Where(r=>visible.Contains((string)r["principal_id"]!))
            .ToLookup(r=>(string)r["organization_id"]!,r=>new OrgSeat((string)r["id"]!,
                (string)r["principal_id"]!,(string)r["role"]!,r["valid_until"] as string));
        var teams=units.Select(row=>new OrgUnit((string)row["id"]!,(string)row["name"]!,
            routing.Where(r=>r["to_id"] as string==row["id"] as string)
                .Select(r=>(string)r["from_id"]!).Order().ToArray(),seats[(string)row["id"]!].ToArray())).OrderBy(u=>u.Name).ToArray();
        var links=Db.Rows(c,tx,"""
            SELECT id,to_id,type FROM relations WHERE from_id=$o AND scope=$scope AND type IN ('coordinates','reviews','supports')
            AND (valid_until IS NULL OR valid_until>$now) ORDER BY id LIMIT 101
            """,("$o",organization),("$scope","org:"+organization),("$now",x.Now));
        if (units.Count>100 || links.Count>100) return null;
        var members=data.People.ToDictionary(m=>m.Id);
        var humans=Db.Rows(c,tx,"""
            SELECT p.id FROM principals p JOIN participants t ON t.principal_id=p.id
            WHERE t.conversation_id=$r AND p.state='active' AND p.kind='human' AND p.is_owner=0 ORDER BY p.id
            """,("$r",room)).Select(row=>(string)row["id"]!).Where(members.ContainsKey).ToArray();
        // Only profiles with both triggers explicitly off and no authority, tools,
        // provider or execution history can be edited from a conversation.
        var profiles=allowed.Contains(OrgOp.EditAgent) ? Db.Rows(c,tx,"""
            SELECT id,version,instructions,instructions_version,model FROM agents a
            WHERE home_org_id=$o AND state='active' AND provider_id IS NULL AND tools='[]'
              AND json_type(activation,'$.on_message')='false' AND json_type(activation,'$.on_mission')='false'
              AND NOT EXISTS(SELECT 1 FROM grants g WHERE g.subject_id=a.id AND g.revoked_at IS NULL)
              AND NOT EXISTS(SELECT 1 FROM executions e WHERE e.agent_id=a.id)
              AND NOT EXISTS(
                SELECT 1 FROM memberships m WHERE m.principal_id=a.id AND m.organization_id<>$o AND NOT (
                    m.valid_until IS NULL AND EXISTS(
                        SELECT 1 FROM organizations child WHERE child.id=m.organization_id
                        AND child.parent_id=$o AND child.state='active')))
            ORDER BY id
            """,("$o",organization)).Where(r=>members.ContainsKey((string)r["id"]!))
            .Select(r=>new OrgProfile((string)r["id"]!,(long)r["version"]!,(string)r["instructions"]!,
                (long)r["instructions_version"]!,r["model"] as string??"")).ToArray() : [];
        var executed=Db.Rows(c,tx,"""
            SELECT DISTINCT e.mission_id FROM executions e JOIN missions m ON m.id=e.mission_id
            WHERE m.organization_id=$o
            """,("$o",organization)).Select(r=>(string)r["mission_id"]!).ToHashSet();
        var editable=data.Missions.Where(m=>m.State is "open" or "ready" or "waiting_dependency" &&
            !m.HiddenAssignee && (m.Person==null || humans.Contains(m.Person) || profiles.Any(p=>p.Id==m.Person)) && !m.Dependencies.Contains("") &&
            !executed.Contains(m.Id))
            .Select(m=>m.Id).ToArray();
        var resources=balances ? Db.Rows(c,tx,"""
            SELECT unit,balance,reserved,hard,state FROM resource_accounts WHERE scope=$scope ORDER BY unit LIMIT 20
            """,("$scope","org:"+organization)).Select(r=>
                $"{r["unit"]} · saldo {r["balance"]} · reservado {r["reserved"]} · "+
                (r["state"] as string!="active"?"suspenso":r["hard"] is 1L?"limite rígido":"sem bloqueio")).ToArray() : null;
        // An organizational role alone cannot establish that another participant
        // can open the mission and review it here. No invitation or grant is issued.
        string[] reviewers=allowed.Contains(OrgOp.Submit)?humans.Where(id=>id!=human.PrincipalId &&
            new[]{"organizations.get","missions.read","agents.read","missions.review"}.All(a=>Authorized(x,a,id))).ToArray():[];
        var partialFiles=new Dictionary<string,string>();
        var unconfirmed=new List<string>();
        bool Recoverable(OrgMission m)
        {
            if(Platform.UncertainMissionEffect(x,m.Id)) { unconfirmed.Add(m.Id); return false; }
            if(RejectedDispatch(x,m,false)) return true;
            if(!Authorized(x,"artifacts.read") || ArtifactProof(x,m.Id) is not {} proof ||
                !RejectedDispatch(x,m,false,proof)) return false;
            partialFiles.Add(m.Id,proof);
            return true;
        }
        var recoverable=allowed.Contains(OrgOp.Recover) && humans.Contains(human.PrincipalId) && reviewers.Length>0
            ? data.Missions.Where(m=>m.State=="failed" && m.Person!=null && !humans.Contains(m.Person) &&
                m.Dependencies.All(id=>data.Missions.Any(d=>d.Id==id && d.State=="done")) &&
                Recoverable(m)).Select(m=>m.Id).ToArray() : [];
        var deliveries=Deliveries(x,data,humans,allowed);
        var restrictions=Restrictions(x,data,allowed,humans);
        var revision=Db.Scalar(c,tx,"SELECT version FROM organizations WHERE id=$o",("$o",organization));
        var stamp=Ids.Sha256(JsonSerializer.Serialize(new {organization,revision,data,allowed,units,teams,links,humans,profiles,editable,resources,deliveries,restrictions,reviewers,recoverable,partialFiles,unconfirmed}));
        return new(stamp,allowed,teams,links.Count>=100,
            links.Where(l=>members.ContainsKey((string)l["to_id"]!)).Select(l=>
                new OrgLink((string)l["to_id"]!,l["type"] switch {
                    "coordinates"=>"Coordenação","reviews"=>"Revisão",_=>"Apoio"})).ToArray(),
            profiles,humans,editable,resources,deliveries,restrictions,reviewers){Recoverable=recoverable,PartialFiles=partialFiles,Unconfirmed=unconfirmed.ToArray()};
    }

    private static void Check(bool valid,string reason)
    {
        if (!valid) throw new OrgConflict(reason);
    }
    private static bool Same(string a,string b)=>string.Equals(a.Trim().Normalize(),b.Trim().Normalize(),StringComparison.OrdinalIgnoreCase);

    private JsonObject Arguments(Ctx x,OrgView data,OrgControls controls,OrgChange op)
    {
        string Text(string text,int max)
        {
            Check(Creation.Printable(text,max),"Confira os campos obrigatórios e o tamanho do texto.");
            return text;
        }
        void Unique(bool duplicate)=>Check(!duplicate,"Já existe um registro igual na equipe.");
        OrgMission Editable()
        {
            Check(controls.Editable.Contains(op.Target),"Essa missão não admite alteração.");
            return data.Missions.Single(m=>m.Id==op.Target);
        }
        switch(op.Op)
        {
            case OrgOp.Revoke:
            case OrgOp.RemoveTools:
                var permission=controls.Restrictions.SingleOrDefault(r=>r.Id==op.Target && r.Op==op.Op)
                    ?? throw new UnauthorizedAccessException();
                if(op.Op==OrgOp.Revoke) return new(){["id"]=permission.Id};
                return new(){["id"]=permission.Id,["expected_version"]=permission.Version,["tools"]=new JsonArray()};
            case OrgOp.Submit:
            case OrgOp.Accept:
            case OrgOp.Return: return ReviewArguments(data,controls,op);
            case OrgOp.Rename:
                Check(!Same(op.Name,data.Name),"Informe outro nome.");
                return new(){["id"]=organization,["name"]=Text(op.Name,80),
                    ["expected_version"]=Convert.ToInt64(Db.Scalar(x.C,x.Tx,"SELECT version FROM organizations WHERE id=$o",("$o",organization)))};
            case OrgOp.CreateUnit:
                Check(controls.Units.Length<100,"Limite de equipes atingido.");
                Unique(controls.Units.Any(n=>Same(n.Name,op.Name)) || Same(data.Name,op.Name));
                return new(){["name"]=Text(op.Name,80),["parent_id"]=organization};
            case OrgOp.Team:
                var taskTeam=controls.Units.SingleOrDefault(t=>t.Id==op.Choice)??throw new UnauthorizedAccessException();
                var routed=data.Missions.SingleOrDefault(m=>m.Id==op.Target)??throw new UnauthorizedAccessException();
                Check(routed.State is not ("done" or "cancelled" or "failed") && !taskTeam.Missions.Contains(op.Target),
                    "Escolha uma nova equipe para uma missão em aberto.");
                return new(){["from_id"]=routed.Id,["to_id"]=taskTeam.Id,["type"]="mai.coordinated_by",
                    ["scope"]="org:"+organization};
            case OrgOp.Link:
                Check(!controls.LinkFull,"Limite de vínculos atingido.");
                if (!controls.Humans.Contains(op.Target) || op.Target==human.PrincipalId ||
                    op.Choice is not ("coordinates" or "reviews" or "supports")) throw new UnauthorizedAccessException();
                Unique(Db.Scalar(x.C,x.Tx,"SELECT 1 FROM relations WHERE from_id=$o AND to_id=$p AND type=$t AND (valid_until IS NULL OR valid_until>$now)",
                    ("$o",organization),("$p",op.Target),("$t",op.Choice),("$now",x.Now))!=null);
                return new(){["from_id"]=organization,["to_id"]=op.Target,["type"]=op.Choice,["scope"]="org:"+organization};
            case OrgOp.CreateAgent:
            case OrgOp.EditAgent:
                bool create=op.Op==OrgOp.CreateAgent;
                Check(!create || data.People.Length<100,"Limite de integrantes atingido.");
                Unique(data.People.Any(p=>(create || p.Id!=op.Target) && Same(p.Name,op.Name)));
                var agent=new JsonObject{["name"]=Text(op.Name,60),["instructions"]=Text(op.Detail,800),
                    ["model"]=op.Model==""?"":Text(op.Model,100)};
                if(create)
                {
                    agent["home_org_id"]=organization;
                    agent["tools"]=new JsonArray();
                    agent["activation"]=new JsonObject{["on_message"]=false,["on_mission"]=false};
                }
                else
                {
                    var profile=controls.Profiles.SingleOrDefault(a=>a.Id==op.Target) ?? throw new UnauthorizedAccessException();
                    Check(profile.Instructions!=op.Detail || profile.Model!=op.Model ||
                        data.People.Single(p=>p.Id==op.Target).Name!=op.Name,"Nenhuma alteração.");
                    if(profile.Instructions==op.Detail) agent.Remove("instructions");
                    agent["id"]=op.Target;
                    agent["expected_version"]=profile.Version;
                }
                return agent;
            case OrgOp.CancelMission:
                var cancelled=Editable();
                return new(){["id"]=cancelled.Id,["expected_version"]=cancelled.Version,["reason"]=Text(op.Detail,300)};
            case OrgOp.Replan:
                var old=Editable();
                Check(data.CanReplace(old),"Confira os vínculos da missão.");
                Unique(data.Missions.Any(m=>Same(m.Title,op.Name)));
                var retained=old.Dependencies.Where(id=>!data.Missions.Single(d=>d.Id==id).Lost()).ToList();
                if(op.Choice!="none")
                {
                    Check(data.Alternatives(old).Any(d=>d.Id==op.Choice),"Escolha uma etapa disponível.");
                    retained.Add(op.Choice);
                }
                var replacement=new JsonObject{["title"]=Text(op.Name,100),["acceptance"]=old.Acceptance,
                    ["description"]=old.Instructions,["priority"]=old.Priority,["organization_id"]=organization,
                    ["requires_evidence"]=true,["requires_human_acceptance"]=true,
                    ["depends_on"]=JsonSerializer.SerializeToNode(retained)};
                if(old.Parent!=null) replacement["parent_id"]=old.Parent;
                if(old.Person!=null) replacement["assignee_id"]=old.Person;
                if(old.Due is {Length:>0}) replacement["due_at"]=old.Due;
                return replacement;
            case OrgOp.CreateChild:
            case OrgOp.CreateMission:
            case OrgOp.EditMission:
                bool fresh=op.Op is OrgOp.CreateMission or OrgOp.CreateChild;
                Unique(data.Missions.Any(m=>(fresh || m.Id!=op.Target) && Same(m.Title,op.Name)));
                var mission=new JsonObject{["title"]=Text(op.Name,100),["acceptance"]=Text(op.Detail,300)};
                if(op.Instructions is {} instructions)
                {
                    Check(instructions=="" || Creation.Printable(instructions,800),"Confira as orientações da missão.");
                    mission["description"]=instructions;
                }
                if(op.Due is {} due)
                {
                    Check(due=="" || DateOnly.TryParseExact(due,"yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.None,out _),"Confira a data do prazo.");
                    mission["due_at"]=due;
                }
                if(op.Priority is {} priority)
                {
                    Check(priority is 0 or 50 or 100,"Confira a prioridade.");
                    mission["priority"]=priority;
                }
                if (fresh)
                {
                    if(op.Op==OrgOp.CreateChild) mission["parent_id"]=Editable().Id;
                    mission["organization_id"]=organization;
                    mission["requires_evidence"]=true;
                    mission["requires_human_acceptance"]=true;
                }
                else
                {
                    var current=Editable();
                    Check(current.Title!=op.Name || current.Acceptance!=op.Detail ||
                        (op.Priority!=null && current.Priority!=op.Priority) || (op.Due!=null && (current.Due??"")!=op.Due) ||
                        (op.Instructions!=null && current.Instructions!=op.Instructions),"Nenhuma alteração.");
                    mission["id"]=current.Id;
                    mission["expected_version"]=current.Version;
                }
                return mission;
            case OrgOp.Recover:
                if(!controls.Recoverable.Contains(op.Target) || op.Choice!="") throw new UnauthorizedAccessException();
                var failed=data.Missions.Single(m=>m.Id==op.Target);
                return new(){["id"]=failed.Id,["expected_version"]=failed.Version,["assignee_id"]=human.PrincipalId};
            case OrgOp.Assign:
                var task=Editable();
                // Profiles are local, have no provider or tools, and on_mission is explicitly off.
                if(!controls.Humans.Contains(op.Choice) && !controls.Profiles.Any(p=>p.Id==op.Choice))
                    throw new UnauthorizedAccessException();
                Check(task.Person!=op.Choice,"A pessoa já é responsável.");
                return new(){["id"]=task.Id,["expected_version"]=task.Version,["assignee_id"]=op.Choice};
            case OrgOp.Depend:
                var currentTask=Editable();
                if (!data.Missions.Any(m=>m.Id==op.Choice && m.State is not ("failed" or "cancelled")))
                    throw new UnauthorizedAccessException();
                Unique(currentTask.Dependencies.Contains(op.Choice));
                return new(){["id"]=currentTask.Id,["depends_on"]=op.Choice};
            default: throw new UnauthorizedAccessException();
        }
    }

    // The two handlers of a transfer share the surrounding transaction and receipt.
    private string ChangeRoster(Ctx x,OrgView data,OrgControls controls,OrgChange change,string digest)
    {
        string Run(string action,OrgUnit unit,JsonObject args)
        {
            var def=domain.Commands[action];
            JsonSchema.Validate(def.Schema,args,"args");
            if(def.Mode!=Mode.Mutate || def.Auth!=Auth.Grant || def.Target?.Invoke(x.C,x.Tx,args)!=unit.Id ||
               !Authorized(x,action) || Authz.Require(x.C,x.Tx,domain.Clock,human,action,unit.Id) is not {RequiresApproval:false})
                throw new UnauthorizedAccessException();
            var result=def.Handler(x,args);
            string id;
            if(action=="memberships.remove")
            {
                if(result?["removed"]?.ToString()!="1") throw new OrgConflict("O vínculo mudou.");
                id=change.Target;
                x.Event("mai.membership.removed",id,unit.Id,new JsonObject{["receipt"]=digest});
            }
            else
            {
                id=result?["id"]?.ToString()??throw new InvalidDataException();
                Check(Db.Scalar(x.C,x.Tx,"SELECT 1 FROM memberships WHERE id=$id",("$id",id))!=null,
                    "Já existe um vínculo. Confira a equipe.");
            }
            Journal.Audit(x.C,x.Tx,domain.Clock,human,action,unit.Id,
                new JsonObject{["receipt"]=digest,["target"]=id},"ok");
            return id;
        }
        string person=change.Target;
        string role=change.Name==""?"member":change.Name;
        if(change.Op==OrgOp.Join)
        {
            Check(Creation.Printable(role,100),"Informe uma função com até 100 caracteres.");
            if(Same(role,"Integrante") || Same(role,"member")) role="member";
        }
        if(change.Op!=OrgOp.Join)
        {
            var source=controls.Units.Single(u=>u.Seats.Any(s=>s.Id==change.Target));
            var seat=source.Seats.Single(s=>s.Id==change.Target);
            person=seat.Person;
            role=seat.Role;
            Check(seat.Until==null,"Vínculos temporários mantêm o prazo original.");
            Run("memberships.remove",source,new JsonObject{["id"]=change.Target});
            if(change.Op==OrgOp.Leave) return change.Target;
        }
        var destination=controls.Units.Single(u=>u.Id==change.Choice);
        Check(data.People.Any(p=>p.Id==person) && !destination.ContainsRole(person,role),
            "Essa função já existe nesta subequipe.");
        return Run("memberships.add",destination,new JsonObject{["principal_id"]=person,["organization_id"]=destination.Id,["role"]=role});
    }

    public Task<OrgReceipt> ApplyAsync(MessagesBinding binding,string chat,OrgChange change,CancellationToken ct)=>Task.Run(()=>
    {
        if(change.Key==Guid.Empty || !Supports(binding,chat)) throw new UnauthorizedAccessException();
        var command=Command(change.Op);
        var key="mai-org:"+Ids.Sha256(JsonSerializer.Serialize(new {binding,chat,organization,change.Key}));
        var digest=Ids.Sha256(JsonSerializer.Serialize(new {binding,chat,organization,change}));
        bool changed=false;
        // The generic Execute path returns a receipt before checking a grant.
        // Instead put authorization, the registered handler, outbox, audit and
        // receipt inside the same immediate domain transaction as the roster.
        var saved=domain.Db.Write((c,tx)=>{
            var x=new Ctx(domain,human,c,tx);
            var data=Snapshot(c,tx,binding,chat,ct);
            var controls=data.Controls;
            if(controls==null || !controls.Allowed.Contains(change.Op)) throw new UnauthorizedAccessException();
            var prior=Db.Row(c,tx,"SELECT principal_id,command,result FROM idempotency WHERE key=$k",("$k",key));
            if(prior!=null)
            {
                var receipt=JsonSerializer.Deserialize<OrgReceipt>((string)prior["result"]!);
                Check(prior["principal_id"] as string==human.PrincipalId && prior["command"] as string==command &&
                    receipt?.Digest==digest,"A confirmação pertence a outra alteração.");
                return receipt!;
            }
            Check(change.Revision==controls.Revision,"A equipe mudou. Reabra para conferir.");
            string id;
            if(change.Op is OrgOp.PlanResource or OrgOp.RemoveResource)
                id=PlanResource(x,data,controls,change,digest);
            else if(change.Op is OrgOp.Join or OrgOp.Leave or OrgOp.Transfer)
                id=ChangeRoster(x,data,controls,change,digest);
            else
            {
                var args=Arguments(x,data,controls,change);
                var def=domain.Commands[command];
                JsonSchema.Validate(def.Schema,args,"args");
                bool targetOk=change.Op switch {
                    OrgOp.Submit=>def.Auth==Auth.Self && def.Target==null &&
                        data.Missions.Any(m=>m.Id==change.Target && m.Person==human.PrincipalId),
                    OrgOp.Revoke=>def.Auth==Auth.Self && def.Target==null && Authorized(x,"grants.list"),
                    _=>def.Auth==Auth.Grant && def.Target?.Invoke(c,tx,args)==organization
                };
                if (def.Mode!=Mode.Mutate || !targetOk || !Authorized(x,command)) throw new UnauthorizedAccessException();
                Authz.Require(c,tx,domain.Clock,human,command,organization);
                ct.ThrowIfCancellationRequested();
                JsonNode? result;
                if(change.Op==OrgOp.EditAgent && args.ContainsKey("instructions"))
                    PreserveInitial(x,controls.Profiles.Single(p=>p.Id==change.Target));
                try { result=def.Handler(x,args); }
                catch(DomainException e) when(e.Code=="dependency_cycle")
                { throw new OrgConflict("Essa dependência criaria um ciclo."); }
                id=change.Op==OrgOp.Revoke && result?["revoked"]?.GetValue<bool>()==true ?
                    change.Target : result?["id"]?.GetValue<string>() ?? throw new InvalidDataException();
                long LastTransition(string type)=>Convert.ToInt64(Db.Scalar(c,tx,"""
                    SELECT seq FROM events WHERE organization_id=$org AND subject_id=$id AND actor_id=$actor AND type=$type
                    ORDER BY seq DESC LIMIT 1
                    """,("$org",organization),("$id",id),("$actor",human.PrincipalId),("$type",type))
                    ??throw new InvalidDataException());
                if(change.Op==OrgOp.Recover)
                {
                    if(result?["state"]?.ToString()!="ready" || result["assignee_id"]?.ToString()!=human.PrincipalId)
                        throw new OrgConflict("A missão mudou. Confira o responsável.");
                    x.Event("mai.mission.recovered",id,organization,new JsonObject {
                        ["transition"]=LastTransition("mission.assigned"),["room"]=room,
                        ["artifacts"]=controls.PartialFiles.GetValueOrDefault(id) });
                }
                if(change.Op==OrgOp.Depend)
                {
                    // The native command records a state transition only if readiness changes.
                    var before=data.Missions.Single(m=>m.Id==id);
                    x.Event("mai.mission.dependency",id,organization,new JsonObject{
                        ["dependency"]=change.Choice,["transition"]=before.State!=result?["state"]?.ToString() &&
                            result?["state"]?.ToString()=="waiting_dependency"?LastTransition("mission.waiting_dependency"):null});
                }
                if(change.Op==OrgOp.EditMission)
                {
                    var before=data.Missions.Single(m=>m.Id==id);
                    var fields=new JsonArray();
                    if(change.Name!=before.Title) fields.Add("Objetivo");
                    if(change.Detail!=before.Acceptance) fields.Add("Critério");
                    if(change.Priority!=null) fields.Add("Prioridade");
                    if(change.Due!=null) fields.Add("Prazo");
                    if(change.Instructions!=null) fields.Add("Orientações");
                    x.Event("mai.mission.fields",id,organization,new JsonObject{
                        ["transition"]=LastTransition("mission.updated"),["fields"]=fields});
                }
                if(change.Op==OrgOp.Replan)
                {
                    void ApplyRelated(string action,JsonObject parameters)
                    {
                        var related=domain.Commands[action];
                        JsonSchema.Validate(related.Schema,parameters,"args");
                        if(!Authorized(x,action) || related.Mode!=Mode.Mutate || related.Auth!=Auth.Grant ||
                            related.Target?.Invoke(c,tx,parameters)!=organization) throw new UnauthorizedAccessException();
                        Authz.Require(c,tx,domain.Clock,human,action,organization);
                        var effect=related.Handler(x,parameters);
                        Journal.Audit(c,tx,domain.Clock,human,action,organization,
                            new JsonObject{["receipt"]=digest,["target"]=effect!["id"]!.ToString()},"ok");
                    }
                    var old=data.Missions.Single(m=>m.Id==change.Target);
                    if(controls.Units.FirstOrDefault(t=>t.Missions.Contains(old.Id)) is {} team)
                        ApplyRelated("relations.create",new(){["from_id"]=id,["to_id"]=team.Id,
                            ["type"]="mai.coordinated_by",["scope"]="org:"+organization});
                    ApplyRelated("missions.cancel",new(){["id"]=old.Id,["expected_version"]=old.Version,
                        ["reason"]="Plano substituído por "+change.Name});
                    x.Event("mai.mission.replanned",id,organization,new JsonObject{["original"]=old.Id});
                }
                if(change.Op==OrgOp.Submit)
                {
                    var mission=data.Missions.Single(m=>m.Id==id);
                    if (result?["state"]?.ToString()!="review") throw new InvalidDataException();
                    StoreCaptures(x,id,change);
                    x.Event("mai.mission.submitted",id,organization,new JsonObject{
                        ["transition"]=LastTransition("mission.review"),["format"]="items-v1",["proof"]=Proof(mission,args["result"]!.ToString(),args["evidence"]!.ToJsonString()),["revision"]=result["version"]!.GetValue<long>()});
                }
                if(change.Op is OrgOp.Accept or OrgOp.Return)
                {
                    string state=change.Op==OrgOp.Accept?"done":"in_progress";
                    var submission=Db.Row(c,tx,"""
                        SELECT seq,json_extract(payload,'$.proof') AS proof FROM events
                        WHERE type='mai.mission.submitted' AND subject_id=$id AND organization_id=$org
                        ORDER BY seq DESC LIMIT 1
                        """,("$id",id),("$org",organization)) ?? throw new InvalidDataException();
                    var transition=Db.Scalar(c,tx,"""
                        SELECT seq FROM events WHERE subject_id=$id AND organization_id=$org AND type=$type
                        AND actor_id=$actor AND seq>$submission ORDER BY seq DESC LIMIT 1
                        """,("$id",id),("$org",organization),("$type","mission."+state),
                        ("$actor",human.PrincipalId),("$submission",submission["seq"])) ?? throw new InvalidDataException();
                    x.Event("mai.mission.reviewed",id,organization,new JsonObject{
                        ["picks"]=JsonSerializer.SerializeToNode(change.Picks),
                        ["submission"]=(long)submission["seq"]!,["proof"]=(string)submission["proof"]!,
                        ["transition"]=(long)transition,["revision"]=result!["version"]!.GetValue<long>(),
                        ["feedback"]=DecisionProof(args["feedback"]?.ToString()??"",change.Picks)});
                }
                Journal.Audit(c,tx,domain.Clock,human,command,organization,
                    new JsonObject{["receipt"]=digest,["target"]=id},"ok");
            }
            var receiptData=new OrgReceipt(id,digest);
            Db.Exec(c,tx,"INSERT INTO idempotency(key,principal_id,command,result,at) VALUES($k,$p,$a,$r,$n)",
                ("$k",key),("$p",human.PrincipalId),("$a",command),("$r",JsonSerializer.Serialize(receiptData)),("$n",x.Now));
            ct.ThrowIfCancellationRequested();
            if(!live() || !Authorized(x,command)) throw new UnauthorizedAccessException();
            changed=true;
            return receiptData;
        });
        if(changed) domain.NotifyEvents();
        return saved;
    },ct);
}

internal sealed partial class LocalOrganization : IInstructionHistory
{
    // The native update command writes the new text to knowledge, but creation
    // does not. Retain the initial text in this same transaction before replacing it.
    private static void PreserveInitial(Ctx x,OrgProfile profile)
    {
        if(profile.Revision!=1) return;
        Db.Exec(x.C,x.Tx,"CREATE TABLE IF NOT EXISTS mai_initial_instructions(agent TEXT PRIMARY KEY, content TEXT NOT NULL)");
        Db.Exec(x.C,x.Tx,"INSERT INTO mai_initial_instructions(agent,content) VALUES($a,$text)",
            ("$a",profile.Id),("$text",profile.Instructions));
    }

    public Task<InstructionRevision[]> InstructionsAsync(MessagesBinding binding,string chat,OrgProfile profile,CancellationToken ct)=>
        Task.Run(()=>domain.Db.Read(c=>{
            using var tx=c.BeginTransaction(deferred:true);
            var data=Snapshot(c,tx,binding,chat,ct);
            if(data.Controls?.Profiles.Contains(profile)!=true) throw new UnauthorizedAccessException();
            var prior=new List<InstructionRevision>();
            if(Db.Scalar(c,tx,"SELECT 1 FROM sqlite_master WHERE type='table' AND name='mai_initial_instructions'")!=null &&
                Db.Scalar(c,tx,"SELECT content FROM mai_initial_instructions WHERE agent=$a",("$a",profile.Id)) is string first)
                prior.Add(new(1,first));
            // Knowledge versions count writes, while profile revisions count changes.
            // Only map a continuous series ending in the current instruction text.
            var rows=Db.Rows(c,tx,"""
                SELECT version,content FROM knowledge WHERE key=$key AND scope=$scope
                  AND source='agents.update' AND kind='instructions' ORDER BY version
                """,("$key","instructions:"+profile.Id),("$scope","agent:"+profile.Id));
            if(rows.Count>0 && rows.Select((row,i)=>(long)row["version"]! == i+1).All(x=>x))
            {
                var texts=new List<string>();
                foreach(var row in rows)
                {
                    ct.ThrowIfCancellationRequested();
                    var text=(string)row["content"]!;
                    if(text!=(texts.Count>0?texts[^1]:prior.FirstOrDefault()?.Text)) texts.Add(text);
                }
                if(texts.Count==profile.Revision-1 && texts.LastOrDefault()==profile.Instructions)
                    prior.AddRange(texts.SkipLast(1).Select((text,i)=>new InstructionRevision(i+2,text)));
            }
            prior.Reverse();
            return prior.ToArray();
        }),ct);
}
