using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Urbe.Client;
using Urbe.Core;
using Urbe.Core.Data.Typed;

namespace Urbe.Client.Tests;

public sealed partial class HeadlessUiTests
{
    [Fact]
    public async Task FirstRun_RestoresBetaAsSeparateLocalCopyBeforeOpeningAnyFolder() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var dir = Directory.CreateTempSubdirectory("numa-transfer-").FullName;
            var original = Path.Combine(dir, "Beta");
            var target = Path.Combine(dir, "Destino");
            var copy = Path.Combine(target, "Numa restaurado");
            var app = Path.Combine(dir, "App");
            var selection = Path.Combine(app, "selection.json");
            var previousRoot = MainView.TypedDataFolder;
            var previousPath = UrbeApp.LocalStatePath;
            var note = "# Contagem\n\nUm item.\n"u8.ToArray();
            byte[] image = [0, 128, 255, 1];
            Directory.CreateDirectory(original);
            Directory.CreateDirectory(target);
            File.WriteAllBytes(Path.Combine(original, "Nota.md"), note);
            File.WriteAllBytes(Path.Combine(original, "imagem.png"), image);
            try
            {
                var betaTables = Path.Combine(dir, "BetaPrivate");
                byte[] snapshot;
                using (var beta = FileTypedDataStore.Open(betaTables))
                {
                    beta.Commit([DataOp.CreateType(new TypeDef("Itens", 1, [new("Nome", FieldKind.Text)])),
                        DataOp.Insert("Itens", new Dictionary<string, object?> { ["Nome"] = "Caneta" }, id: "r1")]);
                    snapshot = beta.ConsistentSnapshot();
                }
                var journal = File.ReadAllBytes(Path.Combine(betaTables, "data.log"));
                VaultFile[] files = [new("Nota.md", note), new("imagem.png", image)];
                var zip = VaultArchive.Export(files, new VaultArchiveExportOptions()).Bytes.ToArray();
                MainView.TypedDataFolder = Path.Combine(app, "tables");
                UrbeApp.LocalStatePath = Path.Combine(app, "state.json");
                var storage = new FolderVaultStorage(_ => Task.FromResult<string?>(copy), selection);
                var view = new MainView(storage) { OffersFirstRun = true };
                var window = new Window { Width = 360, Height = 760, Content = view };
                window.Show();
                await view.InitializeAsync();
                view.ImportPicker = _ => Task.FromResult<ImportSelection?>(new ImportSelection([
                    new ImportSource("Backup.zip", _ => ValueTask.FromResult<Stream>(new MemoryStream(zip)))]));
                var destination = target;
                view.RestoreParentPicker = () => Task.FromResult<string?>(destination);

                async Task Tap(string text)
                {
                    await Settle(window, view);
                    var button = view.FirstRun.GetVisualDescendants().OfType<Button>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == text);
                    Assert.True(button.IsEffectivelyVisible);
                    EditorFlowUiTests.Click(window, button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value);
                }

                const string restore = "Restaurar backup (.zip)";
                await Tap(restore);
                await UntilDialogSays(view, "Criar cofre restaurado?");
                Assert.Contains(view.Dialogs.GetVisualDescendants().OfType<TextBlock>(),
                    t => t.Text?.Contains("Este ZIP não inclui tabelas") == true);
                ClickButtonWithText(view.Dialogs, "Cancelar");
                Assert.Empty(Directory.EnumerateFileSystemEntries(target));

                zip = VaultArchive.Export(files, new VaultArchiveExportOptions { TypedDataSnapshot = snapshot }).Bytes.ToArray();
                destination = original;
                await Tap(restore);
                await UntilDialogSays(view, "Não foi possível restaurar");
                ClickButtonWithText(view.Dialogs, "Ok");
                Assert.Equal(2, Directory.GetFileSystemEntries(original).Length);
                destination = target;
                await Tap(restore);
                await UntilDialogSays(view, "Criar cofre restaurado?");
                ClickButtonWithText(view.Dialogs, "Criar cópia");
                await UntilDialogSays(view, "Cópia criada");
                ClickButtonWithText(view.Dialogs, "Ok");
                Assert.Null(storage.Folder);
                Assert.False(File.Exists(selection));
                await Tap("Escolher pasta");
                await UiWait.UntilAsync(() => File.Exists(selection) && storage.Folder == copy,
                    "seleção explícita da cópia", 5000, () => Avalonia.Threading.Dispatcher.UIThread.RunJobs());
                await Settle(window, view);
                await UntilNotesSaved(view);
                window.Close();

                var fresh = new FolderVaultStorage(_ => throw new InvalidOperationException(), selection);
                var reopened = new MainView(fresh);
                var second = new Window { Width = 360, Height = 760, Content = reopened };
                second.Show();
                await reopened.InitializeAsync();
                await Settle(second, reopened);
                Assert.Equal(copy, fresh.Folder);
                Assert.Equal(note, File.ReadAllBytes(Path.Combine(copy, "Nota.md")));
                Assert.Equal(image, File.ReadAllBytes(Path.Combine(copy, "imagem.png")));
                reopened.ShowTypedData();
                Assert.True(reopened.TypedDataPanel!.Table.Select("Itens"));
                var data = (ITypedDataStore)typeof(MainView).GetField("_typedStore",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(reopened)!;
                var row = Assert.Single(data.List("Itens"));
                Assert.Equal("r1", row.Id);
                Assert.Equal("Caneta", row.Values["Nome"]!.GetValue<string>());
                Assert.True(reopened.TypedDataPanel.Table.AddRow(new Dictionary<string, string> { ["Nome"] = "Lápis" }));
                second.Close();
                Assert.Equal(journal, File.ReadAllBytes(Path.Combine(betaTables, "data.log")));
                Assert.Equal(note, File.ReadAllBytes(Path.Combine(original, "Nota.md")));
                Assert.Equal(image, File.ReadAllBytes(Path.Combine(original, "imagem.png")));
                return true;
            }
            finally
            {
                MainView.TypedDataFolder = previousRoot;
                UrbeApp.LocalStatePath = previousPath;
                try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
            }
        }, CancellationToken.None));
}
