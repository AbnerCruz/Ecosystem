using System.Net;
using System.Text.Json;
using Institution.Core;
using Institution.Core.Application;
using Institution.Core.Storage;
using Institution.Server;
using Mai.Client;
using Mai.Context;
using Microsoft.AspNetCore.Http;

internal sealed partial class Fixture
{
    private sealed class Loopback(ContextHttpProfile profile,MessagesBinding account,CancellationToken life,
        RequestDelegate handler) : ReceiptChannel
    {
        internal override ContextHttpProfile Profile=>profile;
        internal override MessagesBinding Account=>account;
        internal override CancellationToken Ended=>life;
        internal bool Lose,Replay;
        internal Action? DuringResponse;
        internal byte[] Last=[];
        internal int Status;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct)
        {
            Check(req.RequestUri==profile.Target && req.Headers.Authorization==null && req.Headers.CacheControl?.NoStore==true,"pinned transport");
            var input=await req.Content!.ReadAsByteArrayAsync(ct);
            using var stream=new MemoryStream(input);
            using var output=new MemoryStream();
            var ctx=new DefaultHttpContext{RequestAborted=ct};
            ctx.Request.Scheme="https";
            ctx.Request.Host=new(profile.Target.Authority);
            ctx.Request.Path=profile.Target.AbsolutePath;
            ctx.Request.Method=req.Method.Method;
            ctx.Request.ContentLength=input.Length;
            ctx.Request.ContentType=req.Content.Headers.ContentType!.ToString();
            ctx.Request.Body=stream;
            ctx.Response.Body=output;
            await handler(ctx);
            DuringResponse?.Invoke();
            Status=ctx.Response.StatusCode;
            Check(ctx.Response.Headers.CacheControl=="no-store" && (Status==200 || output.Length==0),"no error payload");
            if(Lose) { Lose=false; throw new HttpRequestException(); }
            if(!Replay) Last=output.ToArray();
            var response=new HttpResponseMessage((HttpStatusCode)Status){Content=new ByteArrayContent(Last)};
            response.Headers.CacheControl=new(){NoStore=true};
            if(Status==200) response.Content.Headers.ContentType=new("application/json");
            return response;
        }
    }

    internal async Task ReceiptHttp()
    {
        Invite(answers:true);
        var worker=receiptWorker!;
        var a=Bound(me,"fixture");
        var profile=new ContextHttpProfile(new(a.Origin,a.ClientId,a.Audience),new(a.Origin,"fixture-only"),a.Issuer,Instance);
        using var life=new CancellationTokenSource();
        var person=new ContextPerson(a.Issuer,a.Subject,Instance,me.PrincipalId);
        var proof=new ReceiptAccess(profile,person,me,worker,x=>Check(x.Actor==me && !Revoked,"revalidated"),life.Token);
        var current=proof;
        var handler=FinalReceiptHandler.Prepare(db,profile,(_,_)=>Task.FromResult<ReceiptAccess?>(current))!;
        Check(FinalReceiptHandler.Prepare(db,profile,null)==null && HttpFinalReplies.Prepare(null)==null,"off");
        using var channel=new Loopback(profile,a,life.Token,handler);
        var factory=HttpFinalReplies.Prepare(channel)!;
        using var chatLife=new CancellationTokenSource();
        var source=factory(a,chatLife.Token)!.Source;
        Check(factory(a with {Subject="different"},life.Token)==null,"wrong subject");

        QueueTarget Send(string key,string body)
        {
            var id=db.ExecuteMessages(me,"messages.send",new(){["conversation_id"]=worker.Conversation,["body"]=body},
                key,proof.Validate,true)!["id"]!.ToString();
            var run=db.Db.Read(c=>(string)Db.Scalar(c,null,"SELECT id FROM executions WHERE trigger=$trigger",
                ("$trigger","message:"+id))!);
            return new(a,worker.Conversation,id,run,worker.Agent);
        }
        async Task Denied(QueueTarget target)
        {
            try { await source.LocateAsync(target,default); throw new Exception("unexpected receipt"); }
            catch(UnauthorizedAccessException) { Check(channel.Status==404 && channel.Last.Length==0,"uniform denial"); }
        }
        FinalDelivery? Domain(QueueTarget t)=>db.ReadOwnFinal(current.Actor,current.Worker,t.Room,t.Message,t.Execution,t.Agent,current.Validate,default);
        var cancelled=Send("abort","Cancelar este pedido");
        db.ExecuteMessages(me,"executions.cancel",new(){["id"]=cancelled.Execution},
            $"numa-stop:{cancelled.Message}:{cancelled.Execution}",proof.Validate,true);
        var target=Send("question","Qual o último trem?");
        Check(target==Send("question","Qual o último trem?") && Domain(target)==null,"queued retry");
        await Denied(target);
        await DeliverAnswersAsync(1);
        Check(Domain(cancelled)==null && CancelEffects==1,"cancelled");
        await Denied(cancelled);
        var ordinary=db.Execute(peer,"messages.send",new(){["conversation_id"]=worker.Conversation,
            ["body"]="O último trem sai às 17h."})!["id"]!.ToString();
        var mixed=target with {Message=ordinary};
        Check(Domain(mixed)==null,"ordinary text");
        await Denied(mixed);
        var direct=Domain(target) ?? throw new Exception("domain returned no receipt");
        channel.Lose=true;
        try { await source.LocateAsync(target,default); throw new Exception("lost response"); }
        catch(HttpRequestException) {}
        var receipt=await source.LocateAsync(target,default);
        Check(receipt==await Receipts!.LocateAsync(target,default) && receipt==await source.LocateAsync(target,default) &&
            receipt!.Message==direct.Message && receipt.Message!=ordinary && receipt.Sequence==direct.Sequence,"one durable result");
        using(var json=JsonDocument.Parse(channel.Last))
            Check(json.RootElement.EnumerateObject().Select(p=>p.Name).Order().SequenceEqual(
                new[]{"binding","message","prompt_hash","reply_hash","sequence","version"}),"minimal response");
        channel.Replay=true;
        try { await source.LocateAsync(target,default); throw new Exception("replayed response"); }
        catch(InvalidDataException) {}
        channel.Replay=false;
        current=proof with {Viewer=person with {Subject="different"}};
        await Denied(target);
        current=proof with {Actor=peer,Viewer=person with {Participant=peer.PrincipalId}};
        try { Domain(target); throw new Exception("wrong actor"); } catch(UnauthorizedAccessException) {}
        await Denied(target);
        var org=db.Execute(owner,"organizations.create",new(){["name"]="Outra equipe"})!["id"]!.ToString();
        var foreign=db.Execute(owner,"conversations.create",new(){["organization_id"]=org,["title"]="Equipe externa",
            ["participants"]=new System.Text.Json.Nodes.JsonArray(me.PrincipalId,peer.PrincipalId)})!["id"]!.ToString();
        var other=target with {Room=foreign};
        current=proof;
        try { Domain(other); throw new Exception("wrong conversation"); } catch(UnauthorizedAccessException) {}
        await Denied(other);
        current=proof with {Worker=worker with {Organization=org}};
        try { Domain(target); throw new Exception("wrong org"); } catch(UnauthorizedAccessException) {}
        await Denied(target);
        current=proof;
        using var transient=new CancellationTokenSource();
        var detached=HttpFinalReplies.Prepare(channel)!;
        var pending=detached(a,transient.Token)!.Source;
        channel.DuringResponse=transient.Cancel;
        try { await pending.LocateAsync(target,default); throw new Exception("reply after logout"); }
        catch(Exception e) when(e is OperationCanceledException or UnauthorizedAccessException) {}
        channel.DuringResponse=null;
        Check(channel.Status==200 && !life.IsCancellationRequested && detached(a,chatLife.Token)==null &&
            await source.LocateAsync(target,default)==receipt,"only the closing session discarded its reply");
        var checks=0;
        current=proof with {Validate=x=>{proof.Validate(x); if(++checks==2) WithdrawWork();}};
        await Denied(target);
        current=proof;
        try { Domain(target); throw new Exception("withdrawn"); } catch(UnauthorizedAccessException) {}
        await Denied(target);
        Check(ReceiptCount==1 && Queued==0 && CancelEffects==1 && ExecutionCount("completed")==1,"no extra effects");
        Console.WriteLine("PASS receipt v1 proposal: SQLite + HTTP, queued/cancelled/ordinary text excluded, retry and fresh proof, replay refused, account and organization isolation, logout in flight, grant withdrawn between snapshots, one final receipt");
    }
}
