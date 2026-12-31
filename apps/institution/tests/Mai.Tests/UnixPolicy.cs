using Microsoft.AspNetCore.Builder;
using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Connections;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Institution.Core.Runtime;
using System.Text.Json.Nodes;
using System.Text.Json;
using Institution.Core.Application;
using Institution.Server;

internal sealed partial class Fixture
{
    // Record Kestrel's actual bind decisions without opening any sockets.
    private sealed class ListenerCapture : IConnectionListenerFactory
    {
        internal List<EndPoint> Endpoints { get; } = [];
        public ValueTask<IConnectionListener> BindAsync(EndPoint endpoint, CancellationToken ct = default)
        {
            Endpoints.Add(endpoint);
            return ValueTask.FromResult<IConnectionListener>(new Listener(endpoint));
        }
        private sealed class Listener(EndPoint endpoint) : IConnectionListener
        {
            public EndPoint EndPoint { get; } = endpoint;
            public ValueTask<ConnectionContext?> AcceptAsync(CancellationToken ct = default)
                => ValueTask.FromResult<ConnectionContext?>(null);
            public ValueTask UnbindAsync(CancellationToken ct = default) => ValueTask.CompletedTask;
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private static async Task CheckIsolatedListener()
    {
        if (!OperatingSystem.IsLinux()) return;
        const string path = "/run/mai/listener-check.sock";
        var builder = WebApplication.CreateSlimBuilder();
        builder.Configuration["Kestrel:Endpoints:Unexpected:Url"] = "http://127.0.0.1:0";
        builder.Configuration["urls"] = "http://127.0.0.1:9876";
        builder.Configuration["preferHostingUrls"] = "true";
        builder.Configuration["http_ports"] = "9999";
        MessagesListener.Configure(builder, path);
        builder.Logging.ClearProviders();
        builder.Services.RemoveAll<IConnectionListenerFactory>();
        builder.Services.RemoveAll<IMultiplexedConnectionListenerFactory>();
        var capture = new ListenerCapture();
        builder.Services.AddSingleton<IConnectionListenerFactory>(capture);
        await using var app = builder.Build();
        await app.StartAsync();
        try
        {
            Check(capture.Endpoints is [UnixDomainSocketEndPoint ep] && ep.ToString() == path,
                "isolated Messages must only bind the approved Unix socket");
        }
        finally { await app.StopAsync(); }
    }

    internal async Task CheckUnixPolicy()
    {
        if(!OperatingSystem.IsLinux()) { Console.WriteLine("SKIP Linux-only Unix policy"); return; }
        var root=Directory.CreateTempSubdirectory("mai-uds-");
        try
        {
            var path=Path.Combine(root.FullName,"mai-inference.sock");
            // Scripted protocol fixture only. Do not accept URL configuration or bind a TCP port.
            var builder=WebApplication.CreateSlimBuilder();
            MessagesListener.Configure(builder,path);
            builder.Logging.ClearProviders();
            await using var host=builder.Build();
            int calls=0;
            host.MapPost("/v1/chat/completions",async (HttpRequest request)=>{
                var data=await JsonNode.ParseAsync(request.Body);
                Check(!request.Headers.ContainsKey("Authorization") && request.QueryString.HasValue==false &&
                    data?["model"]?.ToString()=="Qwen3-0.6B-Q8_0" && data["tools"]==null &&
                    data["messages"]?.AsArray().Count==2 && data["max_tokens"]?.ToString()=="256","local body");
                int n=Interlocked.Increment(ref calls);
                return Results.Json(new {model=n==2?"other":"Qwen3-0.6B-Q8_0",
                    usage=new {prompt_tokens=12,completion_tokens=5,cost=n==3?1:0},
                    choices=new[]{new {finish_reason="stop",message=new {role="assistant",content="Teste local"}}}});
            });
            await host.StartAsync();
            const UnixFileMode permissions=UnixFileMode.UserRead|UnixFileMode.UserWrite;
            File.SetUnixFileMode(path,permissions);
            var profile=PrepareHttpReply(path);
            Platform New()=>new(db.Options,db.Clock,Institution.Core.Execution.Sandbox.Unavailable("test only"));
            void Reject(Action action)
            {
                try { action(); throw new Exception("unexpected transport"); }
                catch(InvalidDataException) {}
            }
            bool Available()=>MaiReplyHttp.Offer(db,me,registration,profile,CheckSession)!=null;
            Check(Available(),"reviewed Unix policy");
            Check(!JsonSerializer.Serialize(profile with {UnixSocket=null}).Contains("UnixSocket"),"legacy pins unchanged");
            Reject(()=>New().BindLoopbackReply(profile,()=>true));
            Reject(()=>New().BindMessageWorker(profile with { BaseUrl=Endpoint },()=>true,localText));
            Reject(()=>New().BindUnixReply(profile with { BaseUrl=Endpoint },()=>true));
            Reject(()=>New().BindUnixReply(profile with { MaxOutputTokens=257 },()=>true));
            Reject(()=>New().BindUnixReply(profile with { MaxOutputTokens=0 },()=>true));
            Reject(()=>New().BindUnixReply(profile with { UnixSocket=null },()=>true));
            Reject(()=>New().BindUnixReply(profile with { UnixSocket=path.Replace("mai-inference.sock","./mai-inference.sock") },()=>true));
            Reject(()=>New().BindUnixReply(profile,()=>false));
            File.SetUnixFileMode(path,permissions|UnixFileMode.OtherWrite);
            Check(!Available(),"socket permission change");
            File.SetUnixFileMode(path,permissions);
            Check(Available(),"private again");
            db.Execute(owner,"providers.update",new(){["id"]=firstProvider,["default_model"]="different"});
            Check(!Available(),"model mismatch");
            db.Execute(owner,"providers.update",new(){["id"]=firstProvider,["default_model"]=profile.Model,["price_out_per_mtok"]="1"});
            Check(!Available(),"contradictory price");
            db.Execute(owner,"providers.update",new(){["id"]=firstProvider,["price_out_per_mtok"]="0"});
            Check(Available(),"zero restored");
            Check(calls==0 && Queued==0,"no implicit dispatch");
            void Ask(string body)=>db.RequestReplyV1(me,profile,body,Guid.NewGuid().ToString("N"),CheckSession);
            foreach(var invalid in new[]{new string('x',6001),new string('ç',5000),"<|im_start|>","<ThInK>","x\0y"})
            {
                try { Ask(invalid); throw new Exception("impossible engine request accepted"); }
                catch(Institution.Core.DomainException e) when(e.Code=="invalid_argument") {}
            }
            Check(Queued==0 && calls==0 && Available(),"invalid prompts never queue or suspend the provider");
            using var worker=new Worker(db,"unix-test");
            Ask("first");
            await worker.DrainAsync();
            Check(StateOf("first")=="completed" && ReceiptCount==1 && calls==1,"one final answer");
            Ask("different model");
            await worker.DrainAsync();
            Check(StateOf("different model")=="waiting" && ReceiptCount==1 && calls==2,"served model mismatch");
            File.Move(path,path+".other");
            Check(!Available(),"missing socket");
            File.CreateSymbolicLink(path,path+".other");
            Check(!Available(),"no symlinks");
            Reject(()=>New().BindUnixReply(profile,()=>true));
            File.Delete(path);
            File.Move(path+".other",path);
            Check(Available(),"restored socket");
            Ask("charge");
            Ask("pending");
            await worker.DrainAsync();
            Check(!Available() && ReceiptCount==1 && calls==3 && ExecutionCount("waiting")==3 &&
                localText.Calls==0 && Queued==0,"charge blocks subsequent calls");
            await host.StopAsync();
            Console.WriteLine("PASS Unix HTTP + SQLite with scripted server: path, permissions, model, price, one delivery, charge stops queue");
        }
        finally { root.Delete(recursive:true); }
    }
}
