using Xunit;
using Urbe.Client;
namespace Urbe.Client.Tests;
public sealed class ManagedNumaFolderTests
{
    [Fact]
    public void AcceptsOpaqueReturnedChild()
    {
        var entries = new List<ManagedNumaFolder.Entry> { new("unrelated", "Documentos", true) };
        var child = ManagedNumaFolder.CreateFresh(() => entries, name =>
        { entries.Add(new("opaque:aa/xyz", name, true)); return "opaque:aa/xyz"; }, "Numa");
        Assert.Equal(child, ManagedNumaFolder.Confirm(entries, child.Id, "Numa"));
    }
    [Theory]
    [InlineData("Numa", false)]
    [InlineData("NUMA", true)]
    public void ExistingFolderOrFileNeverAdopted(string name, bool directory)
    {
        var writes = 0;
        Assert.Throws<IOException>(() => ManagedNumaFolder.CreateFresh(() => [new("unknown", name, directory)],
            _ => { writes++; return "new"; }, "Numa"));
        Assert.Equal(0, writes);
    }
    [Theory]
    [InlineData("Numa (1)", "created", "created", true)]
    [InlineData("Numa", "other", "created", true)]
    [InlineData("Numa", "created", "created", false)]
    public void ProviderAliasFailsClosed(string name, string id, string returned, bool directory)
    {
        var entries = new List<ManagedNumaFolder.Entry>();
        Assert.Throws<IOException>(() => ManagedNumaFolder.CreateFresh(() => entries, _ =>
        { entries.Add(new(id, name, directory)); return returned; }, "Numa"));
    }
    [Fact]
    public void ProviderReturningExistingSiblingFailsClosed()
    {
        var entries = new List<ManagedNumaFolder.Entry> { new("same", "Outro", true) };
        Assert.Throws<IOException>(() => ManagedNumaFolder.CreateFresh(() => entries, name => { entries.Add(new("same", name, true)); return "same"; }, "Numa"));
        Assert.Throws<IOException>(() => ManagedNumaFolder.Confirm(entries, "same", "Numa"));
    }
    [Fact]
    public void RestoreRejectsReplacementWithSameName() =>
        Assert.Throws<IOException>(() => ManagedNumaFolder.Confirm([new("replacement", "Numa", true)], "old", "Numa"));
}
