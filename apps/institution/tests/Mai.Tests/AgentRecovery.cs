using System.Text.Json.Nodes;
using Institution.Core.Runtime;
using Institution.Core.Storage;
using Mai.Client;

internal sealed partial class Fixture
{
    private sealed class Refusal(ProviderFailure kind=ProviderFailure.BadRequest) : IModelAdapter
    {
        public AdapterCapabilities Capabilities {get;}=new(true,false,false,null,false);
        public Task<ModelReply> CompleteAsync(string model,JsonArray messages,JsonArray? tools,int maxTokens,CancellationToken ct)
            =>throw new ProviderException(kind,"fixture refusal");
    }

    private (string,string,string) RecoveryTeam()
    {
        PrepareBoard();
        AuthorizeBoard();
        ManagementGrant("executions.read");
        ManagementGrant("missions.submit");
        var grant=ManagementGrant("missions.assign");
        foreach(var action in new[]{"organizations.get","missions.read","agents.read","missions.review"})
            db.Execute(owner,"grants.create",new(){["subject_id"]=peer.PrincipalId,["action"]=action,["scope"]="org:"+boardOrg});
        string Add(string op,JsonObject args)=>db.Execute(owner,op,args)!["id"]!.ToString();
        var provider=Add("providers.create",new(){["name"]="Bancada",["base_url"]="https://fixture.invalid/v1",
            ["default_model"]="fixture",["cost_policy"]="declared_free"});
        string Agent(string name)
        {
            var id=Add("agents.create",new(){["name"]=name,["provider_id"]=provider,["home_org_id"]=boardOrg,
                ["activation"]=new JsonObject{["on_message"]=false,["on_mission"]=true},
                ["tools"]=new JsonArray("missions.submit","messages.send","artifacts.create")});
            Add("memberships.add",new(){["organization_id"]=boardOrg,["principal_id"]=id,["role"]="Equipe"});
            db.Execute(owner,"conversations.add_participant",new(){["conversation_id"]=orgRoom,["principal_id"]=id});
            return id;
        }
        return (Agent("Curadoria"),Agent("Edição"),grant);
    }

    internal async Task RecoverAgent(Func<Task> take,Func<Task> deliver)
    {
        var (a,b,grant)=RecoveryTeam();
        string Add(string op,JsonObject args)=>db.Execute(owner,op,args)!["id"]!.ToString();
        var first=Add("missions.create",new(){["title"]="Preparar ficha",["organization_id"]=boardOrg,
            ["assignee_id"]=a,["requires_evidence"]=true,["requires_human_acceptance"]=true});
        var next=Add("missions.create",new(){["title"]="Publicar índice",["priority"]=90,["organization_id"]=boardOrg,
            ["assignee_id"]=b,["depends_on"]=new JsonArray(first),["requires_evidence"]=true});
        string State(string id)=>db.Execute(owner,"missions.get",new(){["id"]=id})!["state"]!.ToString();
        db.ModelAdapterFactory=_=>new Refusal();
        using(var w=new Worker(db,"refused")) await w.DrainAsync();
        Check(State(first)=="failed" && State(next)=="waiting_dependency","real failure gate");
        var partialId=Add("missions.create",new(){["title"]="Ficha parcial",["organization_id"]=boardOrg,
            ["assignee_id"]=a,["requires_evidence"]=true,["requires_human_acceptance"]=true});
        var partialModel=new Itinerary(boardOrg,orgRoom){MissionIds=[partialId]};
        db.ModelAdapterFactory=_=>partialModel;
        using(var worker=new Worker(db,"partial"))
        {
            await new AgentRunner(db).RunStepAsync(worker.TryClaim()!,default);
            db.ModelAdapterFactory=_=>new Refusal();
            await worker.DrainAsync();
        }
        long Artifacts(string id)=>db.Db.Read(c=>(long)Db.Scalar(c,null,
            "SELECT count(*) FROM artifacts WHERE mission_id=$m",("$m",id))!);
        Check(State(partialId)=="failed" && Artifacts(partialId)==1,"partial effect before failure");
        var binding=Bound(me,"fixture");
        var board=(IOrganizationActions)Board!;
        async Task<OrgChange> Offer()
        {
            var snapshot=await board.ReadAsync(binding,orgRoom,default);
            Check(snapshot.Controls!.Recoverable.Contains(first) && !snapshot.Controls.Editable.Contains(first),"recovery only");
            Check(!snapshot.Controls.Recoverable.Contains(partialId),"partial effects require reconciliation");
            return new(Guid.NewGuid(),snapshot.Controls.Revision,OrgOp.Recover,first);
        }
        var stale=await Offer();
        db.Execute(owner,"missions.create",new(){["organization_id"]=boardOrg,["title"]="Outra entrega"});
        try { await board.ApplyAsync(binding,orgRoom,stale,default); throw new Exception("stale"); }
        catch(OrgConflict) {}
        var denied=await Offer();
        db.Execute(owner,"grants.revoke",new(){["id"]=grant});
        try { await board.ApplyAsync(binding,orgRoom,denied,default); throw new Exception("revoked"); }
        catch(UnauthorizedAccessException) {}
        Check(State(first)=="failed" && Queued==0,"denied leaves failure intact");
        ManagementGrant("missions.assign");
        var competing=await Offer();
        await take();
        Check(State(first)=="ready" && Queued==0,"human recovery only");
        try { await board.ApplyAsync(binding,orgRoom,competing,default); throw new Exception("second recovery"); }
        catch(OrgConflict) {}
        var seat=db.Db.Read(c=>Db.Scalar(c,null,"SELECT id FROM memberships WHERE principal_id=$a AND organization_id=$o",
            ("$a",a),("$o",boardOrg))) as string;
        db.Execute(owner,"memberships.remove",new(){["id"]=seat});
        await deliver();
        Check(State(first)=="review" && Queued==0,"independent review");
        var reviewer=Bound(peer,"peer");
        var reader=new Mai.Local.LocalOrganization(db,peer,reviewer,orgRoom,boardOrg,()=>true);
        var current=(await reader.ReadAsync(reviewer,orgRoom,default)).Controls!;
        var review=current.Deliveries.Single(d=>d.Mission==first);
        try
        {
            await reader.ApplyAsync(reviewer,orgRoom,new(Guid.NewGuid(),current.Revision,OrgOp.Accept,first),default);
            throw new Exception("local review must not activate successor");
        }
        catch(UnauthorizedAccessException) {}
        Check(!review.SafeToAccept && review.Result=="Ficha conferida." && review.Evidence=="Registro do acervo.","human evidence, no local dispatch");
        // The separate review authority uses the canonical domain, never the non-dispatching client.
        var key=Guid.NewGuid().ToString("N");
        JsonNode Accept()=>db.Execute(peer,"missions.review",new(){["id"]=first,["decision"]="accept"},key)!;
        var accepted=Accept();
        Check(JsonNode.DeepEquals(accepted,Accept()) && Queued==1,"one release");
        var model=new Itinerary(boardOrg,orgRoom){MissionIds=[next]};
        db.ModelAdapterFactory=_=>model;
        using(var w=new Worker(db,"next")) await w.DrainAsync();
        Check(State(next)=="done" && State(first)=="done" && Queued==0 && ExecutionCount("failed")==2 && Artifacts(partialId)==1 && Artifacts(next)==1 &&
            ExecutionCount("completed")==1 && db.Db.Read(c=>Db.Scalar(c,null,
            "SELECT count(*) FROM messages WHERE conversation_id=$room AND sender_id=$b",("$room",orgRoom),("$b",b))) is 1L,
            "only one successor effect and immutable prior failure");
    }

    private sealed class DelayedArtifact(IModelAdapter source,Action handoff):IModelAdapter
    {
        public AdapterCapabilities Capabilities=>source.Capabilities;
        public async Task<ModelReply> CompleteAsync(string model,JsonArray messages,JsonArray? tools,int maxTokens,CancellationToken ct)
        {
            var reply=await source.CompleteAsync(model,messages,tools,maxTokens,ct);
            handoff();
            return reply;
        }
    }
    internal async Task PartialAgent(Func<Task> journey)
    {
        var (a,b,_)=RecoveryTeam();
        var read=ManagementGrant("artifacts.read");
        string New(string title)=>db.Execute(owner,"missions.create",new(){["title"]=title,["organization_id"]=boardOrg,
            ["assignee_id"]=a,["requires_evidence"]=true,["requires_human_acceptance"]=true})!["id"]!.ToString();
        string State(string id)=>db.Execute(owner,"missions.get",new(){["id"]=id})!["state"]!.ToString();
        long Count(string id)=>db.Db.Read(c=>(long)Db.Scalar(c,null,"SELECT count(*) FROM artifacts WHERE mission_id=$m",("$m",id))!);
        async Task<string> Fail(string title,bool interrupted)
        {
            var id=New(title);
            var model=new Itinerary(boardOrg,orgRoom){MissionIds=[id]};
            db.ModelAdapterFactory=_=>model;
            using var worker=new Worker(db,"partial");
            var lease=worker.TryClaim()!;
            await new AgentRunner(db).RunStepAsync(lease,default);
            if(interrupted)
            {
                // Same crash boundary as ExecutionTests.RewindToolToStarted. Lose the
                // outcome checkpoint after creating the artifact, before acknowledging it.
                db.Db.Write((c,t)=>{
                    var cp=JsonNode.Parse((string)Db.Scalar(c,t,"SELECT checkpoint FROM executions WHERE id=$i",("$i",lease.ExecutionId))!)!.AsObject();
                    var messages=cp["messages"]!.AsArray();
                    messages.RemoveAt(messages.Count-1);
                    var call=messages.Last()!["tool_calls"]![0]!;
                    cp.Remove("effects");
                    cp["pending"]=new JsonArray(new JsonObject{["id"]=call["id"]!.DeepClone(),["fn"]="artifacts__create",
                        ["key"]=lease.ExecutionId+":0:0",["args"]=call["function"]!["arguments"]!.DeepClone(),["state"]="started"});
                    return Db.Exec(c,t,"UPDATE executions SET checkpoint=$cp WHERE id=$i",("$cp",cp.ToJsonString()),("$i",lease.ExecutionId));
                });
            }
            db.ModelAdapterFactory=_=>new Refusal();
            await worker.DrainAsync();
            Check(State(id)=="failed" && Count(id)==1,"failure after one effect");
            return id;
        }
        var uncertain=await Fail("Conferir impressão",true);
        var confirmed=await Fail("Editar catálogo",false);
        foreach(var id in new[]{uncertain,confirmed})
        {
            try
            {
                db.Execute(owner,"missions.assign",new(){["id"]=id,["assignee_id"]=b});
                throw new Exception($"unexpected successor after partial effect: state={State(id)} queued={Queued} artifacts={Count(id)}");
            }
            catch(Institution.Core.DomainException ex) when(ex.Code=="reconciliation_required") {}
        }
        var pause=New("Retomar ficha");
        using(var worker=new Worker(db,"paused"))
        {
            var step=new Itinerary(boardOrg,orgRoom){MissionIds=[pause]};
            db.ModelAdapterFactory=_=>step;
            var lease=worker.TryClaim()!;
            await new AgentRunner(db).RunStepAsync(lease,default);
            db.ModelAdapterFactory=_=>new Refusal(ProviderFailure.Auth);
            await worker.DrainAsync();
            Check(State(pause)=="blocked" && Count(pause)==1,"pause after file");
            db.Execute(owner,"missions.assign",new(){["id"]=pause,["assignee_id"]=a});
            Check(Queued==1,"only paused job resumes");
            db.ModelAdapterFactory=_=>step;
            var resumed=worker.TryClaim()!;
            Check(resumed.ExecutionId==lease.ExecutionId,"same checkpoint");
            await new AgentRunner(db).RunStepAsync(resumed,default);
            await worker.DrainAsync();
            Check(Count(pause)==1 && State(pause)=="review" && Queued==0,"resume without replay");
        }
        var late=New("Resposta tardia");
        db.ModelAdapterFactory=_=>new DelayedArtifact(new Itinerary(boardOrg,orgRoom){MissionIds=[late]},
            ()=>db.Execute(owner,"missions.assign",new(){["id"]=late,["assignee_id"]=me.PrincipalId}));
        using(var worker=new Worker(db,"delayed")) await worker.DrainAsync();
        Check(Count(late)==0 && State(late)=="ready" && Queued==0,"late response fenced before effect");

        var board=(IOrganizationActions)Board!;
        var binding=Bound(me,"fixture");
        var choices=(await board.ReadAsync(binding,orgRoom,default)).Controls!;
        Check(choices.PartialFiles.ContainsKey(confirmed) && choices.Unconfirmed.Contains(uncertain) &&
            !choices.Recoverable.Contains(uncertain),"confirmed and uncertain separated");
        var request=new OrgChange(Guid.NewGuid(),choices.Revision,OrgOp.Recover,confirmed);
        db.Execute(owner,"grants.revoke",new(){["id"]=read});
        try { await board.ApplyAsync(binding,orgRoom,request,default); throw new Exception("revoked artifact grant"); }
        catch(OrgConflict) {}
        catch(UnauthorizedAccessException) {}
        Check(State(confirmed)=="failed" && Count(confirmed)==1,"no change after revocation");
        ManagementGrant("artifacts.read");
        await journey();
        Check(State(confirmed)=="review" && Count(confirmed)==1 && State(uncertain)=="failed" && Count(uncertain)==1 &&
            Queued==0,"no replay or self approval");
        var restored=(await board.ReadAsync(binding,orgRoom,default)).Controls!;
        Check(restored.Deliveries.Single(d=>d.Mission==confirmed).Result=="Conferi o índice.","fresh human delivery");
    }
}
