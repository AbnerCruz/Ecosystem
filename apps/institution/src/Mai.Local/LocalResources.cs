using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Institution.Core;
using Institution.Core.Application;
using Institution.Core.Execution;
using Institution.Core.Storage;
using Mai.Client;
using Microsoft.Data.Sqlite;

namespace Mai.Local;

internal sealed partial class LocalOrganization : IMissionResources
{
    // A plan is a mission annotation. Its own journal is the source of truth.
    // Do not reserve funds, dispatch work or invalidate an unrelated delivery draft.
    private ResourcePlan[] ReadPlans(SqliteConnection c,SqliteTransaction tx)=>Db.Rows(c,tx,"""
        WITH changes AS (
            SELECT e.seq,e.type,json_extract(e.payload,'$.plan') AS plan,
              row_number() OVER (PARTITION BY e.subject_id,json_extract(e.payload,'$.plan.Id') ORDER BY e.seq DESC) AS n
            FROM events e JOIN missions m ON m.id=e.subject_id AND m.organization_id=e.organization_id
            WHERE e.organization_id=$o AND e.type IN
                ('mai.mission.resource.added','mai.mission.resource.changed','mai.mission.resource.removed')
        )
        SELECT plan FROM changes WHERE n=1 AND type!='mai.mission.resource.removed' ORDER BY seq
        """,("$o",organization)).Select(r=>JsonSerializer.Deserialize<ResourcePlan>((string)r["plan"]!)!).ToArray();

    private string PlanResource(Ctx x,OrgView data,OrgControls controls,OrgChange change,string digest)
    {
        var plan=change.Plan??throw new OrgConflict("Informe o recurso.");
        Check(plan.Mission==change.Target && controls.Editable.Contains(plan.Mission),"Esta missão não admite alterações.");
        Authz.Require(x.C,x.Tx,domain.Clock,human,"missions.update",organization);
        var previous=data.Plans!.SingleOrDefault(p=>p.Mission==plan.Mission && p.Id==plan.Id);
        bool remove=change.Op==OrgOp.RemoveResource;
        if(remove) Check(previous!=null && previous==plan,"Confira o recurso antes de retirar.");
        else
        {
            Check(Creation.Printable(plan.Type,60) && Creation.Printable(plan.Unit,20) && Creation.Printable(plan.Purpose,200),
                "Informe o recurso, a unidade e o uso previsto.");
            Check(plan.Quantity>0 && decimal.Round(plan.Quantity,6)==plan.Quantity,"Confira a quantidade.");
            Check(controls.Humans.Contains(plan.Owner),"Escolha uma pessoa da equipe.");
            Check(DateOnly.TryParseExact(plan.Due,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out _),"Confira o prazo.");
            if(plan.Id=="") plan=plan with {Id=change.Key.ToString("N")};
            else Check(previous!=null && previous!=plan,"Nenhuma alteração.");
        }
        string action="mai.mission.resource."+(remove?"removed":previous==null?"added":"changed");
        x.Event(action,plan.Mission,organization,new JsonObject{["plan"]=JsonSerializer.SerializeToNode(plan)});
        Journal.Audit(x.C,x.Tx,domain.Clock,human,action,organization,
            new JsonObject{["target"]=plan.Mission,["receipt"]=digest},"ok");
        return plan.Mission;
    }

    public Task<OrgView> ReadResourcesAsync(MessagesBinding binding,string chat,string mission,CancellationToken ct)=>
        Task.Run(()=>domain.Db.Read(c=>{
            using var tx=c.BeginTransaction(deferred:true);
            var data=Snapshot(c,tx,binding,chat,ct);
            if(!data.Missions.Any(m=>m.Id==mission)) throw new UnauthorizedAccessException();
            var x=new Ctx(domain,human,c,tx);
            if(!Authorized(x,"executions.read")) return data;
            // One entry per posting in this organization. An agent and its ancestors
            // may also have accounts for the same usage. Never add them together.
            bool usage=Authorized(x,"resources.usage");
            var entries=usage?Db.Rows(c,tx,"""
                SELECT u.execution_id,u.at,u.unit,u.amount,u.kind FROM usage_entries u
                JOIN executions e ON e.id=u.execution_id JOIN agents a ON a.id=e.agent_id
                LEFT JOIN resource_accounts r ON r.id=u.account_id
                WHERE e.mission_id=$m AND a.home_org_id=$o AND (r.scope=$scope OR u.account_id IS NULL)
                  AND u.kind IN ('consumption','consumption_unknown') ORDER BY u.at DESC,u.id
                """,("$m",mission),("$o",organization),("$scope","org:"+organization))
                .ToLookup(r=>(string)r["execution_id"]!,r=>new UsageLine((string)r["at"]!,(string)r["unit"]!,
                    ((string)r["amount"]!).TrimStart('-').Replace('.',','),r["kind"] is "consumption_unknown")):null;
            var runs=Db.Rows(c,tx,"""
                SELECT e.id,e.state,e.updated_at FROM executions e JOIN agents a ON a.id=e.agent_id
                WHERE e.mission_id=$m AND a.home_org_id=$o ORDER BY e.updated_at DESC,e.id
                """,("$m",mission),("$o",organization)).Select(r=>new MissionRun((string)r["state"]!,
                    (string)r["updated_at"]!,entries?[(string)r["id"]!].ToArray())).ToArray();
            ct.ThrowIfCancellationRequested();
            return data with {Runs=runs};
        }),ct);
}
