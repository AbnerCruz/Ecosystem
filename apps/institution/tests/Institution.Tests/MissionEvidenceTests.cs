using System.Text.Json.Nodes;
using Institution.Core.Storage;

namespace Institution.Tests;

public sealed class MissionEvidenceTests
{
    [Fact]
    public void Evidence_tracks_mission_scope_and_current_membership()
    {
        using var t = new Inst();
        var a = t.Org("Design");
        var b = t.Org("Editorial");
        var author = t.Id("agents.create", new() { ["name"]="Revisora", ["home_org_id"]=b,
            ["activation"]=new JsonObject { ["on_mission"]=false } });
        var seat = t.Id("memberships.add", new() { ["principal_id"]=author, ["organization_id"]=a });
        string Work(string org) => t.Id("missions.create", new() { ["title"]="Revisar", ["organization_id"]=org,
            ["assignee_id"]=author, ["requires_evidence"]=true, ["requires_human_acceptance"]=true });
        var original = Work(a);
        var other = Work(b);
        var shared = t.Id("artifacts.create", new() { ["name"]="Roteiro", ["organization_id"]=a, ["content"]="Versão 1" });
        var file = t.Id("artifacts.create", new() { ["name"]="Capa", ["mission_id"]=original, ["content"]="Capa 1" });
        JsonObject Args(string mission, string reference) => new() { ["id"]=mission, ["result"]="Conferido",
            ["evidence"]=new JsonArray(reference) };
        var writer = t.As(author);
        Ex.Throws(() => t.Do("missions.submit", Args(other, file), writer), "invalid_evidence");
        var receipt = t.P.Execute(writer, "missions.submit", Args(original, shared), "delivery-1");
        t.Do("memberships.remove", new() { ["id"]=seat });
        Ex.Throws(() => t.Do("artifacts.read", new() { ["id"]=shared }, writer), "forbidden");
        Ex.Throws(() => t.Do("missions.submit", Args(original, shared), writer), "invalid_evidence");
        var replay = t.P.Execute(writer, "missions.submit", Args(original, shared), "delivery-1")!;
        Assert.Equal(receipt!["version"]!.ToString(), replay["version"]!.ToString());
        Assert.DoesNotContain(shared, replay.ToJsonString());
        Assert.DoesNotContain(shared, t.Do("missions.get", new() { ["id"]=original }, writer)!.ToJsonString());
        Assert.Contains(shared, t.Do("missions.get", new() { ["id"]=original })!.ToJsonString());
        Assert.Equal("review", t.Do("missions.get", new() { ["id"]=original })!["state"]!.ToString());
        Assert.Equal("ready", t.Do("missions.get", new() { ["id"]=other })!["state"]!.ToString());
        t.Do("missions.submit", Args(original, file), writer);
        Assert.Equal("done", t.Do("missions.review", new() { ["id"]=original, ["decision"]="accept" })!["state"]!.ToString());
        Assert.Equal(0L, t.P.Db.Read(c => Db.Scalar(c, null, "SELECT COUNT(*) FROM jobs")));
    }
}
