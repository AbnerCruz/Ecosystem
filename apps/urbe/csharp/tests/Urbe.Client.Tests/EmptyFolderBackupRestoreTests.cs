using System.Text;
using Urbe.Client;
using Urbe.Core;

namespace Urbe.Client.Tests;

/// <summary>NUM-R23.11 (lab finding F2) on the real folder host: backup of a vault with an empty folder, restore into a new folder.</summary>
public sealed class EmptyFolderBackupRestoreTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static async Task<FolderVaultStorage> Pick(string vault, string app)
    {
        var storage = new FolderVaultStorage(_ => Task.FromResult<string?>(vault), Path.Combine(app, "sel.json"));
        Assert.NotNull(await storage.PickAsync(Token));
        return storage;
    }

    [Fact]
    public async Task ImporterEnsureFolder_CreatesEmptyFolder_AndRefusesEscape()
    {
        var dir = Path.Combine(Path.GetTempPath(), "urbe-ensure-" + Guid.NewGuid().ToString("N"));
        var vault = Path.Combine(dir, "vault");
        Directory.CreateDirectory(vault);
        try
        {
            var storage = await Pick(vault, Path.Combine(dir, "app"));
            var importer = storage.ImportStorage!;
            await using (await importer.AcquireExclusiveAsync(Token))
            {
                await importer.EnsureFolderAsync("Vazia/Fundo", Token);
                await importer.EnsureFolderAsync("Vazia/Fundo", Token); // idempotent
                await Assert.ThrowsAsync<InvalidDataException>(async () => await importer.EnsureFolderAsync("../fora", Token));
            }
            Assert.True(Directory.Exists(Path.Combine(vault, "Vazia", "Fundo")));
            Assert.False(Directory.Exists(Path.Combine(dir, "fora")));
            Assert.Equal(["Vazia", "Vazia/Fundo"], (await storage.ListFolderPathsAsync(Token))!.OrderBy(f => f, StringComparer.Ordinal).ToArray());
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    [Fact]
    public async Task EmptyFolder_SurvivesExportAndRestoreIntoANewFolder_AndStaysInTheRecord()
    {
        var dir = Path.Combine(Path.GetTempPath(), "urbe-f2-" + Guid.NewGuid().ToString("N"));
        var source = Path.Combine(dir, "origem");
        var target = Path.Combine(dir, "destino");
        Directory.CreateDirectory(Path.Combine(source, "PastaVazia", "Sub"));
        File.WriteAllText(Path.Combine(source, "Nota.md"), "# Nota\n");
        try
        {
            var from = await Pick(source, Path.Combine(dir, "app1"));
            var snapshot = await from.ReloadAsync(Token);
            var files = await from.ReadAllFilesAsync(Token);
            var folders = await from.ListFolderPathsAsync(Token);
            Assert.Contains("PastaVazia/Sub", folders!);

            // what MainView.ExportAsync does
            var record = NoteLibrary.Open([("Nota.md", "# Nota\n", "id-nota")], null, null, diskFolders: folders).Serialize();
            var all = files.Append(new VaultFile(NoteLibrary.Path, Encoding.UTF8.GetBytes(record))).ToList();
            var zip = VaultArchive.Export(all, new VaultArchiveExportOptions { Folders = folders });

            Directory.CreateDirectory(target);
            var to = await Pick(target, Path.Combine(dir, "app2"));
            var inspection = await ImportPipeline.InspectAsync(
                new ImportSelection([new ImportSource("Urbe-vault.zip", _ => ValueTask.FromResult<Stream>(new MemoryStream(zip.Bytes.ToArray())))]), cancellationToken: Token);
            var current = VaultReader.Read([]);
            var plan = ImportPipeline.Plan(inspection, current, ImportTransaction.Revision([]));
            await ImportPipeline.ExecuteAsync(plan, new ImportTransaction(to.ImportStorage!), Token);

            Assert.True(Directory.Exists(Path.Combine(target, "PastaVazia", "Sub")));
            Assert.Equal("# Nota\n", File.ReadAllText(Path.Combine(target, "Nota.md")));

            // reopening: the folder is on disk, listed, kept by the library and by the next notas.json
            var reopened = await Pick(target, Path.Combine(dir, "app3"));
            var disk = await reopened.ListFolderPathsAsync(Token);
            var restoredRecord = Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(target, ".urbe", "notas.json")));
            var library = NoteLibrary.Open([("Nota.md", "# Nota\n", "id-nota")], restoredRecord, null, diskFolders: disk);
            Assert.Contains("PastaVazia/Sub", library.Folders);
            Assert.Empty(library.DroppedFolders);
            Assert.Contains("PastaVazia/Sub", library.Serialize());
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }
}
