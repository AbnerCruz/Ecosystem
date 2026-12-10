using System.Text;
using Urbe.Core;

namespace Urbe.Core.Tests;

/// <summary>
/// NUM-R21 / lab finding F1: a note renamed AND edited outside the app while it was closed. The exact fingerprint no
/// longer matches, so identity is recovered only when it is unambiguous and the text is clearly the same note; in every
/// other case the new note keeps a new id and the opening says so (never an invented identity, dossier 08:49).
/// </summary>
public sealed class LegacyIdentitySimilarityTests
{
    private static string Body(string tag, int lines = 12) =>
        string.Join("\n", Enumerable.Range(1, lines).Select(i => $"{tag} linha {i} com texto suficiente para ser única")) + "\n";

    private static VaultIdentityState Sidecar(params (string Id, string Path, string Content)[] notes) =>
        VaultIdentity.Build(notes.Select(n => new VaultWriteDocument(n.Id, n.Path, n.Content)), null, DateTimeOffset.UtcNow);

    [Fact]
    public void RenamePlusSmallEdit_IsRecoveredWhenUnambiguous()
    {
        var original = Body("alfa");
        var identity = Sidecar(("id-alfa", "Alfa.md", original), ("id-beta", "Beta.md", Body("beta")));
        var items = new List<LegacyIdentity.Item>
        {
            new("Beta.md", Body("beta"), "id-beta"),
            new("Epsilon.md", original + "uma linha acrescentada fora do app\n", null)
        };

        var result = LegacyIdentity.Reconcile(items, identity);

        Assert.Equal("id-alfa", items[1].Id);
        var similar = Assert.Single(result.SimilarRenames);
        Assert.Equal(new IdentityRename("id-alfa", "Alfa.md", "Epsilon.md"), similar);
        Assert.Empty(result.Renames);
        Assert.Empty(result.Unpaired);
    }

    [Fact]
    public void RenamePlusEditThatChangesMostOfTheText_IsNotRecovered_AndIsReported()
    {
        var identity = Sidecar(("id-alfa", "Alfa.md", Body("alfa")));
        var items = new List<LegacyIdentity.Item> { new("Outra.md", Body("outra"), null) };

        var result = LegacyIdentity.Reconcile(items, identity);

        Assert.Null(items[0].Id);
        Assert.Empty(result.SimilarRenames);
        var unpaired = Assert.Single(result.Unpaired);
        Assert.Equal("Outra.md", unpaired);
    }

    [Fact]
    public void TwoSimilarCandidates_AreAmbiguous_NoIdentityIsInvented()
    {
        var a = Body("mesmo");
        var identity = Sidecar(("id-1", "Um.md", a), ("id-2", "Dois.md", a + "diferença do dois\n"));
        // both appeared edited, both resemble both vanished notes
        var items = new List<LegacyIdentity.Item>
        {
            new("X.md", a + "edição x\n", null),
            new("Y.md", a + "edição y\n", null)
        };

        var result = LegacyIdentity.Reconcile(items, identity);

        Assert.All(items, i => Assert.Null(i.Id));
        Assert.Empty(result.SimilarRenames);
        Assert.Equal(2, result.Unpaired.Count);
    }

    [Fact]
    public void OneVanishedTwoSimilarAppeared_IsAmbiguous()
    {
        var a = Body("copia");
        var identity = Sidecar(("id-1", "Origem.md", a));
        var items = new List<LegacyIdentity.Item>
        {
            new("Copia A.md", a + "a\n", null),
            new("Copia B.md", a + "b\n", null)
        };

        var result = LegacyIdentity.Reconcile(items, identity);

        Assert.All(items, i => Assert.Null(i.Id));
        Assert.Empty(result.SimilarRenames);
        Assert.Equal(2, result.Unpaired.Count);
    }

    [Fact]
    public void TinyNotes_AreNeverMatchedBySimilarity()
    {
        var identity = Sidecar(("id-1", "Curta.md", "# Titulo\numa linha\n"));
        var items = new List<LegacyIdentity.Item> { new("Curta2.md", "# Titulo\numa linha\noutra\n", null) };

        var result = LegacyIdentity.Reconcile(items, identity);

        Assert.Null(items[0].Id);
        Assert.Empty(result.SimilarRenames);
        Assert.Single(result.Unpaired);
    }

    [Fact]
    public void SidecarWrittenBeforeTheSketch_StillWorks_ButOnlyReports()
    {
        var original = Body("alfa");
        var old = new VaultIdentityState(new Dictionary<string, VaultIdentityEntry>
        {
            ["id-alfa"] = new("Alfa.md", VaultIdentity.Fingerprint(original), "2026-01-01T00:00:00.000Z")
        });
        var items = new List<LegacyIdentity.Item> { new("Epsilon.md", original + "mais uma\n", null) };

        var result = LegacyIdentity.Reconcile(items, old);

        Assert.Null(items[0].Id);
        Assert.Single(result.Unpaired);
    }

    [Fact]
    public void ExactRename_StillWins_AndIsNotCountedAsSimilar()
    {
        var original = Body("alfa");
        var identity = Sidecar(("id-alfa", "Alfa.md", original));
        var items = new List<LegacyIdentity.Item> { new("Delta.md", original, null) };

        var result = LegacyIdentity.Reconcile(items, identity);

        Assert.Equal("id-alfa", items[0].Id);
        Assert.Single(result.Renames);
        Assert.Empty(result.SimilarRenames);
        Assert.Empty(result.Unpaired);
    }

    [Fact]
    public void SketchRoundTripsThroughTheSidecar_AndOldSidecarsParse()
    {
        var identity = Sidecar(("id-alfa", "Alfa.md", Body("alfa")));
        var bytes = VaultIdentity.Serialize(identity);
        var back = VaultIdentity.Parse(bytes, out _)!;
        Assert.Equal(identity.Documents["id-alfa"], back.Documents["id-alfa"]);
        Assert.NotEmpty(back.Documents["id-alfa"].Lines);

        var legacy = Encoding.UTF8.GetBytes("{\"version\":1,\"docs\":{\"x\":{\"path\":\"A.md\",\"fingerprint\":\"f\",\"seen\":\"s\"}}}");
        Assert.Equal("", VaultIdentity.Parse(legacy, out _)!.Documents["x"].Lines);
    }
}
