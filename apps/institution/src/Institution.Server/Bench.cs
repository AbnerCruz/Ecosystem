using System.Diagnostics;
using System.Text.Json.Nodes;
using Institution.Core;
using Institution.Core.Application;

namespace Institution.Server;

/// <summary>Reproducible local benchmark (§10.2): synthetic, clearly marked data; measures p50/p95 of CRUD/paging and RSS.</summary>
public static class Bench
{
    public static async Task<int> Run(Cli cli)
    {
        var dir = cli.DataDir;
        if (Directory.Exists(dir) && Directory.EnumerateFileSystemEntries(dir).Any()) { Console.Error.WriteLine("bench needs an empty --data directory"); return 2; }
        var p = new Platform(new PlatformOptions { DataDir = dir });
        p.PrepareInstall();
        var code = File.ReadAllText(p.InstallCodePath).Trim();
        var owner = p.Bootstrap(code, "bench-owner", "bench");
        var actor = p.Authenticate(owner["token"]!.ToString())!;
        var sw = Stopwatch.StartNew();
        var orgs = new List<string>();
        for (int i = 0; i < 100; i++)
            orgs.Add(p.Execute(actor, "organizations.create", new JsonObject { ["name"] = $"[synthetic] org {i:000}", ["parent_id"] = i >= 10 ? orgs[i % 10] : null, ["metadata"] = new JsonObject { ["synthetic"] = true } })!["id"]!.ToString());
        var agents = new List<string>();
        for (int i = 0; i < 500; i++)
            agents.Add(p.Execute(actor, "agents.create", new JsonObject { ["name"] = $"[synthetic] agent {i:000}", ["home_org_id"] = orgs[i % 100], ["activation"] = new JsonObject { ["on_message"] = false, ["on_mission"] = false } })!["id"]!.ToString());
        for (int i = 0; i < 1000; i++)
            p.Execute(actor, "missions.create", new JsonObject { ["title"] = $"[synthetic] mission {i:0000}", ["organization_id"] = orgs[i % 100], ["assignee_id"] = agents[i % 500] });
        var convs = new List<string>();
        for (int i = 0; i < 20; i++) convs.Add(p.Execute(actor, "conversations.create", new JsonObject { ["title"] = $"[synthetic] conv {i}", ["participants"] = new JsonArray(agents[i], agents[i + 1]) })!["id"]!.ToString());
        for (int i = 0; i < 10000; i++) p.Execute(actor, "messages.send", new JsonObject { ["conversation_id"] = convs[i % 20], ["body"] = $"[synthetic] message {i} lorem ipsum dolor sit amet" });
        var seed = sw.Elapsed;
        var results = new JsonObject { ["dataset"] = "synthetic: 100 orgs, 500 idle agents, 1000 missions, 10000 messages", ["seed_seconds"] = Math.Round(seed.TotalSeconds, 1) };
        void Measure(string name, int n, Func<int, JsonNode?> f)
        {
            var t = new List<double>();
            for (int i = 0; i < n; i++) { var s = Stopwatch.GetTimestamp(); f(i); t.Add(Stopwatch.GetElapsedTime(s).TotalMilliseconds); }
            t.Sort();
            results[name] = new JsonObject { ["n"] = n, ["p50_ms"] = Math.Round(t[n / 2], 2), ["p95_ms"] = Math.Round(t[(int)(n * 0.95)], 2), ["max_ms"] = Math.Round(t[^1], 2) };
        }
        Measure("organizations.list", 200, i => p.Execute(actor, "organizations.list", new JsonObject()));
        Measure("organizations.get", 200, i => p.Execute(actor, "organizations.get", new JsonObject { ["id"] = orgs[i % 100] }));
        Measure("agents.list(org)", 200, i => p.Execute(actor, "agents.list", new JsonObject { ["organization_id"] = orgs[i % 100] }));
        Measure("missions.list(open,limit 50)", 200, i => p.Execute(actor, "missions.list", new JsonObject { ["open_only"] = true, ["limit"] = 50 }));
        Measure("messages.list(page 50)", 300, i => p.Execute(actor, "messages.list", new JsonObject { ["conversation_id"] = convs[i % 20], ["before_seq"] = 400 - (i % 300), ["limit"] = 50 }));
        Measure("messages.send", 300, i => p.Execute(actor, "messages.send", new JsonObject { ["conversation_id"] = convs[i % 20], ["body"] = "[synthetic] bench" }));
        Measure("organizations.update", 200, i => p.Execute(actor, "organizations.update", new JsonObject { ["id"] = orgs[i % 100], ["description"] = "[synthetic] " + i }));
        GC.Collect(); await Task.Delay(500);
        var proc = Process.GetCurrentProcess(); proc.Refresh();
        results["rss_mib_after"] = Math.Round(proc.WorkingSet64 / 1048576.0, 1);
        results["peak_rss_mib"] = Math.Round(proc.PeakWorkingSet64 / 1048576.0, 1);
        results["db_mib"] = Math.Round(new FileInfo(Path.Combine(dir, "institution.db")).Length / 1048576.0, 1);
        results["cpus"] = Environment.ProcessorCount;
        results["os"] = System.Runtime.InteropServices.RuntimeInformation.OSDescription;
        results["arch"] = System.Runtime.InteropServices.RuntimeInformation.OSArchitecture.ToString();
        Console.WriteLine(results.ToJsonString(new() { WriteIndented = true }));
        return 0;
    }
}
