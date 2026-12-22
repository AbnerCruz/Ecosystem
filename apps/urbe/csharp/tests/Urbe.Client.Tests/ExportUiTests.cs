using System.IO.Compression;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Urbe.Client;
using Urbe.Core;
using Urbe.Core.Data.Typed;

namespace Urbe.Client.Tests;

/// <summary>app.js exportarVault from Configurações and Notas ⋯: "Exportar tudo (.zip)" against a real folder vault.</summary>
public sealed partial class HeadlessUiTests
{
    [Fact]
    public async Task Export_ZipsTheWholeVaultLikeTheOriginal() =>
        Assert.True(await Session.Dispatch(ExportScenario, CancellationToken.None));

    [Fact]
    public async Task Export_IncludesPersistedTablesWithoutOpeningTheTablePanel() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "urbe-backup-" + Guid.NewGuid().ToString("N"));
            var vault = Path.Combine(dir, "Origem");
            Directory.CreateDirectory(vault);
            const string note = "@PersonagemA = Claudio\n";
            File.WriteAllText(Path.Combine(vault, "Personagens.md"), note);
            byte[] attachment = [0, 1, 255, 128, 42];
            File.WriteAllBytes(Path.Combine(vault, "imagem__MACOSX.png"), attachment);
            var typedRoot = MainView.TypedDataFolder;
            var statePath = UrbeApp.LocalStatePath;
            MainView.TypedDataFolder = Path.Combine(dir, "typed");
            UrbeApp.LocalStatePath = Path.Combine(dir, "app", "state.json");
            try
            {
                var (view, window) = await OpenSemanticVaultAsync(dir, vault);
                view.ShowTypedData();
                var table = view.TypedDataPanel!.Table;
                Assert.True(table.CreateTable("Estoque", "Item:texto"), table.Error);
                Assert.True(table.AddRow(new Dictionary<string, string> { ["Item"] = "Parafuso" }), table.Error);
                var source = (ITypedDataStore)typeof(MainView).GetField("_typedStore",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(view)!;
                source.Commit([DataOp.Migrate("Estoque", 1, [
                    new(MigrationKind.AddField, new FieldDef("Status", FieldKind.Text, Required: true, Default: "novo"))])]);
                var canonical = source.ExportCanonical();
                window.Close();
                var log = Directory.GetFiles(MainView.TypedDataFolder, "data.log", SearchOption.AllDirectories).Single();
                var before = File.ReadAllBytes(log);

                var (reopened, exportWindow) = await OpenSemanticVaultAsync(dir, vault);
                Assert.Null(reopened.TypedDataPanel);
                byte[]? zip = null;
                reopened.SaveExport = bytes => { zip = bytes; return Task.FromResult<bool?>(true); };
                await reopened.ExportAsync();
                Assert.Null(reopened.TypedDataPanel);

                Assert.NotNull(zip);
                var selection = new ImportSelection([new ImportSource("backup.zip",
                    _ => ValueTask.FromResult<Stream>(new MemoryStream(zip)))]);
                var error = await Assert.ThrowsAsync<InvalidDataException>(async () => await ImportPipeline.InspectAsync(selection, cancellationToken: TestContext.Current.CancellationToken));
                Assert.Contains("Guarde o backup completo", error.Message);

                var backupPath = Path.Combine(dir, "backup.zip");
                File.WriteAllBytes(backupPath, zip);
                selection = new ImportSelection([new ImportSource("backup.zip",
                    _ => ValueTask.FromResult<Stream>(File.OpenRead(backupPath)))]);
                reopened.ImportPicker = _ => Task.FromResult<ImportSelection?>(selection);
                var restoreVault = Path.Combine(dir, "Numa restaurado");
                async Task<Task> StartRestore()
                {
                    var flow = reopened.ImportAsync();
                    await UntilDialogSays(reopened, "O que deseja importar?");
                    ClickButtonWithText(reopened.Dialogs, "Restaurar em nova pasta");
                    return flow;
                }

                // P25 local recovery: a modified companion must fail before even asking for a target.
                var damaged = Path.Combine(dir, "danificado.zip");
                File.Copy(backupPath, damaged);
                using (var archive = ZipFile.Open(damaged, ZipArchiveMode.Update))
                using (var stream = archive.GetEntry(VaultArchive.TypedDataEntry)!.Open())
                    stream.WriteByte(0);
                var asked = false;
                reopened.RestoreParentPicker = () => { asked = true; return Task.FromResult<string?>(null); };
                reopened.ImportPicker = _ => Task.FromResult<ImportSelection?>(new ImportSelection([
                    new ImportSource("danificado.zip", _ => ValueTask.FromResult<Stream>(File.OpenRead(damaged)))]));
                var refused = await StartRestore();
                await UiWait.UntilAsync(() => asked || reopened.Dialogs.IsOpen || refused.IsCompleted,
                    "resultado da validação do ZIP", 5000, () => Dispatcher.UIThread.RunJobs());
                Assert.False(asked);
                await UntilDialogSays(reopened, "Não foi possível restaurar");
                ClickButtonWithText(reopened.Dialogs, "Ok");
                await refused;
                Assert.False(Directory.Exists(restoreVault));
                Assert.Equal(before, File.ReadAllBytes(log));
                reopened.ImportPicker = _ => Task.FromResult<ImportSelection?>(selection);
                reopened.RestoreParentPicker = () => Task.FromResult<string?>(vault);
                var nested = await StartRestore();
                await UntilDialogSays(reopened, "Não foi possível restaurar");
                ClickButtonWithText(reopened.Dialogs, "Ok");
                await nested;
                Assert.False(Directory.Exists(Path.Combine(vault, "Numa restaurado")));

                reopened.RestoreParentPicker = () => Task.FromResult<string?>(dir);
                var cancel = await StartRestore();
                await UntilDialogSays(reopened, "Criar cofre restaurado?");
                ClickButtonWithText(reopened.Dialogs, "Cancelar");
                await cancel;
                Assert.False(Directory.Exists(restoreVault));

                var restore = await StartRestore();
                await UntilDialogSays(reopened, "Criar cofre restaurado?");
                ClickButtonWithText(reopened.Dialogs, "Criar cópia");
                await UntilDialogSays(reopened, "Cópia criada");
                ClickButtonWithText(reopened.Dialogs, "Ok");
                await restore;
                Assert.Equal(note, File.ReadAllText(Path.Combine(restoreVault, "Personagens.md")));
                Assert.Equal(note, File.ReadAllText(Path.Combine(vault, "Personagens.md")));

                var duplicate = await StartRestore();
                await UntilDialogSays(reopened, "Não foi possível restaurar");
                ClickButtonWithText(reopened.Dialogs, "Ok");
                await duplicate;
                exportWindow.Close();

                var (copy, copiedWindow) = await OpenSemanticVaultAsync(dir, restoreVault);
                copy.ShowTypedData();
                Assert.True(copy.TypedDataPanel!.Table.Select("Estoque"));
                var store = (ITypedDataStore)typeof(MainView).GetField("_typedStore",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(copy)!;
                Assert.Equal("Parafuso", Assert.Single(store.List("Estoque")).Values["Item"]!.GetValue<string>());
                Assert.Equal(canonical, store.ExportCanonical());
                Assert.Equal(2, store.GetType("Estoque")!.Version);
                var row = Assert.Single(store.List("Estoque"));
                Assert.Equal("novo", row.Values["Status"]!.GetValue<string>());
                Assert.Equal(attachment, File.ReadAllBytes(Path.Combine(restoreVault, "imagem__MACOSX.png")));
                store.Commit([DataOp.Update("Estoque", row.Id, row.Revision,
                    new Dictionary<string, object?> { ["Status"] = "cópia" })]);
                copiedWindow.Close();
                Assert.Equal(before, File.ReadAllBytes(log));
                Assert.Equal(attachment, File.ReadAllBytes(Path.Combine(vault, "imagem__MACOSX.png")));
                Assert.Equal(zip, File.ReadAllBytes(backupPath));
                return true;
            }
            finally
            {
                MainView.TypedDataFolder = typedRoot;
                UrbeApp.LocalStatePath = statePath;
                try { Directory.Delete(dir, true); } catch (IOException) { }
            }
        }, CancellationToken.None));

    private static async Task<bool> ExportScenario()
    {
        var dir = Path.Combine(Path.GetTempPath(), "urbe-export-" + Guid.NewGuid().ToString("N"));
        var vault = Path.Combine(dir, "Minha Cidade");
        Directory.CreateDirectory(Path.Combine(vault, "Bairro"));
        Directory.CreateDirectory(Path.Combine(vault, ".urbe"));
        File.WriteAllText(Path.Combine(vault, "Casa.md"), "# Casa\n\n[[Bairro/Um]]\n");
        File.WriteAllText(Path.Combine(vault, "Bairro", "Um.md"), "# Um\n");
        File.WriteAllBytes(Path.Combine(vault, "Bairro", "foto.png"), [137, 80, 78, 71, 1, 2, 3]);
        File.WriteAllText(Path.Combine(vault, ".urbe", "journal.v2.json"), "{}");
        try
        {
            var view = new MainView(new FolderVaultStorage(_ => Task.FromResult<string?>(vault), Path.Combine(dir, "app", "sel.json")));
            var window = new Window { Width = 412, Height = 860, Content = view };
            window.Show();
            await view.OpenVaultAsync();
            await Settle(window, view);
            // v23VaultName: Disco.cidade, the vault folder's name
            Assert.Contains(view.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == "Minha Cidade");
            byte[]? zipped = null;
            view.SaveExport = bytes => { zipped = bytes; return Task.FromResult<bool?>(true); };

            static List<string?> Menu(MainView v) => v.Dialogs.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
            _ = view.ShowNotesMenuAsync();
            Dispatcher.UIThread.RunJobs();
            var notes = Menu(view);
            Assert.True(notes.IndexOf("Importar arquivos") < notes.IndexOf("Exportar tudo (.zip)")
                && notes.IndexOf("Exportar tudo (.zip)") < notes.IndexOf("Lixeira")
                && notes.IndexOf("Lixeira") < notes.IndexOf("Pasta do Numa no dispositivo"), string.Join(" / ", notes));
            window.KeyPress(Avalonia.Input.Key.Escape, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.Escape, null);
            for (int i = 0; i < 20 && view.Dialogs.IsOpen; i++) { await Task.Delay(10); Dispatcher.UIThread.RunJobs(); }

            _ = view.ShowSettingsAsync();
            Dispatcher.UIThread.RunJobs();
            Assert.Contains("Cópia de segurança das notas e tabelas de dados", Menu(view));
            window.KeyPress(Avalonia.Input.Key.Escape, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.Escape, null);
            for (int i = 0; i < 20 && view.Dialogs.IsOpen; i++) { await Task.Delay(10); Dispatcher.UIThread.RunJobs(); }

            // an unsaved edit is written before the export, like exportarVault's flush
            view.OpenNoteByPath("Casa.md");
            Dispatcher.UIThread.RunJobs();
            view.Editor.Editor.Text = "# Casa\n\nEditado.\n\n[[Bairro/Um]]\n";
            await view.ExportAsync();
            Assert.Equal("# Casa\n\nEditado.\n\n[[Bairro/Um]]\n", File.ReadAllText(Path.Combine(vault, "Casa.md")));
            Assert.NotNull(zipped);
            using var zip = new ZipArchive(new MemoryStream(zipped!));
            var names = zip.Entries.Select(e => e.FullName).ToHashSet();
            Assert.Contains("Casa.md", names);
            Assert.Contains("Bairro/Um.md", names);
            Assert.Contains("Bairro/foto.png", names);                // attachments too
            Assert.Contains("urbe-export.json", names);               // the manifest
            Assert.DoesNotContain(VaultArchive.TypedDataEntry, names);
            Assert.DoesNotContain(".urbe/journal.v2.json", names);    // never the journals
            using (var r = new StreamReader(zip.GetEntry("Casa.md")!.Open()))
                Assert.Equal("# Casa\n\nEditado.\n\n[[Bairro/Um]]\n", r.ReadToEnd());
            Assert.Contains(view.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == "Vault completo exportado.");

            // a failure says so and writes nothing
            view.SaveExport = _ => throw new IOException("disco cheio");
            await view.ExportAsync();
            Assert.Contains(view.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == "Falhou ao exportar: disco cheio");
            window.Close();
            return true;
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }
}
