using System.Text.Json.Nodes;
using Institution.Core.Integration;

namespace Institution.Tests;

/// <summary>REVISAO-ADVERSARIAL-1 (same-family review, not the independent review of protocol 10.5).</summary>
public class ReviewAdversarial1Tests
{
    [Fact]
    public void AReservedAreaOfAProfileIsReservedInAnyCase()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "ecosystem.json"))) dir = dir.Parent;
        var json = File.ReadAllText(Path.Combine(dir!.FullName, "platform/eco-sync/profiles/numa-note.write-profile.v1.json"));
        var reserved = ((JsonObject)JsonNode.Parse(json)!)["path"]!["reservedPrefixes"]![0]!.GetValue<string>();
        var p = WriteProfile.Parse(json);
        Assert.NotNull(p.PathProblem(reserved + "x.md"));
        Assert.NotNull(p.PathProblem(reserved.ToUpperInvariant() + "x.md"));
        Assert.NotNull(p.PrefixProblem(reserved.ToUpperInvariant()));
    }
}
