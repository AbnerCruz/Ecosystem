using System.Text.Json.Nodes;
using Institution.Core.Storage;
using Mai.Client;

internal sealed partial class Fixture
{
    private string issued="",someoneElses="",profile="";
    private string toolsListGrant="";
    private string retainedToolAgent="",externalToolAgent="";
    internal void ToolProfiles()
    {
        PrepareBoard();
        AuthorizeBoard();
        toolsListGrant=ManagementGrant("tools.list");
        ManagementGrant("agents.update");
        string Agent(string name,string org)=>db.Execute(owner,"agents.create",new(){["name"]=name,["home_org_id"]=org,
            ["instructions"]="Preservar.",["tools"]=new JsonArray("missions.get","organizations.get"),
            ["activation"]=new JsonObject{["on_message"]=false,["on_mission"]=false}})!["id"]!.ToString();
        profile=Agent("Pesquisa",boardOrg);
        retainedToolAgent=Agent("Arquivo",boardOrg);
        externalToolAgent=Agent("Equipe externa",db.Execute(owner,"organizations.create",new(){["name"]="Outra oficina"})!["id"]!.ToString());
    }
    internal void WithdrawTools()=>RemoveGrant(toolsListGrant);
    internal void VerifyToolProfiles()
    {
        db.Db.Read(c=>{
            Check(Db.Scalar(c,null,"SELECT 1 FROM agents WHERE id=$id AND tools='[]' AND instructions='Preservar.' AND instructions_version=1",("$id",profile))!=null,"confirmed removal only");
            Check(Db.Scalar(c,null,"SELECT COUNT(*) FROM agents WHERE json_array_length(tools)=2 AND (id=$id OR id=$other)",("$id",retainedToolAgent),("$other",externalToolAgent)) is 2L,"other profiles unchanged");
            return 0;
        });
        Check(Queued==0 && Changes==1,"one reduction and no job");
    }
    internal async Task CheckRestrictedRetry()
    {
        var adapter=(IOrganizationActions)Board!;
        var binding=Bound(me,"fixture");
        var old=(await adapter.ReadAsync(binding,orgRoom,default)).Controls!;
        Check(old.Allowed.Contains(OrgOp.RemoveTools),"authorized before withdrawal");
        RemoveGrant(toolsListGrant);
        var next=(await adapter.ReadAsync(binding,orgRoom,default)).Controls!;
        Check(!next.Allowed.Contains(OrgOp.RemoveTools),"action unavailable before receipt lookup");
        try
        {
            await adapter.ApplyAsync(binding,orgRoom,new(Guid.NewGuid(),old.Revision,OrgOp.RemoveTools,profile),default);
            throw new Exception("stale read authority");
        }
        catch(UnauthorizedAccessException) {}
    }
    internal async Task RestrictionCase()
    {
        AuthorizeBoard();
        toolsListGrant=ManagementGrant("tools.list");
        foreach(var action in new[]{"resources.list","agents.update","grants.list","grants.revoke"})
            ManagementGrant(action);
        JsonObject Scope(string person,string action)=>new(){["subject_id"]=person,["action"]=action,["scope"]="org:"+boardOrg};
        var delegable=Scope(me.PrincipalId,"missions.read");
        delegable["delegable"]=true;
        db.Execute(owner,"grants.create",delegable);
        issued=db.Execute(me,"grants.create",Scope(peer.PrincipalId,"missions.read"))!["id"]!.ToString();
        someoneElses=db.Execute(owner,"grants.create",Scope(peer.PrincipalId,"agents.read"))!["id"]!.ToString();
        profile=db.Execute(owner,"agents.create",new(){["name"]="Pesquisa",["home_org_id"]=boardOrg,
            ["instructions"]="Preservar.",["tools"]=new JsonArray("missions.get","organizations.get"),
            ["activation"]=new JsonObject{["on_message"]=false,["on_mission"]=false}})!["id"]!.ToString();
        db.Execute(owner,"resources.create_account",new(){["scope"]="org:"+boardOrg,["unit"]="tokens",["amount"]="0",["hard"]=true});
        db.Execute(owner,"resources.create_account",new(){["scope"]="instance",["unit"]="USD",["amount"]="0",["hard"]=true});
        var adapter=(IOrganizationActions)Board!;
        var binding=Bound(me,"fixture");
        var data=await adapter.ReadAsync(binding,orgRoom,default);
        Check(data.Controls!.Restrictions.Length==2,"only narrow restrictions");
        try
        {
            await adapter.ApplyAsync(binding,orgRoom,new(Guid.NewGuid(),data.Controls.Revision,OrgOp.Revoke,someoneElses),default);
            throw new Exception("accepted another grantor");
        }
        catch(UnauthorizedAccessException) {}
    }

    internal void CheckRestrictions()
    {
        db.Db.Read(c=>{
            Check(Db.Scalar(c,null,"SELECT 1 FROM grants WHERE id=$id AND revoked_at IS NOT NULL",("$id",issued))!=null,"withdrawn");
            Check(Db.Scalar(c,null,"SELECT 1 FROM grants WHERE id=$id AND revoked_at IS NULL",("$id",someoneElses))!=null,"other retained");
            Check(Db.Scalar(c,null,"SELECT 1 FROM agents WHERE id=$a AND tools='[]' AND instructions='Preservar.' AND instructions_version=1",("$a",profile))!=null,"tools only");
            Check(Db.Scalar(c,null,"SELECT COUNT(*) FROM resource_accounts WHERE balance='0' AND reserved='0'") is 2L,"no new budget");
            return 0;
        });
        Check(Queued==0 && Changes==2,"two reductions only");
    }
}
