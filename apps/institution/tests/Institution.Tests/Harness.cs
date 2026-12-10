using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Institution.Core;
using Institution.Core.Application;
using Institution.Core.Runtime;

[assembly: CollectionBehavior(DisableTestParallelization = false)]

namespace Institution.Tests;

/// <summary>
/// SIMULATED model for deterministic contract tests. It is never evidence of real AI behaviour (A07 needs a real provider).
/// Each reply is produced by a function of the conversation so far.
/// </summary>
public sealed class ScriptedModel : IModelAdapter
{
    public readonly ConcurrentQueue<Func<JsonArray, ModelReply>> Script = new();
    public readonly List<(string model, JsonArray messages, JsonArray? tools)> Calls = [];
    public Func<ModelReply>? Fallback { get; set; }
    public AdapterCapabilities Capabilities { get; } = new(true, false, false, null, false);

    public Task<ModelReply> CompleteAsync(string model, JsonArray messages, JsonArray? tools, int maxTokens, CancellationToken ct)
    {
        lock (Calls) Calls.Add((model, (JsonArray)messages.DeepClone(), tools));
        if (Script.TryDequeue(out var f)) return Task.FromResult(f(messages));
        return Task.FromResult(Fallback?.Invoke() ?? Text("(scripted: nothing more to do)"));
    }

    public static ModelReply Text(string t) => new(new JsonObject { ["role"] = "assistant", ["content"] = t }, 100, 20, null, "stop", "scripted", 1);
    public static ModelReply Calls_(params (string tool, JsonObject args)[] calls) => new(new JsonObject
    {
        ["role"] = "assistant", ["content"] = null,
        ["tool_calls"] = new JsonArray(calls.Select((c, i) => (JsonNode)new JsonObject
        {
            ["id"] = $"call_{Guid.NewGuid():N}"[..12], ["type"] = "function",
            ["function"] = new JsonObject { ["name"] = c.tool.Replace(".", "__"), ["arguments"] = c.args.ToJsonString() },
        }).ToArray()),
    }, 200, 40, null, "tool_calls", "scripted", 1);

    public void Then(Func<JsonArray, ModelReply> f) => Script.Enqueue(f);
    public void Then(ModelReply r) => Script.Enqueue(_ => r);

    /// <summary>Last tool result content seen by the model.</summary>
    public static JsonObject LastToolResult(JsonArray messages) => JsonNode.Parse(messages.Last(m => m?["role"]?.ToString() == "tool")!["content"]!.ToString()) as JsonObject ?? new();
}

public sealed class Inst : IDisposable
{
    public string Dir { get; } = Directory.CreateTempSubdirectory("inst-test-").FullName;
    public ManualClock Clock { get; } = new(new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero));
    public Platform P { get; }
    public Actor Owner { get; }
    public string OwnerToken { get; }
    public ScriptedModel Model { get; } = new();
    public Worker W { get; }
    public string ProviderId { get; }

    public Inst()
    {
        P = new Platform(new PlatformOptions { DataDir = Dir }, Clock);
        P.PrepareInstall();
        var code = File.ReadAllText(P.InstallCodePath).Trim();
        var r = P.Bootstrap(code, "Owner", "test");
        OwnerToken = r["token"]!.ToString();
        Owner = P.Authenticate(OwnerToken)!;
        P.ModelAdapterFactory = _ => Model;
        P.EcoSyncProfile = PublishedProfile();
        ProviderId = Do("providers.create", new() { ["name"] = "scripted", ["base_url"] = "https://scripted.invalid/v1", ["default_model"] = "scripted-1", ["cost_policy"] = "declared_free" })!["id"]!.ToString();
        W = new Worker(P, "wrk_test");
    }

    /// <summary>
    /// Test convenience: the write profile as the provider published it in the monorepo (found by walking up from the test binaries),
    /// so suites that write to a real sync space follow the real profile. Product code never does this: its host configures the file.
    /// </summary>
    public static Institution.Core.Integration.WriteProfile? PublishedProfile()
    {
        for (var d = AppContext.BaseDirectory; d != null; d = Path.GetDirectoryName(d))
        {
            var f = Path.Combine(d, "platform", "eco-sync", "profiles", "numa-note.write-profile.v1.json");
            if (File.Exists(f)) return Institution.Core.Integration.WriteProfile.Load(f);
        }
        return null;
    }

    public JsonNode? Do(string cmd, JsonObject args, Actor? as_ = null) => P.Execute(as_ ?? Owner, cmd, args);
    public string Id(string cmd, JsonObject args, Actor? as_ = null) => Do(cmd, args, as_)!["id"]!.ToString();

    public string Org(string name, string? parent = null) => Id("organizations.create", new() { ["name"] = name, ["parent_id"] = parent });
    public string Agent(string name, string? home = null, params string[] tools)
        => Id("agents.create", new() { ["name"] = name, ["home_org_id"] = home, ["provider_id"] = ProviderId, ["tools"] = new JsonArray(tools.Select(t => (JsonNode)t).ToArray()) });
    public Actor As(string principal) => P.ActorFor(principal);
    public void Grant(string subject, string action, string scope, bool delegable = false, bool approval = false)
        => Do("grants.create", new() { ["subject_id"] = subject, ["action"] = action, ["scope"] = scope, ["delegable"] = delegable, ["requires_approval"] = approval });

    public Task<int> Drain(int max = 100) => W.DrainAsync(max);
    public JsonObject Exec(string id) => (JsonObject)Do("executions.log", new() { ["id"] = id })!;

    public void Dispose() { W.Dispose(); try { Directory.Delete(Dir, true); } catch { } }
}

public static class Ex
{
    public static DomainException Throws(Action a, string code)
    {
        var ex = Assert.Throws<DomainException>(a);
        Assert.Equal(code, ex.Code);
        return ex;
    }
}
