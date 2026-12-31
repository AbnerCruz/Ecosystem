using Mai.Client;
using System.Text.Json.Nodes;
using Institution.Core;
using Institution.Core.Application;
using Institution.Core.Runtime;
using Institution.Core.Storage;

internal sealed partial class Fixture
{
    // Scripted model only. No provider request, network client or downloaded weights.
    private sealed class LocalText : IModelAdapter
    {
        public AdapterCapabilities Capabilities {get;}=new(false,false,false,null,false);
        internal int Calls;
        internal decimal? ReportedCost;
        public Task<ModelReply> CompleteAsync(string model,JsonArray messages,JsonArray? tools,int maxTokens,CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            Check(model=="fixture" && tools?.Count==0 && messages.Count==2 &&
                messages[1]!["role"]!.ToString()=="user","only the authorized message");
            Calls++;
            var prompt=messages[1]!["content"]!.ToString();
            Check(prompt is "Qual o primeiro compromisso?" or "Sem progresso","wrong input");
            return Task.FromResult(new ModelReply(new JsonObject {["role"]="assistant",
                ["content"]=prompt=="Sem progresso"?"":"Café na praça às 8h."},18,7,ReportedCost,"stop",model,1));
        }
    }
    private readonly LocalText localText=new();
    private string? firstProvider;
    private const string Endpoint="http://127.0.0.1:9999/v1";
    internal void PrepareContact(string endpoint=Endpoint,bool supportsTools=true)
    {
        PrepareOpening();
        string Add(string command,JsonObject args)=>db.Execute(owner,command,args)!["id"]!.ToString();
        firstProvider=Add("providers.create",new(){["name"]="Bancada",["base_url"]=endpoint,
            ["default_model"]="fixture",["supports_tools"]=supportsTools,["cost_policy"]="declared_free"});
        workerId=Add("agents.create",new(){["name"]="Agenda",["home_org_id"]=openingOrg,["provider_id"]=firstProvider,
            ["tools"]=new JsonArray()});
        Add("memberships.add",new(){["principal_id"]=workerId,["organization_id"]=openingOrg,["role"]="Agenda"});
        string Grant(string who,string op)=>Add("grants.create",new(){["subject_id"]=who,["action"]=op,["scope"]="org:"+openingOrg});
        workGrant=Grant(me.PrincipalId,"executions.read");
        cancelGrant=Grant(me.PrincipalId,"executions.cancel");
        readGrant=Grant(me.PrincipalId,"artifacts.read");
        Grant(workerId,"artifacts.create");
        Add("resources.create_account",new(){["scope"]="agent:"+workerId,["amount"]="10000",["unit"]="tokens",["hard"]=true});
    }

    internal async Task FinishTextOnly(string prompt)
    {
        using var worker=new Worker(db,"direct-text");
        await worker.DrainAsync();
        Check(localText.Calls==1 && ReceiptCount==1 && StateOf(prompt)=="completed" && !Claim(),
            "text-only first reply: "+StateOf(prompt)+", calls="+localText.Calls);
    }

    internal void ApproveLocal()
    {
        Check(requestRoom!=null && Queued==0 && !Claim(),"message before binding must not wake a generic worker");
        var profile=new MessageWorkerProfile(new string('a',64),me.PrincipalId,1,requestRoom!,openingOrg!,workerId!,
            firstProvider!,Endpoint,"fixture",12,256,db.Clock.Now.AddMinutes(10));
        db.BindMessageWorker(profile,()=>!Revoked,localText);
        receiptWorker=profile;
        Receipts=new Mai.Local.LocalReplies(db,me,Bound(me,"fixture"),profile,()=>!Revoked);
        Check(!Claim(),"no retrospective activation");
    }

    internal bool LoseRequest, RequestPortHidden, InitialMatch;
    private JsonNode Ask(string body,string key)=>db.RequestReplyV1(me,receiptWorker!,body,key,x=>{
        if(Revoked || x.Actor!=me || RequestPortHidden) throw new UnauthorizedAccessException();
    });

    internal ReplyPort? RequestPort(MessagesBinding binding,string room,CancellationToken ended)
    {
        if(receiptWorker is not {} w || binding!=Bound(me,"fixture") || room!=w.Conversation || Revoked || RequestPortHidden)
            return null;
        return new(binding,room,new(w.Agent,"Agenda",w.Revision),ended,async (body,key,ct)=>{
            ct.ThrowIfCancellationRequested();
            Keys.Add(key);
            if(!LoseRequest) return await Task.Run(()=>Ask(body,key),ct);
            LoseRequest=false;
            using var start=new Barrier(2);
            Task<JsonNode> Compete()=>Task.Run(()=>{
                if(!start.SignalAndWait(TimeSpan.FromSeconds(5),ct)) throw new TimeoutException();
                return Ask(body,key);
            },ct);
            var receipts=await Task.WhenAll(Compete(),Compete());
            InitialMatch=JsonNode.DeepEquals(receipts[0],receipts[1]) && Queued==1;
            throw new IOException("committed without ACK");
        });
    }

    internal void CheckPlain(string body)
    {
        Check(Queued==0 && !Claim() && localText.Calls==0,"plain text never wakes a bound agent");
        try { Ask(body,Keys.Last()); throw new Exception("plain upgraded to request"); }
        catch(DomainException e) when(e.Code=="idempotency_conflict") {}
        Check(Queued==0,"no wake on key conflict");
    }

    internal async Task FinishExplicit(string body)
    {
        var original=SentWork(body);
        var key=Keys.Last();
        Check(Keys.Count==3 && Keys[0]!=key && Keys[1]==key && Queued==1,"one durable request key");
        try
        {
            db.ExecuteMessages(me,"messages.send",new(){["conversation_id"]=requestRoom,["body"]=body},key,_=>{});
            throw new Exception("request replayed as plain");
        }
        catch(DomainException e) when(e.Code=="idempotency_conflict") {}
        var races=await Task.WhenAll(Task.Run(()=>Ask(body,key)),Task.Run(()=>Ask(body,key)));
        Check(races.All(r=>r["id"]!.ToString()==original.Message && r["reply_execution"]!.ToString()==original.Run)
            && Queued==1,"concurrent replay of same immutable receipt");
        using var worker=new Worker(db,"direct-intent");
        await worker.DrainAsync();
        Check(localText.Calls==1 && ReceiptCount==1 && StateOf(body)=="completed" && Queued==0,"one authorized answer");
        Check(Ask(body,key)["reply_execution"]!.ToString()==original.Run && !Claim(),"no wake after completion");
        long Rows()=>db.Db.Read(c=>(long)Db.Scalar(c,null,"SELECT count(*) FROM messages WHERE conversation_id=$r",("$r",requestRoom))!);
        Check(Rows()==3,"one plain, one request, one reply");
        db.Db.Write((c,t)=>Db.Exec(c,t,"UPDATE agents SET activation=json_object('on_message',json('false')) WHERE id=$a",("$a",workerId)));
        try { Ask(body,Guid.NewGuid().ToString("N")); throw new Exception("silent downgrade"); }
        catch(DomainException e) when(e.Code=="request_unavailable") {}
        Check(Rows()==3 && Queued==0,"atomic rollback without an eligible activation");
    }

    internal void RevokeRequest(string body)
    {
        WithdrawWork();
        foreach(var key in new[]{Keys.Last(),Guid.NewGuid().ToString("N")})
        {
            try { Ask(body,key); throw new Exception("revoked request"); }
            catch(UnauthorizedAccessException) {}
        }
        Check(Queued==0 && ReceiptCount==1 && localText.Calls==1,"revoked new and replay");
    }

    internal async Task InterruptAnswer(string prompt)
    {
        var original=SentWork(prompt);
        var replay=db.RequestReplyV1(me,receiptWorker!,prompt,
            Keys.Last(),x=>Check(!Revoked && x.Actor==me,"binding"));
        Check(replay!["id"]!.ToString()==original.Message && Queued==1,"same send and job");
        void StopAfterCheckpoint(long seq)
        {
            if(db.Db.Read(c=>Db.Scalar(c,null,
                "SELECT json_extract(checkpoint,'$.final_reply') FROM executions WHERE id=$id",("$id",original.Run))) is string)
                throw new IOException("interrupt after checkpoint");
        }
        using(var first=new Worker(db,"one"))
        {
            var lease=first.TryClaim()!;
            Check(lease.ExecutionId==original.Run,"claimed the correct request");
            db.EventAppended+=StopAfterCheckpoint;
            try { await new AgentRunner(db).RunStepAsync(lease,default); throw new Exception("no interruption"); }
            catch(IOException e) when(e.Message=="interrupt after checkpoint") {}
            finally { db.EventAppended-=StopAfterCheckpoint; }
        }
        Check(localText.Calls==1 && ReceiptCount==0 && StateOf(prompt)=="running","checkpoint before send");
        var clock=new ManualClock(db.Clock.Now.AddMinutes(2));
        Platform Reopen()=>new(db.Options,clock,Institution.Core.Execution.Sandbox.Unavailable("test only"));
        var wrong=Reopen();
        wrong.BindMessageWorker(receiptWorker! with {Revision=2},()=>true,localText);
        using(var competing=new Worker(wrong,"other-revision")) Check(competing.TryClaim()==null,"different policy cannot resume");
        var delivery=Reopen();
        delivery.BindMessageWorker(receiptWorker!,()=>!Revoked,localText);
        void StopAfterCommit(long seq)
        {
            if(ReceiptCount==1) throw new IOException("interrupt after reply commit");
        }
        using(var second=new Worker(delivery,"two"))
        {
            var lease=second.TryClaim()!;
            Check(lease.ExecutionId==original.Run && lease.Fence==2,"resume checkpoint");
            delivery.EventAppended+=StopAfterCommit;
            try { await new AgentRunner(delivery).RunStepAsync(lease,default); throw new Exception("missing interruption"); }
            catch(IOException e) when(e.Message=="interrupt after reply commit") {}
            finally { delivery.EventAppended-=StopAfterCommit; }
        }
        Check(localText.Calls==1 && ReceiptCount==1 && StateOf(prompt)=="running","committed but not completed");
        clock.Advance(TimeSpan.FromMinutes(2));
        var restored=Reopen();
        restored.BindMessageWorker(receiptWorker!,()=>!Revoked,localText);
        using var worker=new Worker(restored,"recovery");
        var retry=worker.TryClaim()!;
        Check(retry.ExecutionId==original.Run && retry.Fence==3,"same job after lease expiry");
        await new AgentRunner(restored).RunStepAsync(retry,default);
        Check(worker.TryClaim()==null && StateOf(prompt)=="completed" && ReceiptCount==1 && localText.Calls==1 &&
            SentWork(prompt)==original && db.Db.Read(c=>(long)Db.Scalar(c,null,
                "SELECT COUNT(*) FROM messages WHERE sender_id=$a",("$a",workerId))!)==1,"no second dispatch or reply");
    }

    internal async Task CheckStops()
    {
        void Send(string text)=>db.RequestReplyV1(me,receiptWorker!,text,
            Guid.NewGuid().ToString("N"),x=>Check(!Revoked && x.Actor==me,"session"));
        using var worker=new Worker(db,"checks");
        Send("Sem progresso");
        await new AgentRunner(db).RunStepAsync(worker.TryClaim()!,default);
        Check(StateOf("Sem progresso")=="waiting" && worker.TryClaim()==null && localText.Calls==2,"empty output parked");
        var original=SentWork("Qual o primeiro compromisso?");
        FinalDelivery? Read()=>db.ReadOwnFinal(me,receiptWorker!,requestRoom!,original.Message,original.Run,workerId!,
            x=>Check(x.Actor==me && !Revoked,"current account"),default);
        Check(Read()!=null,"receipt before scope change");
        Send("Retirada");
        db.Execute(me,"conversations.add_participant",new(){["conversation_id"]=requestRoom,["principal_id"]=peer.PrincipalId});
        try { Read(); throw new Exception("stale receipt"); } catch(UnauthorizedAccessException) {}
        WithdrawWork();
        await new AgentRunner(db).RunStepAsync(worker.TryClaim()!,default);
        Check(StateOf("Retirada")=="waiting" && worker.TryClaim()==null && localText.Calls==2 && ReceiptCount==1,
            "withdrawal before dispatch");
    }
}
