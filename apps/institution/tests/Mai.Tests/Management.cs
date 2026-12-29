using Institution.Core.Storage;
using Mai.Client;

internal sealed partial class Fixture
{
    private string orgRoom="";
    private string ManagementGrant(string action,bool approval=false)=>db.Execute(owner,"grants.create",new(){
        ["subject_id"]=me.PrincipalId,["action"]=action,["scope"]="org:"+boardOrg,
        ["requires_approval"]=approval})!["id"]!.ToString();
    internal void RosterCase()
    {
        Manage();
        ManagementGrant("memberships.add");
        ManagementGrant("memberships.remove");
    }
    internal void ArchiveCase()
    {
        ImpactCase();
        string Create(string title,int priority=0)=>db.Execute(owner,"missions.create",new(){
            ["organization_id"]=boardOrg,["title"]=title,["priority"]=priority,
            ["acceptance"]="Créditos conferidos."})!["id"]!.ToString();
        var first=Create("Exposição de inverno");
        var follow=Create("Rever fotos de inverno");
        db.Execute(owner,"missions.add_dependency",new(){["id"]=follow,["depends_on"]=first});
        db.Execute(owner,"missions.cancel",new(){["id"]=first,["reason"]="Galeria em reforma."});
        for(int i=1;i<=20;i++)
            db.Execute(owner,"missions.cancel",new(){["id"]=Create($"Ensaio anterior {i:00}"),["reason"]="Acervo encerrado."});
        for(int i=1;i<=100;i++) Create($"Conferir lote {i:000}",100-i);
    }
    internal void SwitchCase()
    {
        DeliveryCase(reviewer:false);
        ManagementGrant("missions.create");
        ManagementGrant("missions.update");
    }
    internal void EnableUsageRead()
    {
        ManagementGrant("executions.read");
        ManagementGrant("resources.usage");
    }
    internal bool NoSpending=>db.Db.Read(c=>Db.Scalar(c,null,
        "SELECT (SELECT COUNT(*) FROM usage_entries)+(SELECT COUNT(*) FROM reservations)+(SELECT COUNT(*) FROM resource_accounts)") is 0L);
    internal void ImpactCase()
    {
        TeamCase();
        AddReviewSteps();
        ManagementGrant("missions.cancel");
        ManagementGrant("missions.add_dependency");
        ManagementGrant("missions.update");
    }
    internal void TeamCase()
    {
        DeliveryCase();
        foreach(var action in new[]{"organizations.create","relations.create","missions.assign","missions.create","agents.update"})
            ManagementGrant(action);
    }
    internal void EnableSubmission()=>ManagementGrant("missions.submit");
    internal string Manage()
    {
        AuthorizeBoard();
        foreach(var action in new[]{"organizations.create","organizations.update","agents.create","agents.update",
            "missions.create","missions.assign","missions.add_dependency","relations.create","resources.list"})
            ManagementGrant(action);
        return ManagementGrant("missions.update");
    }

    internal void RemoveGrant(string grant)=>db.Execute(owner,"grants.revoke",new(){["id"]=grant});
    internal int Changes=>db.Db.Read(c=>Convert.ToInt32(Db.Scalar(c,null,"""
        SELECT COUNT(*) FROM audit WHERE actor_id=$id AND outcome='ok' AND scope=$o AND json_valid(params)
          AND length(json_extract(params,'$.receipt'))=64
        """,("$id",me.PrincipalId),("$o",boardOrg))));
    internal void CheckManagement()
    {
        db.Db.Read(c=>{
            Check(Db.Scalar(c,null,"""
                SELECT 1 FROM agents WHERE home_org_id=$o AND instructions='Conferir as datas.' AND model='local-v2'
                  AND instructions_version=2 AND provider_id IS NULL AND tools='[]'
                  AND json_extract(activation,'$.on_message')=0 AND json_extract(activation,'$.on_mission')=0
                  AND NOT EXISTS(SELECT 1 FROM grants g WHERE g.subject_id=agents.id)
                """,("$o",boardOrg))!=null,"versioned agent, no automatic action");
            Check(Db.Scalar(c,null,"""
                SELECT 1 FROM missions WHERE organization_id=$o AND title='Montar mural'
                AND requires_human_acceptance=1 AND requires_evidence=1 AND state='waiting_dependency'
                AND assignee_id=$p
                """,("$o",boardOrg),("$p",peer.PrincipalId))!=null,"stored dependency and assignee");
            return 0;
        });
        Check(Changes==9 && Keys.Count==0 && Queued==0,"nine audited local writes only");
    }

    internal async Task Guards()
    {
        AuthorizeBoard();
        var writer=(IOrganizationActions)Board!;
        var binding=Bound(me,"fixture");
        Task<OrgView> Read()=>writer.ReadAsync(binding,orgRoom,default);
        Task<OrgReceipt> Write(OrgChange op)=>writer.ApplyAsync(binding,orgRoom,op,default);
        async Task Denied(OrgChange op)
        {
            var count=Changes;
            try { await Write(op); throw new Exception("Accepted "+op.Op); }
            catch(Exception e) when(e is UnauthorizedAccessException or OrgConflict) {}
            Check(count==Changes,"rollback");
        }
        var request=new OrgChange(Guid.NewGuid(),"",OrgOp.CreateMission,Name:"Preparar espaço",Detail:"Sala limpa.");
        await Denied(request);
        ManagementGrant("organizations.update",true);
        ManagementGrant("agents.*");
        db.Execute(owner,"grants.create",new(){["subject_id"]=peer.PrincipalId,["action"]="relations.create",
            ["scope"]="org:"+boardOrg,["delegable"]=true,["limits"]=new System.Text.Json.Nodes.JsonObject{["max"]=1}});
        db.Execute(peer,"grants.create",new(){["subject_id"]=me.PrincipalId,["action"]="relations.create",
            ["scope"]="org:"+boardOrg});
        db.Execute(owner,"missions.create",new(){["organization_id"]=boardOrg,["title"]="Reservada",["assignee_id"]=owner.PrincipalId});
        var hidden=(await Read()).Missions.Single(m=>m.Title=="Reservada");
        Check(hidden.Person==null && hidden.HiddenAssignee,"no external principal ID");
        var grant=ManagementGrant("missions.create");
        var initial=(await Read()).Controls!;
        Check(initial.Allowed.SequenceEqual(new[]{OrgOp.CreateMission}),"exact grants only, no approvals");
        request=request with { Revision=initial.Revision };
        var both=await Task.WhenAll(Write(request),Write(request));
        Check(both[0]==both[1] && Changes==1,"replay once");
        await Denied(request with {Name="Outro espaço"});
        await Denied(request with {Key=Guid.NewGuid(),Name="Conflito"});
        await Denied(request with {Key=Guid.NewGuid(),Revision=(await Read()).Controls!.Revision});
        RemoveGrant(grant);
        await Denied(request);
        ManagementGrant("missions.add_dependency");
        ManagementGrant("missions.assign");
        var view=await Read();
        var snap=view.Controls!.Revision;
        var agent=view.People.Single(m=>m.Name=="Revisora");
        await Denied(new(Guid.NewGuid(),snap,OrgOp.Assign,firstMission,Choice:agent.Id));
        await Denied(new(Guid.NewGuid(),snap,OrgOp.Assign,firstMission,Choice:owner.PrincipalId));
        await Denied(new(Guid.NewGuid(),snap,OrgOp.Depend,firstMission,Choice:view.Missions.Single(m=>m.Title=="Revisar legendas").Id));
        await Denied(new(Guid.NewGuid(),snap,OrgOp.Depend,firstMission,Choice:"other"));
        await Denied(new(Guid.NewGuid(),snap,(OrgOp)100,firstMission));
        await Denied(new(Guid.NewGuid(),snap,OrgOp.Assign,hidden.Id,Choice:peer.PrincipalId));
        var pending=new OrgChange(Guid.NewGuid(),snap,OrgOp.Depend,firstMission,Choice:both[0].Id);
        await Write(pending);
        var updated=await Read();
        Check(updated.Missions.Single(m=>m.Id==firstMission).Dependencies.Contains(both[0].Id),"dependency stored");
        ExpireMembership(true);
        await Denied(pending);
        ExpireMembership(false);
        ManagementGrant("relations.create");
        for (int i=0;i<100;i++)
            db.Execute(owner,"relations.create",new(){["from_id"]=boardOrg,["to_id"]="hidden-"+i,["type"]="reviews",["scope"]="org:"+boardOrg});
        var capped=(await Read()).Controls!;
        Check(capped.LinkFull && capped.Links.Length==0,"count but never expose hidden links");
        await Denied(new(Guid.NewGuid(),capped.Revision,OrgOp.Link,peer.PrincipalId,Choice:"supports"));
        Check(Changes==2 && Queued==0,"only expected changes");
    }
}
