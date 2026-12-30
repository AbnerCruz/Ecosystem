using System.Text.Json.Nodes;
using Institution.Core;
using Institution.Core.Runtime;
using Institution.Core.Storage;
using Institution.Server;
using Mai.Client;
using Mai.Context;

internal sealed partial class Fixture
{
    private sealed class EvidenceProof(TestAuthority auth,string room,string org,string mission,string author):IAgentEvidenceV1
    {
        public ConfirmedContext Bound=>auth.Bound;
        public CancellationToken Ended=>auth.Ended;
        public ConfirmedContext? Revalidate()=>auth.Revalidate();
        internal string? Receipt;
        public string? BoundMission(ConfirmedContext session,string conversation,string organization)=>
            session==Bound && conversation==room && organization==org ? mission:null;
        public string? AcceptanceKey(ConfirmedContext session,string conversation,string id)=>
            session==Bound && conversation==room && id==mission ? Receipt:null;
        internal readonly HashSet<string> Runs=[];
        public bool Confirms(ConfirmedContext session,string conversation,string organization,string id,string agent,string run)=>
            session==Bound && conversation==room && organization==org && mission==id && agent==author && Runs.Contains(run);
    }

    internal async Task EvidenceJourney(Func<ManagementFactory,Func<Task>,Action,Task> inspect)
    {
        PrepareBoard(); AuthorizeBoard();
        ManagementGrant("missions.review"); ManagementGrant("executions.read");
        var files=ManagementGrant("artifacts.read");
        string Id(string op,JsonObject args)=>db.Execute(owner,op,args)!["id"]!.ToString();
        var provider=Id("providers.create",new(){["name"]="Bancada",["base_url"]="https://fixture.invalid/v1",
            ["default_model"]="fixture",["cost_policy"]="declared_free"});
        var agent=Id("agents.create",new(){["name"]="Curadoria",["provider_id"]=provider,["home_org_id"]=boardOrg,
            ["activation"]=new JsonObject{["on_message"]=false,["on_mission"]=true},
            ["tools"]=new JsonArray("missions.submit","messages.send","artifacts.create")});
        db.Execute(owner,"conversations.add_participant",new(){["conversation_id"]=orgRoom,["principal_id"]=agent});
        var id=Id("missions.create",new(){["title"]="Ficha da exposição",["organization_id"]=boardOrg,
            ["assignee_id"]=agent,["requires_human_acceptance"]=true,["requires_evidence"]=true});
        var model=new Itinerary(boardOrg,orgRoom){MissionIds=[id],Document="Abertura em março"};
        db.ModelAdapterFactory=_=>model;
        using var worker=new Worker(db,"evidence");
        var binding=Bound(me,"fixture");
        using var read=new CancellationTokenSource();
        var (policy,auth)=TestReader(binding,read.Token);
        var proof=new EvidenceProof(auth,orgRoom,boardOrg,id,agent);
        void Bind()=>proof.Runs.UnionWith(db.Db.Read(c=>Db.Rows(c,null,"SELECT id FROM executions WHERE mission_id=$m",("$m",id))
            .Select(row=>(string)row["id"]!).ToArray()));
        async Task<VisibleMission> Query(IContextProof authority)=>(await ContextQuery.Open(db,policy,authority)!
            .ReadAsync(orgRoom,default,false,true,true,results:true,resultId:id)).Missions.Single(m=>m.Id==id);
        Bind();
        await worker.DrainAsync(1);
        Check(db.Db.Read(c=>Db.Scalar(c,null,"SELECT 1 FROM artifacts WHERE mission_id=$m",("$m",id)))!=null &&
            !(await Query(proof)).HasResult,"partial file hidden");
        await worker.DrainAsync();
        var first=await Query(proof);
        Check(first.Parts is [{Accepted:false,Evidence:"Abertura em março"}] && !(await Query(auth)).HasResult,"opt-in only");
        db.Execute(me,"missions.review",new(){["id"]=id,["decision"]="reject",["feedback"]="Adicionar dia",["expected_version"]=first.Version});
        model.Document="Abertura em 8 de março";
        await worker.DrainAsync();
        Check(!(await Query(proof)).HasResult,"new run requires its own binding");
        Bind();
        var other=Id("organizations.create",new(){["name"]="Outra oficina"});
        var foreign=new EvidenceProof(auth,orgRoom,other,id,agent);
        foreign.Runs.UnionWith(proof.Runs);
        Check(!(await Query(foreign)).HasResult,"cross-organization binding refused");
        var parallel=Id("conversations.create",new(){["title"]="Outra conversa",["organization_id"]=boardOrg,
            ["participants"]=new JsonArray(me.PrincipalId,agent)});
        var outside=await ContextQuery.Open(db,policy,proof)!.ReadAsync(parallel,default,false,true,true,results:true,resultId:id);
        Check(!outside.Missions.Single(m=>m.Id==id).HasResult,"same people, different room");
        void Classify(string value)=>db.Db.Write((c,t)=>Db.Exec(c,t,
            "UPDATE artifacts SET classification=$v WHERE mission_id=$m AND version=2",("$v",value),("$m",id)));
        Classify("private");
        Check(!(await Query(proof)).HasResult,"private file hidden");
        Classify("org");
        var latest=await Query(proof);
        Check(latest.Parts is [{Round:2},{Round:1}],"both verified rounds");
        var calls=model.Calls;
        JsonNode Accept(long version)=>db.Execute(me,"missions.review",new(){["id"]=id,["decision"]="accept",
            ["expected_version"]=version},"review-"+id)!;
        var gate=Id("missions.create",new(){["title"]="Conferir datas",["organization_id"]=boardOrg});
        db.Execute(owner,"missions.add_dependency",new(){["id"]=id,["depends_on"]=gate,["expected_version"]=latest.Version});
        db.Execute(owner,"missions.submit",new(){["id"]=gate,["result"]="Conferidas"});
        try { Accept(latest.Version); throw new InvalidOperationException("stale approval"); }
        catch(DomainException ex) when(ex.Code=="version_conflict") {}
        var revised=await Query(proof);
        Check(revised.Parts?.Length==2 && revised.Version>latest.Version,"replanned without losing evidence");
        var reader=new ContextHttpProfile(policy.Policy,new(policy.Policy.Origin,"read"),binding.Issuer,Instance);
        var handle=ContextHttpHandler.Prepare(db,reader,policy,(_,_)=>Task.FromResult<IContextProof?>(proof))!;
        using var channel=new MemoryChannel(reader,auth.Bound.Viewer,read.Token,handle);
        await inspect(ManagementHost.Select(Instance,new(reader,channel))!,
            async ()=>{
                Check(JsonNode.DeepEquals(Accept(revised.Version),Accept(revised.Version)),"one receipt");
                proof.Receipt="missing";
                Check(!(await Query(proof)).HasResult,"no accepted result without the exact receipt");
                proof.Receipt="review-"+id;
            },()=>RemoveGrant(files));
        Check(model.Calls==calls && ExecutionCount("completed")==2 && Queued==0 && !(await Query(proof)).HasResult,"no replay on read or withdrawal");
    }
}
