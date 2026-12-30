using Mai.Context;
using System.Text.Json.Nodes;
using Institution.Core.Application;
using Institution.Core.Runtime;
using Institution.Core.Storage;
using Institution.Server;
using Mai.Client;

internal sealed partial class Fixture
{
    internal async Task Handover(Func<ManagementFactory,Func<Task>,Func<Func<Task>,Task>,Action,Action,Task> journey)
    {
        PrepareBoard(); AuthorizeBoard();
        var reads=ManagementGrant("executions.read");
        ManagementGrant("missions.review");
        string Id(string op,JsonObject args)=>db.Execute(owner,op,args)!["id"]!.ToString();
        var provider=Id("providers.create",new(){["name"]="Bancada",["base_url"]="https://fixture.invalid/v1",
            ["default_model"]="fixture",["cost_policy"]="declared_free"});
        string Agent(string name)
        {
            var agent=Id("agents.create",new(){["name"]=name,["provider_id"]=provider,["home_org_id"]=boardOrg,
                ["activation"]=new JsonObject{["on_message"]=false,["on_mission"]=true},
                ["tools"]=new JsonArray("missions.submit","messages.send","artifacts.create")});
            db.Execute(owner,"conversations.add_participant",new(){["conversation_id"]=orgRoom,["principal_id"]=agent});
            return agent;
        }
        string TaskFor(string title,string who,string? prior=null,bool review=false)=>Id("missions.create",new(){
            ["title"]=title,["assignee_id"]=who,["organization_id"]=boardOrg,["requires_evidence"]=true,
            ["requires_human_acceptance"]=review,["depends_on"]=prior==null ? new JsonArray() : new JsonArray(prior)});
        string State(string id)=>db.Execute(owner,"missions.get",new(){["id"]=id})!["state"]!.ToString();
        var a=Agent("Curadoria"); var b=Agent("Imagem"); var c=Agent("Créditos");
        var start=TaskFor("Montar ficha",a,review:true);
        var next=TaskFor("Revisar imagens",b,start,true);
        var inactive=TaskFor("Conferir créditos",c,start);
        var cancelled=TaskFor("Outra revisão",c,start);
        db.Execute(owner,"missions.cancel",new(){["id"]=cancelled});
        var model=new Itinerary(boardOrg,orgRoom){MissionIds=[start,next]};
        db.ModelAdapterFactory=_=>model;
        using(var worker=new Worker(db,"first")) await worker.DrainAsync();
        Check(State(start)=="review" && State(next)=="waiting_dependency" && State(inactive)=="waiting_dependency","review gate");
        db.Execute(owner,"agents.set_state",new(){["id"]=c,["state"]="suspended"});
        var independent=TaskFor("Verificar índice",a);
        model.MissionIds=[start,next,independent];
        var key=Guid.NewGuid().ToString("N");
        JsonNode Accept()=>db.Execute(me,"missions.review",new(){["id"]=start,["decision"]="accept"},key)!;
        var receipt=Accept();
        Check(JsonNode.DeepEquals(receipt,Accept()) && State(start)=="done" && State(inactive)=="blocked" &&
            State(cancelled)=="cancelled" && State(next)=="ready" && Queued==2,"isolated acceptance and replay");
        long stale=0,revision=0;
        var gate=Id("missions.create",new(){["title"]="Conferir legenda",["organization_id"]=boardOrg});
        long Version(string id)=>db.Execute(owner,"missions.get",new(){["id"]=id})!["version"]!.GetValue<long>();
        static void Denied(string code,Action attempt)
        {
            try { attempt(); }
            catch(Institution.Core.DomainException e) when(e.Code==code) { return; }
            throw new InvalidOperationException("Expected "+code);
        }
        async Task Recover(Func<Task> inspect)
        {
            var key=Guid.NewGuid().ToString("N");
            var args=new JsonObject{["id"]=inactive,["assignee_id"]=c,["expected_version"]=Version(inactive)};
            JsonNode Resume()=>db.Execute(owner,"missions.assign",args,key)!;
            Denied("agent_suspended",()=>Resume());
            db.Execute(owner,"agents.set_state",new(){["id"]=c,["state"]="active"});
            Check(State(inactive)=="blocked" && Queued==0,"activation is not consent to restart");
            await inspect();
            Check(JsonNode.DeepEquals(Resume(),Resume()) && Queued==1,"one authorized resumption");
            model.MissionIds=[inactive];
            using var worker=new Worker(db,"recovery");
            await worker.DrainAsync();
            Check(State(inactive)=="done" && ExecutionCount("completed")==4,"recovered work complete");
            var version=Version(next);
            void Link(long v)=>db.Execute(owner,"missions.add_dependency",new(){["id"]=next,["depends_on"]=gate,["expected_version"]=v});
            Link(version);
            Check(Version(next)>version,"late dependency invalidates review version");
            Denied("version_conflict",()=>Link(version));
            revision=Version(next);
            Link(revision);
            Check(Version(next)==revision && State(next)=="review","duplicate edge preserves submission");
            Denied("invalid_transition",()=>Approve(revision));
            Denied("invalid_transition",()=>db.Execute(owner,"missions.assign",new(){["id"]=next,["assignee_id"]=c}));
            stale=version;
        }
        JsonNode Approve(long v)=>db.Execute(me,"missions.review",new(){["id"]=next,["decision"]="accept",["expected_version"]=v},"accept-"+next)!;
        void Complete()
        {
            db.Execute(owner,"missions.submit",new(){["id"]=gate,["result"]="Legenda conferida"});
            Denied("version_conflict",()=>Approve(stale));
            Check(JsonNode.DeepEquals(Approve(revision),Approve(revision)) && State(next)=="done" && Queued==0,"fresh acceptance only");
            Denied("invalid_transition",()=>db.Execute(owner,"missions.assign",new(){["id"]=next,["assignee_id"]=c}));
            Check(db.Db.Read(conn=>(long)Db.Scalar(conn,null,"SELECT COUNT(*) FROM artifacts")!)==4 &&
                db.Db.Read(conn=>(long)Db.Scalar(conn,null,"SELECT COUNT(*) FROM messages WHERE body='Ficha pronta para revisão.'")!)==4,"one additional delivery");
        }
        var binding=Bound(me,"fixture");
        using var read=new CancellationTokenSource();
        var (policy,auth)=TestReader(binding,read.Token);
        var reader=new ContextHttpProfile(policy.Policy,new(policy.Policy.Origin,"read"),binding.Issuer,Instance);
        var handle=ContextHttpHandler.Prepare(db,reader,policy,(_,_)=>Task.FromResult<IContextProof?>(auth))!;
        using var channel=new MemoryChannel(reader,auth.Bound.Viewer,read.Token,handle);
        await journey(ManagementHost.Select(Instance,new(reader,channel))!,async ()=>{
            using var second=new Worker(db,"second");
            await second.DrainAsync();
            long Count(string query)=>db.Db.Read(conn=>(long)Db.Scalar(conn,null,query)!);
            Check(State(independent)=="done" && State(next)=="review" && State(inactive)=="blocked" &&
                State(cancelled)=="cancelled" && ExecutionCount("completed")==3 && Count("SELECT COUNT(*) FROM executions")==3 &&
                Count("SELECT COUNT(*) FROM artifacts")==3 && Count("SELECT COUNT(DISTINCT mission_id) FROM artifacts")==3 &&
                Count("SELECT COUNT(*) FROM messages WHERE body='Ficha pronta para revisão.'")==3 &&
                Count("SELECT COUNT(*) FROM events WHERE type='mission.blocked'")==1,"one set of real effects per mission");
        },Recover,Complete,()=>RemoveGrant(reads));
    }
}
