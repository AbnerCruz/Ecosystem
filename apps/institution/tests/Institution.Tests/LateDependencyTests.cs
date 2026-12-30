using System.Text.Json.Nodes;
using Institution.Core.Storage;

namespace Institution.Tests;

public sealed class LateDependencyTests
{
    [Theory]
    [InlineData("accept")]
    [InlineData("replace")]
    [InlineData("reject")]
    [InlineData("cancel")]
    public void Review_respects_a_new_dependency_from_another_team(string action)
    {
        using var t = new Inst();
        var design = t.Org("Design");
        var editorial = t.Org("Editorial");
        var author = t.Id("agents.create", new() { ["name"] = "Arte", ["home_org_id"] = design,
            ["activation"] = new JsonObject { ["on_mission"] = false } });
        var work = t.Id("missions.create", new() { ["title"] = "Capa", ["organization_id"] = design,
            ["assignee_id"] = author, ["requires_human_acceptance"] = true });
        var next = t.Id("missions.create", new() { ["title"] = "Publicar", ["organization_id"] = design,
            ["depends_on"] = new JsonArray(work) });
        var check = t.Id("missions.create", new() { ["title"] = "Créditos", ["organization_id"] = editorial });
        JsonNode Read(string id) => t.Do("missions.get", new() { ["id"] = id })!;
        void Submit(string result) => t.Do("missions.submit", new() { ["id"] = work, ["result"] = result }, t.As(author));
        void Review(string decision) => t.Do("missions.review", new() { ["id"] = work, ["decision"] = decision, ["feedback"] = "Créditos" });

        Submit("Capa original");
        t.Do("missions.add_dependency", new() { ["id"] = work, ["depends_on"] = check });
        if (action == "cancel") t.Do("missions.cancel", new() { ["id"] = check });
        var before = Read(work);
        if (action == "reject")
        {
            Review("reject");
            Assert.Equal("waiting_dependency", Read(work)["state"]!.ToString());
        }
        else
        {
            if (action == "replace") Ex.Throws(() => Submit("Outra capa"), "invalid_transition");
            else Ex.Throws(() => Review("accept"), "invalid_transition");
            Assert.True(JsonNode.DeepEquals(before, Read(work)));
        }
        Assert.Equal("Capa original", Read(work)["result"]!.ToString());
        Assert.Equal("waiting_dependency", Read(next)["state"]!.ToString());
        Assert.Equal(0L, t.P.Db.Read(c => Db.Scalar(c, null, "SELECT COUNT(*) FROM jobs WHERE state != 'waiting'")));
        if (action == "cancel") return;

        t.Do("missions.submit", new() { ["id"] = check, ["result"] = "Créditos conferidos" });
        if (action == "reject")
        {
            Assert.Equal("Créditos", t.P.Db.Read(c => Db.Scalar(c, null,
                "SELECT json_extract(payload,'$.note') FROM events WHERE subject_id=$id AND type='mission.in_progress'", ("$id", work))));
            Assert.Equal("Créditos", t.P.Db.Read(c => Db.Scalar(c, null,
                "SELECT json_extract(checkpoint,'$.input.feedback') FROM executions WHERE mission_id=$id AND trigger='mission.rejected'", ("$id", work))));
            Submit("Capa corrigida");
        }
        Assert.Equal("review", Read(work)["state"]!.ToString());
        Review("accept");
        Assert.Equal("done", Read(work)["state"]!.ToString());
        Assert.Equal("open", Read(next)["state"]!.ToString());
        Ex.Throws(() => t.Do("missions.add_dependency", new() { ["id"] = work, ["depends_on"] = next }), "invalid_transition");
    }
}
