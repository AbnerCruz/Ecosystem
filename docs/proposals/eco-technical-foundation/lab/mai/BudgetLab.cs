using System;
using System.Linq;
using System.Text.Json.Nodes;
using Institution.Tests;
using var t = new Inst();
var a=t.Agent("synthetic");
var argsAccount = new JsonObject{["scope"]="agent:"+a,["unit"]="tokens",["amount"]="10000",["hard"]=true};
var toHold=t.Id("resources.create_account",argsAccount);
t.Id("resources.create_account",new(){["scope"]="instance",["unit"]="tokens",["amount"]="1",["hard"]=true});
var e=t.Do("executions.start",new(){["agent_id"]=a,["prompt"]="synthetic accounting"})["execution_id"].ToString();
await t.Drain();
var reserved=((JsonArray)t.Do("resources.list",new())).Single(x=>x["id"].ToString()==toHold)["reserved"].ToString();
var w=t.Exec(e)["wait_reason"];
Console.WriteLine($"wait={w} scripted_calls={t.Model.Calls.Count} reserved={reserved}");
if (t.Model.Calls.Count != 0 || w?.ToString().StartsWith("budget_insufficient", StringComparison.Ordinal) != true)
    return 2;
if (!decimal.TryParse(reserved, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var held)
    || held < 0)
    return 2;
return held == 0 ? 0 : 42;
