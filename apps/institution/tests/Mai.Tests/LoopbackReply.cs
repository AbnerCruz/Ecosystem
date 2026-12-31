using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using Institution.Core;
using Institution.Core.Application;
using Institution.Core.Runtime;
using Institution.Core.Storage;

internal sealed partial class Fixture
{
    // A temporary HTTP fixture on loopback, never a model or a configured service.
    internal async Task CheckLoopbackReply()
    {
        using var port=new TcpListener(IPAddress.Loopback,0);
        port.Start();
        var root=$"http://127.0.0.1:{((IPEndPoint)port.LocalEndpoint).Port}/";
        port.Stop();
        using var server=new HttpListener();
        server.Prefixes.Add(root);
        server.Start();
        PrepareContact(root+"v1");
        requestRoom=db.OpenParticipantRoomV1(me,openingOrg!,"device-A",Guid.NewGuid(),"Agenda",[workerId!],
            (x,ids)=>Check(x.Actor==me && ids.Single()==workerId && CreationEnabled,"participant"));
        var clock=new ManualClock(db.Clock.Now.AddSeconds(1));
        var profile=new MessageWorkerProfile(new string('a',64),me.PrincipalId,1,requestRoom,openingOrg!,workerId!,
            firstProvider!,root+"v1","fixture",12,256,clock.Now.AddHours(1));
        Platform Fresh()=>new(db.Options,clock,Institution.Core.Execution.Sandbox.Unavailable("test only"));
        Platform Open()
        {
            var host=Fresh();
            host.BindLoopbackReply(profile,()=>!Revoked);
            return host;
        }
        try { Fresh().BindLoopbackReply(profile with { BaseUrl="http://example.invalid:80/v1" },()=>true); throw new Exception("foreign endpoint"); }
        catch(InvalidDataException) {}
        var app=Open();
        string Send(string prompt)
        {
            app.RequestReplyV1(me,profile,prompt,
                Guid.NewGuid().ToString("N"),x=>Check(x.Actor==me && !Revoked,"session"));
            return SentWork(prompt).Run;
        }
        string? Field(string run,string field)=>db.Db.Read(c=>Db.Scalar(c,null,
            $"SELECT {field} FROM executions WHERE id=$i",("$i",run))?.ToString());
        async Task Step(string run,CancellationToken stop=default)
        {
            using var worker=new Worker(app,"fixture");
            var lease=worker.TryClaim();
            Check(lease?.ExecutionId==run,"same obligation");
            await new AgentRunner(app).RunStepAsync(lease!,stop);
        }
        int requests=0;
        async Task Respond(string run,int status,string model="fixture",int cost=0,int tokens=11)
        {
            var step=Step(run);
            var incoming=server.GetContextAsync();
            if(await Task.WhenAny(step,incoming)==step && !incoming.IsCompleted)
            {
                await step;
                throw new Exception("missing call "+Field(run,"wait_reason"));
            }
            var ctx=await incoming;
            requests++;
            using var response=ctx.Response;
            var body=(await JsonNode.ParseAsync(ctx.Request.InputStream))!;
            Check(ctx.Request.RawUrl=="/v1/chat/completions" && ctx.Request.HttpMethod=="POST" &&
                ctx.Request.Headers["Authorization"]==null && body["model"]!.ToString()=="fixture" &&
                body["tools"]==null && body["messages"]!.AsArray().Count==2,"scoped HTTP");
            response.StatusCode=status;
            if(status==429) response.Headers["Retry-After"]="65";
            if(status==307) response.RedirectLocation=root+"elsewhere";
            if(status==200)
            {
                var data=System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new {model,
                    usage=new {prompt_tokens=tokens,completion_tokens=4,cost},
                    choices=new[]{new {finish_reason="stop", message=new { role="assistant",content="Resposta de bancada",extra="private"}}}});
                await response.OutputStream.WriteAsync(data);
            }
            response.Close();
            await step;
        }
        var id=Send("Agenda");
        foreach(var status in new[]{429,503,503,503,503})
        {
            await Respond(id,status);
            Check(StateOf("Agenda")=="queued" && Field(id,"step")=="0" && ReceiptCount==0,"backpressure");
            clock.Advance(TimeSpan.FromSeconds(status==429?60:10));
            using var early=new Worker(app,"early");
            Check(early.TryClaim()==null,"honor retry window");
            clock.Advance(TimeSpan.FromMinutes(6));
            app=Open();
        }
        void Interrupt(long seq)
        {
            if(Field(id,"json_extract(checkpoint,'$.final_reply')")=="Resposta de bancada") throw new IOException("stop");
        }
        app.EventAppended+=Interrupt;
        try { await Respond(id,200); throw new Exception("checkpoint missing"); }
        catch(IOException e) when(e.Message=="stop") {}
        Check(ReceiptCount==0 && !Field(id,"checkpoint")!.Contains("private"),"durable minimal text");
        clock.Advance(TimeSpan.FromMinutes(2));
        app=Open();
        await Step(id).WaitAsync(TimeSpan.FromSeconds(5));
        Check(StateOf("Agenda")=="completed" && ReceiptCount==1 && requests==6,"one answer");
        var invalid=Send("malformed usage");
        await Respond(invalid,200,tokens:-9);
        Check(Field(invalid,"wait_reason")=="unknown_outcome" &&
            Field(invalid,"json_extract(checkpoint,'$.final_reply')")==null,"invalid usage cannot credit account or deliver");
        var ambiguous=Send("redirect");
        await Respond(ambiguous,307);
        Check(Field(ambiguous,"wait_reason")=="unknown_outcome","do not follow or replay");
        var interrupted=Send("in flight");
        using(var stop=new CancellationTokenSource())
        {
            var running=Step(interrupted,stop.Token);
            var pending=await server.GetContextAsync().WaitAsync(TimeSpan.FromSeconds(5));
            stop.Cancel();
            await running;
            pending.Response.Abort();
        }
        clock.Advance(TimeSpan.FromMinutes(2));
        app=Open();
        await Step(interrupted).WaitAsync(TimeSpan.FromSeconds(5));
        Check(Field(interrupted,"wait_reason")=="unknown_outcome","interrupted dispatch must not replay");
        var cancel=Send("cancel");
        await Respond(cancel,503);
        app.ExecuteMessages(me,"executions.cancel",new(){["id"]=cancel},$"numa-stop:{SentWork("cancel").Message}:{cancel}",x=>Check(x.Actor==me,"cancel"),true);
        clock.Advance(TimeSpan.FromMinutes(2));
        var revoke=Send("revoke");
        await Respond(revoke,503);
        Revoked=true;
        clock.Advance(TimeSpan.FromMinutes(2));
        await Step(revoke).WaitAsync(TimeSpan.FromSeconds(5));
        Check(StateOf("cancel")=="cancelled" && StateOf("revoke")=="waiting" && ReceiptCount==1,"no late effects");
        Revoked=false;
        app=Open();
        foreach(var item in new[]{("wrong","other",0),("charge","fixture",1)})
        {
            var run=Send(item.Item1);
            await Respond(run,200,item.Item2,item.Item3);
            Check(Field(run,"wait_reason")=="delivery_provider" && !Field(run,"checkpoint")!.Contains("Resposta de bancada"),"quarantine");
            if(item.Item3>0) Check(Field(run,"json_extract(usage,'$.reported_cost')")=="1","account for cost report");
        }
        app=Open();
        try { Send("after charge"); throw new Exception("charged provider still admitted"); }
        catch(UnauthorizedAccessException) {}
        Console.WriteLine("PASS loopback HTTP + SQLite, scripted only: 429/503, backoff, restart, checkpoint, one receipt, wrong model, cost report, malformed usage, redirect, interrupted dispatch parked, cancellation, revocation");
    }
}
