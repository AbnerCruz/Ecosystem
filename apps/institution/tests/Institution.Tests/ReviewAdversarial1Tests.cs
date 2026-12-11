using Institution.Core.Integration;

namespace Institution.Tests;

/// <summary>REVISAO-ADVERSARIAL-1 (same-family review, not the independent review of protocol 10.5).</summary>
public class ReviewAdversarial1Tests
{
    [Fact]
    public void TheReservedAreaOfTheNumaProfileIsReservedInAnyCase()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "ecosystem.json"))) dir = dir.Parent;
        var p = WriteProfile.Load(Path.Combine(dir!.FullName, "platform/eco-sync/profiles/numa-note.write-profile.v1.json"));
        Assert.NotNull(p.PathProblem(".urbe/x.md"));
        Assert.NotNull(p.PathProblem(".URBE/x.md"));
        Assert.NotNull(p.PrefixProblem(".Urbe/"));
    }
}
