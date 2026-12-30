using System.Text.Json.Nodes;
using Institution.Core;
using Institution.Core.Runtime;
using Institution.Core.Application;
using Institution.Core.Storage;

internal sealed partial class Fixture
{
    private sealed class ReviewScript(string child,string parent):IModelAdapter
    {
        public AdapterCapabilities Capabilities {get;}=new(true,false,false,null,false);
        internal int Calls;
        internal Action? BeforeSubmit;
        public Task<ModelReply> CompleteAsync(string model,JsonArray messages,JsonArray? tools,int maxTokens,CancellationToken ct)
        {
            var prompt=messages.ToJsonString();
            var review=prompt.Contains(child);
            Check(review || prompt.Contains(parent) && prompt.Contains("dois caminhos") && prompt.Contains("Farol"),
                "analyst needs original proposal and exact review");
            Check(tools?.Count==1 && tools.ToJsonString().Contains("missions__submit"),"only scoped submission");
            Calls++;
            if(!review) BeforeSubmit?.Invoke();
            var args=new JsonObject{["id"]=review?child:parent,["result"]=review?
                "Oferecer dois caminhos para o farol.":"Farol das Marés — RPG com duas rotas, pela gruta ou pela ponte."};
            return Task.FromResult(new ModelReply(new JsonObject{["role"]="assistant",["content"]=null,
                ["tool_calls"]=new JsonArray(new JsonObject{["id"]="submit",["type"]="function",["function"]=new JsonObject{
                    ["name"]="missions__submit",["arguments"]=args.ToJsonString()}})},50,20,null,"tool_calls","fixture",1));
        }
    }

    internal async Task ReviewJourney()
    {
        PrepareOpening();
        var org=openingOrg!;
        string Id(string op,JsonObject input)=>db.Execute(owner,op,input)!["id"]!.ToString();
        var provider=Id("providers.create",new(){["name"]="Bancada",["base_url"]=Endpoint,
            ["default_model"]="fixture",["cost_policy"]="declared_free"});
        var profile=new LocalMissionProfile(provider,Endpoint,"fixture",512);
        db.BindLocalMissions(profile);
        string AddAgent(string name)
        {
            var a=Id("agents.create",new(){["name"]=name,["home_org_id"]=org,["provider_id"]=provider,
                ["activation"]=new JsonObject{["on_message"]=false,["on_mission"]=true},
                ["tools"]=new JsonArray("missions.submit","messages.send")});
            Id("memberships.add",new(){["organization_id"]=org,["principal_id"]=a,["role"]=name});
            Id("resources.create_account",new(){["scope"]="agent:"+a,["amount"]="10000",["unit"]="tokens",["hard"]=true});
            return a;
        }
        var analyst=AddAgent("Analista");
        var reviewer=AddAgent("Revisora");
        void Grant(string who,string op)=>Id("grants.create",new(){["subject_id"]=who,["action"]=op,["scope"]="org:"+org});
        Grant(me.PrincipalId,"missions.review");Grant(me.PrincipalId,"missions.read");Grant(analyst,"missions.read");
        string Room()=>db.OpenParticipantRoomV1(me,org,"device",Guid.NewGuid(),"Roteiro",[analyst],
            (x,ids)=>Check(x.Actor==me && ids.Single()==analyst,"contact"));
        var room=Room();
        var other=Room();
        var request=db.Execute(me,"messages.send",new(){["conversation_id"]=room,["body"]="Proponha um RPG de farol."})!["id"]!.ToString();
        Check(Queued==0,"ordinary conversation");
        var parent=Id("missions.create",new(){["title"]="Farol das Marés",["description"]="Proposta de RPG no Farol.",
            ["organization_id"]=org,["requires_human_acceptance"]=true});
        var child=Id("missions.create",new(){["title"]="Revisar proposta do Farol",["organization_id"]=org,
            ["parent_id"]=parent,["assignee_id"]=reviewer,["requires_human_acceptance"]=true});
        db.Execute(owner,"missions.add_dependency",new(){["id"]=parent,["depends_on"]=child});
        db.Execute(owner,"missions.assign",new(){["id"]=parent,["assignee_id"]=analyst});
        var script=new ReviewScript(child,parent);
        db.ModelAdapterFactory=_=>script;
        using(var worker=new Worker(db,"reviewer")) await worker.DrainAsync();
        string Field(string id,string field)=>db.Db.Read(c=>Db.Scalar(c,null,"SELECT "+field+" FROM missions WHERE id=$id",("$id",id)))!.ToString()!;
        long Version(string id)=>long.Parse(Field(id,"version"));
        Check(Field(child,"state")=="review" && Field(parent,"state")=="waiting_dependency" && script.Calls==1,"await independent acceptance");
        var run=db.Db.Read(c=>Db.Scalar(c,null,"SELECT id FROM executions WHERE mission_id=$m",("$m",child)))!.ToString()!;
        var link=new ReviewReturn(org,room,request,me.PrincipalId,parent,Version(parent),analyst,child,Version(child),reviewer,run,"approval-1");
        var intent=Guid.NewGuid();
        var enabled=true;
        var authorized=link;
        bool Current(Ctx x,ReviewReturn b)=>enabled && b==authorized && x.Actor.PrincipalId==me.PrincipalId;
        db.BindReviewReturns(Current);
        void Denied(ReviewReturn b)
        {
            try {db.AcceptForSynthesis(me,b,intent);throw new Exception("scope accepted");}
            catch(DomainException ex) when(ex.Code=="review_return_unavailable") {}
        }
        authorized=link with{Room=other};
        Denied(authorized);
        authorized=link with{ParentVersion=link.ParentVersion-1};
        Denied(authorized);
        authorized=link;
        Check(Field(child,"state")=="review" && Queued==0,"stale parent rolls back acceptance");
        await Task.WhenAll(Enumerable.Range(0,2).Select(_=>Task.Run(()=>db.AcceptForSynthesis(me,link,intent))));
        Check(Queued==1 && Field(child,"state")=="done","one continuation");
        Platform Restart()
        {
            var p=new Platform(db.Options,db.Clock,Institution.Core.Execution.Sandbox.Unavailable("test only"));
            p.BindLocalMissions(profile); p.BindReviewReturns(Current); p.ModelAdapterFactory=_=>script;
            return p;
        }
        var fresh=Restart();
        void Provider(string state)=>db.Execute(owner,"providers.update",new(){["id"]=provider,["state"]=state});
        Provider("disabled");
        using(var w=new Worker(fresh,"offline")) await w.DrainAsync();
        Check(script.Calls==1 && Field(parent,"state")=="ready" && Queued==0,"provider wait preserves approved version");
        Provider("active");
        script.BeforeSubmit=()=>enabled=false;
        using(var w=new Worker(fresh,"analyst")) await w.DrainAsync();
        long Count(string roomId)=>db.Db.Read(c=>(long)Db.Scalar(c,null,
            "SELECT count(*) FROM messages WHERE conversation_id=$r AND sender_id=$a",("$r",roomId),("$a",analyst))!);
        Check(script.Calls==2 && Count(room)==0 && Field(parent,"state")=="ready","revocation before write");
        Denied(link);
        enabled=true;
        var recovered=Restart();
        recovered.AcceptForSynthesis(me,link,intent,resume:true);
        using(var a=new Worker(recovered,"one"))
        using(var b=new Worker(Restart(),"two")) await Task.WhenAll(Task.Run(()=>a.DrainAsync()),Task.Run(()=>b.DrainAsync()));
        Check(Count(room)==1 && Count(other)==0 && script.Calls==2 && Field(parent,"state")=="review","one synthesis pending human");
        var history=Restart().Execute(me,"messages.list",new(){["conversation_id"]=room})!.ToJsonString();
        Check(history.Contains("gruta") && !history.Contains(parent) && !history.Contains(child),"readable synthesis");
        recovered.Execute(me,"missions.review",new(){["id"]=parent,["decision"]="accept",["expected_version"]=Version(parent)});
        Restart().AcceptForSynthesis(me,link,intent);
        var after=Restart().Execute(me,"messages.list",new(){["conversation_id"]=room})!;
        Check(after.ToString().Contains("enviada para aceite humano"),"historical receipt after approval");
        Check(Field(parent,"state")=="done" && Count(room)==1 && Queued==0 && script.Calls==2,"durable, no replay");
        Console.WriteLine("PASS SQLite Analista/Revisora: scoped review, stale parent rollback, concurrent acceptance, restart, provider wait, revoked after model, recovery with two workers, one readable synthesis, separate human acceptance, no replay");
    }
}
