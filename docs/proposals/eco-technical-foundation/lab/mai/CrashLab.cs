using System;
using System.IO;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Institution.Core.Application;
using Institution.Core.Execution;
using Institution.Core.Runtime;
using Institution.Core.Storage;
using Institution.Tests;
var p = new Platform(new PlatformOptions { DataDir=args[1] }, sandbox: Sandbox.Unavailable("local software proof only"));
if (args[0]=="kickoff")
{
    p.PrepareInstall();
    var r=p.Bootstrap(File.ReadAllText(p.InstallCodePath).Trim(),"Synthetic owner","synthetic");
    var owner=p.Authenticate(r["token"].ToString());
    var provider=p.Execute(owner,"providers.create",new(){["name"]="synthetic",["base_url"]="https://synthetic.invalid/v1",["default_model"]="synthetic-1",["cost_policy"]="declared_free"})["id"].ToString();
    var agent=p.Execute(owner,"agents.create",new(){["name"]="Synthetic responder",["provider_id"]=provider,["tools"]=new JsonArray("organizations.create")})["id"].ToString();
    p.Execute(owner,"grants.create",new(){["subject_id"]=agent,["action"]="organizations.create",["scope"]="instance",["delegable"]=false,["requires_approval"]=false});
    var id=p.Execute(owner,"executions.start",new(){["agent_id"]=agent,["prompt"]="Make one synthetic organization"})["execution_id"].ToString();
    Console.WriteLine("job_queued");
    File.WriteAllText(args[2],id);

    var firstModel = new ScriptedModel();
    firstModel.Then(ScriptedModel.Calls_(("organizations.create",new JsonObject{["name"]="Synthetic recovered output"})));
    p.ModelAdapterFactory = _ => firstModel;
    p.EventAppended += _ => {
      var count = p.Db.Read(c=>Convert.ToInt64(Db.Scalar(c,null,"SELECT COUNT(*) FROM organizations WHERE name='Synthetic recovered output'")));
      if(count != 1) return;
      File.WriteAllText(args[2]+".ready","verified during EventAppended: org transaction committed before command returned to runner");
      Thread.Sleep(Timeout.Infinite);
    };
    using var w1=new Worker(p,"lab1"){LeaseDuration=TimeSpan.FromSeconds(2)};
    var l1=w1.TryClaim() ?? throw new Exception("no lease on kickoff");
    await new AgentRunner(p).RunStepAsync(l1, default);
    throw new Exception("expected hard kill");
}
var executionId=File.ReadAllText(args[2]);
using var w2=new Worker(p,"lab2"){LeaseDuration=TimeSpan.FromSeconds(4)};
var model = new ScriptedModel();
p.ModelAdapterFactory = _ => model;
model.Then(ScriptedModel.Text("synthetic done"));
int steps = 0;
for(var i=0;i<40&&steps==0;i++){steps=await w2.DrainAsync();if(steps==0)await Task.Delay(200);}
var result=p.Db.Read(c=>Db.Row(c,null,"SELECT state,result,step FROM executions WHERE id=$i",("$i",executionId)));
var orgs=p.Db.Read(c=>Convert.ToInt64(Db.Scalar(c,null,"SELECT COUNT(*) FROM organizations WHERE name='Synthetic recovered output'")));
Console.WriteLine($"state={result["state"]} result={result["result"]} model_steps={result["step"]} scripted_calls_after_restart={model.Calls.Count} orgs={orgs}");
return steps>0 && result["state"]?.ToString()=="completed" && orgs==1 ? 0 : 1;
