using System.Text.Json.Nodes;
using Institution.Core;
using Institution.Core.Integration;

namespace Institution.Tests;

/// <summary>
/// Mai follows a write profile as data. These tests use a deliberately different, neutral profile (other record type, revision domain,
/// separator, suffix and reserved area) so that any convention hardcoded in Mai code would make them fail.
/// </summary>
public class WriteProfileTests
{
    internal const string Neutral = """
    {
      "$schema": "./eco-sync-write-profile.v1.schema.json",
      "profile": "demo.entry-write", "version": "2.3.4", "wire": "eco-sync/v1", "provider": "demo", "recordType": "demo.entry",
      "contentHash": { "algorithm": "sha256", "encoding": "hex-lowercase", "input": "utf8-body" },
      "revision": { "algorithm": "sha256", "encoding": "hex-lowercase", "domain": "demo-rev-v9", "separator": "|", "parts": ["contentHash", "path"] },
      "key": { "source": "path" },
      "path": { "maxLength": 40, "separator": "/", "requiredSuffix": ".txt", "reservedPrefixes": ["_sys/", "tmp/"],
        "rules": ["length", "relative", "separator", "emptySegments", "dotSegments", "controlCharacters", "paddedSegments", "requiredSuffix", "reservedPrefixes"],
        "enforcedByReader": ["length"] },
      "grant": { "scope": "space", "access": "read-write", "pathPrefix": "required" }
    }
    """;

    [Fact]
    public void Revision_record_type_and_paths_come_from_the_profile()
    {
        var p = WriteProfile.Parse(Neutral);
        Assert.Equal("demo.entry", p.RecordType);
        var h = p.ContentHash("abc");
        Assert.Equal(WriteProfile.Sha256Hex("demo-rev-v9|" + h + "|a/b.txt"), p.Revision("a/b.txt", h));
        Assert.Null(p.PathProblem("a/b.txt"));
        Assert.Equal("path is empty or longer than 40", p.PathProblem(new string('a', 40) + ".txt"));
        Assert.Contains("a note path ends in .txt", p.PathProblem("a/b.md"));
        Assert.Contains("reserved area", p.PathProblem("tmp/x.txt"));
        Assert.Null(p.PathProblem(".hidden/x.txt"));          // reserved areas are the profile's, not Mai's
        Assert.Null(p.PrefixProblem("Mai/"));
        Assert.NotNull(p.PrefixProblem("Mai"));
        Assert.NotNull(p.PrefixProblem("_sys/"));
    }

    [Theory]
    [InlineData("""{"wire":"eco-sync/v2"}""")]
    [InlineData("not json")]
    [InlineData("[]")]
    public void A_profile_that_cannot_be_followed_is_refused(string json) => Assert.ThrowsAny<Exception>(() => WriteProfile.Parse(json));

    [Fact]
    public void An_unknown_path_rule_is_refused_instead_of_silently_ignored()
    {
        var j = JsonNode.Parse(Neutral)!;
        j["path"]!["rules"]!.AsArray().Add("somethingNew");
        Assert.Throws<InvalidDataException>(() => WriteProfile.Parse(j.ToJsonString()));
    }

    [Fact]
    public void Without_a_profile_no_link_and_no_note_can_be_made()
    {
        using var t = new Inst();
        t.P.EcoSyncProfile = null;
        var org = t.Org("Casa");
        Ex.Throws(() => t.Do("numa.links.create", new() { ["organization_id"] = org, ["base_url"] = "http://127.0.0.1:1/", ["space"] = "s", ["secret_ref"] = "x" }), "profile_missing");
    }

    [Fact]
    public void The_designated_folder_is_checked_with_the_profile()
    {
        using var t = new Inst();
        t.P.EcoSyncProfile = WriteProfile.Parse(Neutral);
        var org = t.Org("Casa");
        JsonObject Link(string prefix) => new() { ["organization_id"] = org, ["base_url"] = "http://127.0.0.1:1/", ["space"] = "s", ["secret_ref"] = "x", ["path_prefix"] = prefix };
        Ex.Throws(() => t.Do("numa.links.create", Link("tmp/")), "invalid_argument");
        Ex.Throws(() => t.Do("numa.links.create", Link("Mai")), "invalid_argument");
        Assert.NotNull(t.Id("numa.links.create", Link("Mai/")));
    }
}
