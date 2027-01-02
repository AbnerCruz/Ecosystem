using System.Text.Json.Nodes;
using Ecosystem.Identity.Client;
using Institution.Core;
using Institution.Core.Application;
using Institution.Core.Runtime;
using Institution.Server;
using Mai.Client;
using Microsoft.AspNetCore.Http;

internal sealed partial class Fixture
{
    // The browser and bearer issuer are local test doubles. The HTTP parser,
    // permission checks, SQLite ledger, job and final message use production code.
    private MessageWorkerProfile? httpWorker;
    private bool rejectDuringCommit;
    private bool dropHttpReceipt;
    private readonly JsonObject registration = new()
    {
        ["origin"]="https://"+MaiProfile.Host+"/",["iss"]=MaiProfile.Issuer,
        ["client_id"]=MaiProfile.Client,["aud"]=MaiProfile.Audience
    };

    private void CheckSession(Ctx x)
    {
        if(Revoked || rejectDuringCommit || x.Actor!=me) throw new UnauthorizedAccessException();
    }

    private async Task<HttpResponseMessage> SubmitHttp(HttpRequestMessage request,CancellationToken ct)
    {
        var ctx=new DefaultHttpContext();
        var req=ctx.Request;
        req.Method=request.Method.Method;
        req.Host=new HostString(request.RequestUri!.Authority);
        req.Path=request.RequestUri.AbsolutePath;
        req.QueryString=new QueryString(request.RequestUri.Query);
        req.Headers["Idempotency-Key"]=request.Headers.GetValues("Idempotency-Key").Single();
        req.ContentType=request.Content!.Headers.ContentType!.ToString();
        req.ContentLength=request.Content.Headers.ContentLength;
        req.Body=new MemoryStream(await request.Content.ReadAsByteArrayAsync(ct));
        var result=await MaiReplyHttp.SubmitAsync(req,db,me,registration,httpWorker!,CheckSession,ct);
        if(dropHttpReceipt) { dropHttpReceipt=false; throw new HttpRequestException("lost response"); }
        return Json(new {data=result});
    }

    internal MessageWorkerProfile PrepareHttpReply(string? socket=null,IModelAdapter? adapter=null)
    {
        registration["you"]=me.PrincipalId;
        registration["instance_id"]=Instance;
        var endpoint=socket==null?Endpoint:Platform.UnixReplyOrigin;
        const string model="Qwen3-0.6B-Q8_0";
        PrepareContact(endpoint,supportsTools:false);
        if(socket!=null)
            db.Execute(owner,"providers.update",new(){["id"]=firstProvider,["default_model"]=model});
        requestRoom=db.OpenParticipantRoomV1(me,openingOrg!,"device-A",Guid.NewGuid(),"Agenda",[workerId!],
            (x,ids)=>Check(x.Actor==me && ids.Single()==workerId && CreationEnabled,"participant"));
        var profile=httpWorker=new MessageWorkerProfile(new string('a',64),me.PrincipalId,1,requestRoom,openingOrg!,workerId!,
            firstProvider!,endpoint,socket==null?"fixture":model,12,256,db.Clock.Now.AddMinutes(10)) { UnixSocket=socket };
        if(socket==null) db.BindMessageWorker(profile,()=>!Revoked,adapter??localText);
        else db.BindUnixReply(profile,()=>!Revoked);
        return profile;
    }

    private sealed class PaymentRefusal(ProviderFailure kind) : IModelAdapter
    {
        public AdapterCapabilities Capabilities { get; }=new(false,false,false,null,true);
        internal int Calls;
        public Task<ModelReply> CompleteAsync(string model,JsonArray messages,JsonArray? tools,int max,CancellationToken ct)
        {
            Calls++;
            throw new ProviderException(kind,"fixture");
        }
    }

    internal async Task CheckReplyCost()
    {
        await VerifyCostHold(null);
        foreach(var kind in new[]{ProviderFailure.NoCredits,ProviderFailure.CostUnverified})
        {
            using var other=new Fixture(solo:true);
            await other.VerifyCostHold(new PaymentRefusal(kind));
        }
        Console.WriteLine("PASS tariffs checked, paid or unverified cost and HTTP 402 stop new and queued work after restart");
    }

    private async Task VerifyCostHold(PaymentRefusal? adapter)
    {
        var profile=PrepareHttpReply(adapter:adapter);
        int Calls()=>adapter?.Calls??localText.Calls;
        const string question="Qual o primeiro compromisso?";
        void Ask(Platform app,string body)=>app.RequestReplyV1(me,profile,body,Guid.NewGuid().ToString("N"),CheckSession);
        void MustReject(Platform app)
        {
            Check(MaiReplyHttp.Offer(app,me,registration,profile,CheckSession)==null,"free-only offer");
            try { Ask(app,"Novo pedido"); throw new Exception("costly admission"); }
            catch(UnauthorizedAccessException) {}
        }
        foreach(var price in new[]{"0.000001","-1","wrong","1e-40"})
        {
            db.Execute(owner,"providers.update",new(){["id"]=firstProvider,["price_in_per_mtok"]=price});
            MustReject(db);
        }
        db.Execute(owner,"providers.update",new(){["id"]=firstProvider,["price_in_per_mtok"]="0",["price_out_per_mtok"]="2"});
        MustReject(db);
        db.Execute(owner,"providers.update",new(){["id"]=firstProvider,["price_out_per_mtok"]="0.000"});
        Check(MaiReplyHttp.Offer(db,me,registration,profile,CheckSession)!=null,"zero metadata");
        Ask(db,question);
        Ask(db,"Sem progresso");
        localText.ReportedCost=1;
        using var worker=new Worker(db,"cost-check");
        await worker.DrainAsync();
        Check(Calls()==1 && ReceiptCount==0 && ExecutionCount("waiting")==2,
            "unexpected charge parks this run and queued work");
        MustReject(db);
        var restarted=new Platform(db.Options,db.Clock,Institution.Core.Execution.Sandbox.Unavailable("test only"));
        restarted.BindMessageWorker(profile,()=>true,(IModelAdapter?)adapter??localText);
        MustReject(restarted);
        Check(Queued==0 && Calls()==1,"no re-dispatch after restart");
    }

    internal async Task CheckMaiReplyHttp(IRefreshTokenStore store,string? socket=null)
    {
        if (socket == null)
        {
            await CheckIsolatedListener();
            await CheckMessagesIdentity(store);
        }
        var profile=PrepareHttpReply(socket);
        using var identity=new Identity(Instance,store,Browser,this);
        var inbox=await identity.ConnectAsync(true,default);
        await inbox.ListAsync(default);
        Check(inbox.ReplyFor(profile.Conversation)==null,"host opt-in mandatory");
        inbox.MaiReplies=true;
        var other=registration.DeepClone().AsObject();
        other["client_id"]="eco-numa-mensagens";
        Check(MaiReplyHttp.Offer(db,me,other,profile,CheckSession)==null &&
            MaiReplyHttp.Offer(db,peer,registration,profile,CheckSession)==null,"no cross-client or cross-account offer");
        var entry=(await inbox.ListAsync(default)).Single();
        inbox.Drafts.Restore(inbox,inbox.Entries);
        var port=inbox.ReplyFor(entry.Id)!;
        Check(port!=null && inbox.ReplyFor("foreign")==null,"single direct room");
        var state=inbox.Open(entry);
        state.Draft="Apenas uma mensagem";
        await state.SendAsync(default,null,port);
        state.Flush();
        Check(Queued==0 && localText.Calls==0,"plain message is never an inference request");
        var question=socket==null?"Qual o primeiro compromisso?":
            "Ana marcou o treino para terça-feira às 10h. Em português, resuma o compromisso de Ana em uma frase curta.";
        state.Draft=question;
        rejectDuringCommit=true;
        try { await state.SendAsync(default,null,port,port!.Target); throw new Exception("revocation ignored"); }
        catch(InvalidOperationException) {}
        rejectDuringCommit=false;
        Check(Queued==0 && state.Pending!=null,"no mutation after session withdrawal");
        dropHttpReceipt=true;
        try { await state.SendAsync(default,null,port,port!.Target); throw new Exception("expected lost receipt"); }
        catch(HttpRequestException) {}
        Check(Queued==1 && state.Pending!=null,"queued once");
        await state.SendAsync(default,null,port,port!.Target);
        Check(Queued==1 && state.Pending==null,"recovered same receipt");
        using var worker=new Worker(db,"mai-http-test");
        await worker.DrainAsync();
        var page=await state.ReadAsync(Direction.Latest,0,default);
        Check(ReceiptCount==1 && page.Lines.Count==3 &&
            page.Lines[^1] is { Agent:true, Mine:false, Body.Length:>0 },"one answer in history");
        if(socket==null)
            Check(localText.Calls==1 && page.Lines[^1].Body=="Café na praça às 8h.","one scripted answer");
        else
        {
            Check(localText.Calls==0,"no scripted adapter");
            Console.WriteLine("Unix reply (test prompt): "+System.Text.Json.JsonSerializer.Serialize(page.Lines[^1].Body));
        }
        var key=Guid.NewGuid().ToString("N");
        foreach(var body in new[]{
            new JsonObject {["body"]="texto",["policy"]=new string('0',64),["conversation_id"]=requestRoom,["agent_id"]=workerId,["revision"]=1},
            new JsonObject {["body"]="texto",["policy"]=port!.Target.Policy,["conversation_id"]=requestRoom,["agent_id"]=workerId,["revision"]=2},
            new JsonObject {["body"]="texto",["policy"]=port!.Target.Policy,["conversation_id"]=requestRoom,["agent_id"]=workerId,["revision"]=1,["provider"]="other"},
            new JsonObject {["body"]="texto",["policy"]=port!.Target.Policy,["conversation_id"]="foreign",["agent_id"]=workerId,["revision"]=1}})
        {
            using var request=new HttpRequestMessage(HttpMethod.Post,"https://"+MaiProfile.Host+"/api/v1/commands/mai.reply")
                {Content=new ByteArrayContent(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(body))};
            request.Content.Headers.ContentType=new("application/json");
            request.Headers.Add("Idempotency-Key",key);
            try { using var bad=await SubmitHttp(request,default); throw new Exception("malformed request accepted"); }
            catch(Exception e) when(e is InvalidDataException or UnauthorizedAccessException) {}
        }
        var duplicate="""{"body":"primeiro","body":"segundo"}""";
        using(var bad=new HttpRequestMessage(HttpMethod.Post,"https://"+MaiProfile.Host+"/api/v1/commands/mai.reply")
            { Content=new StringContent(duplicate,System.Text.Encoding.UTF8,"application/json") })
        {
            bad.Headers.Add("Idempotency-Key",key);
            try { using var unexpected=await SubmitHttp(bad,default); throw new Exception("duplicate field accepted"); }
            catch(System.Text.Json.JsonException) {}
        }
        Check(Queued==0,"no job from invalid inputs");
        WithdrawWork();
        Check(MaiReplyHttp.Offer(db,me,registration,profile,CheckSession)==null,"revocation removes offer");
        try { await port.Request("Novo",key,default); throw new Exception("stale offer accepted"); }
        catch(UnauthorizedAccessException) {}
        inbox.Dispose();
        Check(inbox.ReplyFor(profile.Conversation)==null && Queued==0,"no dispatch on stale profile");
        Console.WriteLine(socket==null?
            "PASS Mai HTTP: local identity and scripted model, real SQLite, one request, same receipt, scopes, rollback and revocation":
            "PASS Mai Unix exchange: synthetic account, external socket, one SQLite execution and reply, revocation");
    }
}
