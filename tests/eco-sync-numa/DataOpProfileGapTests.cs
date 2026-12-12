using System.Text.Json.Nodes;

namespace Ecosystem.Sync.Tests;

/// <summary>
/// Why there is no <c>numa.data.op</c> write profile yet (apps/urbe/docs/csharp/DATA.md, ADR-0055). Write profile schema v1
/// can only key a record by a note path with a required suffix and a designated folder; a typed data operation is keyed by
/// its opId. Expressing it would need a new schema, not a new profile file. These checks fail the day the schema grows
/// (then add the profile and its vectors instead of this test).
/// </summary>
public sealed class DataOpProfileGapTests
{
    private static JsonObject Schema() => (JsonObject)JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "profiles", "eco-sync-write-profile.v1.schema.json")))!;

    [Fact]
    public void SchemaV1CanKeyARecordOnlyByPath_SoAnOpIdKeyedProfileIsNotExpressible()
    {
        var props = Schema()["properties"]!.AsObject();
        Assert.Equal(["path"], props["key"]!["properties"]!["source"]!["enum"]!.AsArray().Select(n => n!.ToString()));
        Assert.Contains("path", Schema()["required"]!.AsArray().Select(n => n!.ToString()));
        Assert.Contains("requiredSuffix", props["path"]!["required"]!.AsArray().Select(n => n!.ToString()));
        Assert.Equal(["path", "contentHash"], props["revision"]!["properties"]!["parts"]!["items"]!["enum"]!.AsArray().Select(n => n!.ToString()));
    }

    [Fact]
    public void NoDataOpProfileIsPublished()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "profiles");
        Assert.DoesNotContain(Directory.GetFiles(dir, "*.write-profile.v1.json"), f => File.ReadAllText(f).Contains("numa.data.op"));
    }
}
