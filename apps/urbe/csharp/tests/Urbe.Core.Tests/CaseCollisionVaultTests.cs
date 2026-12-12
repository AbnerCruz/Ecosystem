using System.Text;
using Urbe.Core;

namespace Urbe.Core.Tests;

/// <summary>
/// Lab finding F3 (NUM-R21.7): a vault with Dup.md and dup.md used to be refused whole. It now opens, both files are
/// readable and reported, and any whole-vault or single-file write that touches the pair is refused with a clear message.
/// Nothing is ever renamed or deleted.
/// </summary>
public sealed class CaseCollisionVaultTests
{
    private static VaultFile Text(string path, string text) => new(path, Encoding.UTF8.GetBytes(text));

    private static VaultSnapshot Open(params VaultFile[] files) => VaultReader.Read(files);

    [Fact]
    public void ACaseCollision_OpensWithBothFilesReadable_AndIsReported()
    {
        var snapshot = Open(Text("Dup.md", "maiúscula"), Text("dup.md", "minúscula"), Text("Outra.md", "x"));

        Assert.Equal([["Dup.md", "dup.md"]], snapshot.CaseCollisions.Select(g => g.ToArray()).ToArray());
        Assert.Equal(["Dup.md", "Outra.md", "dup.md"], snapshot.Documents.Select(d => d.Path).ToArray());
        Assert.Equal("maiúscula", snapshot.Documents.Single(d => d.Path == "Dup.md").Text);
        Assert.Equal("minúscula", snapshot.Documents.Single(d => d.Path == "dup.md").Text);
        Assert.Equal(3, snapshot.Documents.Select(d => d.Id).Distinct().Count());
        Assert.True(snapshot.IsCaseCollision("DUP.md"));
        Assert.False(snapshot.IsCaseCollision("Outra.md"));
    }

    [Fact]
    public void TheReportDoesNotDependOnTheOrderOfTheFiles()
    {
        var a = Open(Text("dup.md", "b"), Text("Dup.md", "a"));
        var b = Open(Text("Dup.md", "a"), Text("dup.md", "b"));
        Assert.Equal(a.CaseCollisions.Select(g => string.Join("|", g)), b.CaseCollisions.Select(g => string.Join("|", g)));
        Assert.Equal(a.Files.Single().Value.Path, b.Files.Single().Value.Path);
    }

    [Fact]
    public void ThreeVariants_AreOneGroup()
    {
        var snapshot = Open(Text("A.md", "1"), Text("a.md", "2"), Text("A.MD", "3"));
        var group = Assert.Single(snapshot.CaseCollisions);
        Assert.Equal(["A.MD", "A.md", "a.md"], group.ToArray());
        Assert.Equal(3, snapshot.Documents.Count);
    }

    [Fact]
    public void WithoutACollision_NothingIsReported()
    {
        Assert.Empty(Open(Text("A.md", "1"), Text("B.md", "2")).CaseCollisions);
    }

    [Fact]
    public void TheSameExactPathTwice_StillFails()
    {
        Assert.Throws<InvalidDataException>(() => Open(Text("A.md", "1"), Text("A.md", "2")));
    }

    [Fact]
    public void SingleFileWrite_ToAnyFileOfThePair_IsRefusedWithAClearMessage()
    {
        var files = new[] { Text("Dup.md", "a"), Text("dup.md", "b"), Text("Outra.md", "x") };
        var snapshot = VaultReader.Read(files);
        foreach (var target in new[] { "Dup.md", "dup.md", "DUP.md" })
        {
            var e = Assert.Throws<VaultCaseCollisionException>(() => VaultWriter.PlanOne(files, snapshot, target, "novo"));
            Assert.Contains("só diferem pela caixa", e.Message);
            Assert.Contains("Dup.md", e.Message);
            Assert.Contains("dup.md", e.Message);
        }
        // a note outside the pair is still written, byte for byte
        Assert.Equal("novo", Encoding.UTF8.GetString(VaultWriter.PlanOne(files, snapshot, "Outra.md", "novo")!));
    }

    [Fact]
    public void WholeVaultPlan_IsRefused_AndNothingIsPlanned()
    {
        var files = new[] { Text("Dup.md", "a"), Text("dup.md", "b") };
        var request = new VaultWriteRequest
        {
            Files = files,
            Documents = [new VaultWriteDocument("doc_1", "Dup.md", "a")],
            AppVersion = "test",
            Now = DateTimeOffset.UnixEpoch
        };
        Assert.Throws<VaultCaseCollisionException>(() => VaultWriter.Plan(request));
    }
}
