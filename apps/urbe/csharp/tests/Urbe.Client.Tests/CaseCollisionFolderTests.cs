using System.Text;
using Urbe.Client;
using Urbe.Core;

namespace Urbe.Client.Tests;

/// <summary>F3 on a real folder (case-sensitive disk): opens, both readable, writes to the pair refused, user files never touched.</summary>
public sealed class CaseCollisionFolderTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("urbe-case-").FullName;
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private async Task<(FolderVaultStorage Storage, VaultSnapshot Snapshot, string Vault)> OpenAsync()
    {
        var vault = Path.Combine(_dir, "vault");
        Directory.CreateDirectory(vault);
        File.WriteAllText(Path.Combine(vault, "Dup.md"), "maiúscula");
        File.WriteAllText(Path.Combine(vault, "dup.md"), "minúscula");
        File.WriteAllText(Path.Combine(vault, "Outra.md"), "outra");
        var storage = new FolderVaultStorage(_ => Task.FromResult<string?>(vault), Path.Combine(_dir, "sel.json"));
        var snapshot = await storage.PickAsync(Token) ?? throw new InvalidOperationException();
        return (storage, snapshot, vault);
    }

    [Fact]
    public async Task TheVaultOpens_BothFilesAreReadable_AndTheCollisionIsReported()
    {
        var (_, snapshot, _) = await OpenAsync();
        Assert.Equal(["Dup.md", "dup.md"], Assert.Single(snapshot.CaseCollisions).ToArray());
        Assert.Equal("maiúscula", snapshot.Documents.Single(d => d.Path == "Dup.md").Text);
        Assert.Equal("minúscula", snapshot.Documents.Single(d => d.Path == "dup.md").Text);
    }

    [Fact]
    public async Task WritesToThePair_AreRefused_AndNothingChangesOnDisk()
    {
        var (storage, _, vault) = await OpenAsync();
        var before = Directory.GetFiles(vault, "*", SearchOption.AllDirectories).Order().Select(f => (f, File.ReadAllBytes(f))).ToList();

        foreach (var path in new[] { "Dup.md", "dup.md" })
        {
            var e = await Assert.ThrowsAsync<VaultCaseCollisionException>(() => storage.SaveExistingNoteAsync(path, "mudou", Token));
            Assert.Contains("só diferem pela caixa", e.Message);
        }
        await Assert.ThrowsAsync<IOException>(() => storage.CreateTextFileAsync("DUP.md", "x", Token)); // "Já existe um arquivo com esse nome"
        await Assert.ThrowsAsync<VaultCaseCollisionException>(() => storage.MoveTextFileAsync("dup.md", "Nova.md", Token));
        await Assert.ThrowsAsync<VaultCaseCollisionException>(() => storage.MoveTextFileAsync("Outra.md", "dup.md", Token));

        Assert.Equal(before.Select(b => b.f), Directory.GetFiles(vault, "*", SearchOption.AllDirectories).Order());
        foreach (var (f, bytes) in before) Assert.Equal(bytes, File.ReadAllBytes(f));
    }

    [Fact]
    public async Task AnotherNote_StillSaves_AndThePairIsUntouched()
    {
        var (storage, _, vault) = await OpenAsync();
        await storage.SaveExistingNoteAsync("Outra.md", "editada", Token);
        Assert.Equal("editada", File.ReadAllText(Path.Combine(vault, "Outra.md")));
        Assert.Equal("maiúscula", File.ReadAllText(Path.Combine(vault, "Dup.md")));
        Assert.Equal("minúscula", File.ReadAllText(Path.Combine(vault, "dup.md")));
        var again = await storage.ReloadAsync(Token);
        Assert.Single(again!.CaseCollisions);
    }
}
