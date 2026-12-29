using System.Text.Json.Nodes;
using Institution.Core.Storage;
using Mai.Client;

internal sealed partial class Fixture
{
    private string mine="",theirs="";
    internal void ReviewerReady()=>db.Execute(owner,"grants.create",new(){["subject_id"]=peer.PrincipalId,["action"]="missions.review",["scope"]="org:"+boardOrg});
    internal void DeliveryCase(bool reviewer=true)
    {
        AuthorizeBoard();
        ManagementGrant("missions.review");
        ManagementGrant("missions.submit");
        foreach(var action in new[]{"organizations.get","missions.read","agents.read","missions.submit","missions.review"})
            if(reviewer || action!="missions.review") db.Execute(owner,"grants.create",new(){["subject_id"]=peer.PrincipalId,["action"]=action,["scope"]="org:"+boardOrg});
        string Mission(string name,string person,int priority,string? dep=null)=>db.Execute(owner,"missions.create",new(){
            ["title"]=name,["acceptance"]="Cada foto tem título e autoria.",["organization_id"]=boardOrg,
            ["assignee_id"]=person,["requires_evidence"]=true,["requires_human_acceptance"]=true,["priority"]=priority,
            ["depends_on"]=dep==null?new JsonArray():new JsonArray(dep)})!["id"]!.ToString();
        mine=Mission("Preparar catálogo",me.PrincipalId,60);
        theirs=Mission("Revisar catálogo",peer.PrincipalId,50,mine);
    }
    internal void AddReviewSteps()
    {
        void Follow(string title,JsonArray dependencies)=>db.Execute(owner,"missions.create",new(){
            ["title"]=title,["organization_id"]=boardOrg,["assignee_id"]=me.PrincipalId,
            ["requires_evidence"]=true,["requires_human_acceptance"]=true,["depends_on"]=dependencies});
        Follow("Publicar catálogo",new JsonArray(theirs));
        Follow("Montar exposição",new JsonArray(theirs,firstMission));
    }
    internal async Task Respond(OrgOp op,string target="",string title="",string detail="",bool denied=false,bool self=false,OrgVariant[]? items=null,OrgPick[]? picks=null)
    {
        var actor=self?me:peer;
        var binding=Bound(actor,self?"fixture":"peer");
        var writer=new Mai.Local.LocalOrganization(db,actor,binding,orgRoom,boardOrg,()=>!Revoked);
        var state=await writer.ReadAsync(binding,orgRoom,default);
        var id=target switch { "child"=>state.Missions.Single(m=>m.Parent==mine && m.State=="review").Id,"assigned"=>theirs,"photos"=>firstMission,_=>mine };
        var delivery=state.Controls!.Deliveries.FirstOrDefault(d=>d.Mission==id);
        if(op==OrgOp.Accept && picks==null && delivery!=null)
            picks=delivery.Latest.Select(v=>new OrgPick(v.Item,v.Round,"")).ToArray();
        var request=new OrgChange(Guid.NewGuid(),state.Controls!.Revision,op,id,title,detail,Items:items,Picks:picks);
        try
        {
            await writer.ApplyAsync(binding,orgRoom,request,default);
            Check(!denied,"effect should be blocked");
        }
        catch(UnauthorizedAccessException) when(denied) {}
    }

    internal async Task CheckExternalDecision()
    {
        db.Execute(owner,"missions.review",new(){["id"]=firstMission,["decision"]="reject",["feedback"]="Outside Mai"});
        var binding=Bound(peer,"peer");
        var writer=new Mai.Local.LocalOrganization(db,peer,binding,orgRoom,boardOrg,()=>true);
        var controls=(await writer.ReadAsync(binding,orgRoom,default)).Controls!;
        Check(!controls.Deliveries.Any(d=>d.Mission==firstMission),"do not attach unbound feedback");
        var a=db.Db.Read(c=>(string)Db.Scalar(c,null,"SELECT id FROM agents WHERE home_org_id=$o",("$o",boardOrg))!);
        db.Execute(owner,"triggers.create",new(){["agent_id"]=a,["kind"]="event",["spec"]="mission.*",["prompt"]="No dispatch"});
        Check((await writer.ReadAsync(binding,orgRoom,default)).Controls==null,"event trigger blocks management");
        try
        {
            await writer.ApplyAsync(binding,orgRoom,new(Guid.NewGuid(),controls.Revision,OrgOp.Submit,firstMission,"Another","Changed"),default);
            throw new Exception("old revision could still dispatch");
        }
        catch(UnauthorizedAccessException) {}
        Check(Queued==0,"no triggered work");
    }

    internal void CheckDeliveries()
    {
        db.Db.Read(c=>{
            Check(Db.Scalar(c,null,"SELECT COUNT(*) FROM missions WHERE id IN ($a,$b) AND state='done'",
                ("$a",mine),("$b",theirs)) is 2L,"closed chain");
            Check(Db.Scalar(c,null,"SELECT COUNT(*) FROM events WHERE type='mai.mission.submitted' AND organization_id=$o",("$o",boardOrg)) is 4L,
                "four authored submissions");
            return 0;
        });
        Check(Queued==0 && Changes==4,"no AI, four effects for this reviewer");
    }
}
