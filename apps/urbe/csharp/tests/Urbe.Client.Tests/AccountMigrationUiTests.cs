using Avalonia.Controls;
using Avalonia.VisualTree;
using Urbe.Core;
using Urbe.Core.Assistant;
using Urbe.Core.Sync;

namespace Urbe.Client.Tests;

public sealed partial class HeadlessUiTests
{
    [Fact]
    public async Task AccountImport_OnlyCopiesConfirmedFilesIntoTheOriginalBoundVault() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var (view, window, vault, dir) = await OpenCreateVault();
            using var access = new CancellationTokenSource();
            try
            {
                var queue = Path.Combine(dir, "queue");
                var documents = new BoundDocuments(queue, "owner", "vault", "generation", (_, _, _, _) => false);
                var binding = new ProvisionedTypedSyncSession(
                    new TypedSyncAccountScope("https://issuer.invalid", "pessoa", "instancia", "espaco"),
                    new Uri("https://sync.invalid"), _ => throw new InvalidOperationException("Offline"), documents);
                Assert.True(await view.BindAccountTablesAsync(vault, binding, access.Token));
                var journal = new AccountNoteJournal(Path.Combine(queue, "notes"), "owner/generation");
                var created = new List<string>();
                view.AccountNoteCreated = (path, text) =>
                {
                    created.Add(path);
                    journal.Save(path, text, created: true);
                };

                const string path = "Projeto/Folha.md";
                const string note = "# Folha\n\n[[Outra]]\n![Imagem](foto.png)\n";
                var source = Directory.CreateDirectory(Path.Combine(dir, "Cópia local")).FullName;
                Directory.CreateDirectory(Path.Combine(source, "Projeto"));
                Directory.CreateDirectory(Path.Combine(source, ".urbe"));
                File.WriteAllText(Path.Combine(source, path), note);
                File.WriteAllText(Path.Combine(source, "Projeto/Outra.md"), "# Outra\n");
                File.WriteAllBytes(Path.Combine(source, "Projeto/foto.png"), [0, 127, 255, 5]);
                File.WriteAllText(Path.Combine(source, NoteLibrary.Path), """{"versao":1,"notas":{},"pastas":[]}""");
                File.WriteAllText(Path.Combine(source, ".urbe/privado.txt"), "somente local");
                File.WriteAllText(Path.Combine(source, "preferencias.json"), "{}");
                var originals = Directory.GetFiles(source, "*", SearchOption.AllDirectories)
                    .ToDictionary(file => Path.GetRelativePath(source, file).Replace('\\', '/'), File.ReadAllBytes);
                view.ImportPicker = folder => Task.FromResult<ImportSelection?>(new ImportSelection(originals.Keys.Select(p =>
                    new ImportSource(p, _ => ValueTask.FromResult<Stream>(File.OpenRead(Path.Combine(source, p))))).ToList(), folder));

                Task SelectFolder(string action) => PickFromNotesMenu(view, "Importar arquivos", async () =>
                {
                    ClickButtonWithText(view.Dialogs, "Pasta inteira");
                    await UiWait.UntilAsync(() => view.Dialogs.GetVisualDescendants().OfType<TextBlock>()
                        .Any(t => t.Text is "Copiar para a Conta Abi?" or "Vault para restauração" or "Não foi possível importar"),
                        "prévia da cópia");
                    var visible = view.Dialogs.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
                    Assert.Contains("Copiar para a Conta Abi?", visible);
                    Assert.Contains(visible, t => t?.Contains(path) == true && t.Contains("foto.png") && t.Contains("tabelas"));
                    ClickButtonWithText(view.Dialogs, action);
                });

                await SelectFolder("Cancelar");
                Assert.Empty(created);
                Assert.False(journal.HasPending);
                Assert.False(Directory.Exists(Path.Combine(vault, "Projeto")));
                await SelectFolder("Copiar");
                await UntilNotesSaved(view);
                Assert.Equal(["Projeto/Folha.md", "Projeto/Outra.md"], created);
                Assert.Equal(note, view.Documents!.Get(path)!.Content);
                Assert.Equal(AccountNoteJournalStatus.Pending, journal.Inspect(path, note));
                Assert.Equal(AccountNoteJournalStatus.LocalOnly, journal.Inspect("Comece.md", "# Comece\n\n[[Um]]\n"));
                Assert.False(File.Exists(Path.Combine(vault, "preferencias.json")));
                Assert.False(File.Exists(Path.Combine(vault, ".urbe/privado.txt")));
                Assert.Equal("# Comece\n\n[[Um]]\n", File.ReadAllText(Path.Combine(vault, "Comece.md")));
                foreach (var (name, bytes) in originals)
                {
                    Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(source, name)));
                    if (name.StartsWith("Projeto/")) Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(vault, name)));
                }
                view.ImportPicker = folder => Task.FromResult<ImportSelection?>(Files(folder, ("Outro.md", "sem autorização"),
                    ("Projeto/foto.png", "outra imagem")));
                await PickFromNotesMenu(view, "Importar arquivos", async () =>
                {
                    ClickButtonWithText(view.Dialogs, "Pasta inteira");
                    await UntilDialogSays(view, "Há arquivos com o mesmo nome");
                    ClickButtonWithText(view.Dialogs, "Ok");
                });
                Assert.False(File.Exists(Path.Combine(vault, "Outro.md")));
                Assert.Equal(originals["Projeto/foto.png"], File.ReadAllBytes(Path.Combine(vault, "Projeto/foto.png")));

                view.ImportPicker = folder => Task.FromResult<ImportSelection?>(Files(folder, ("Outro.md", "sem autorização")));
                await PickFromNotesMenu(view, "Importar arquivos", async () =>
                {
                    ClickButtonWithText(view.Dialogs, "Pasta inteira");
                    await UntilDialogSays(view, "Copiar para a Conta Abi?");
                    access.Cancel();
                    ClickButtonWithText(view.Dialogs, "Copiar");
                });
                Assert.False(File.Exists(Path.Combine(vault, "Outro.md")));
                Assert.Equal(["Projeto/Folha.md", "Projeto/Outra.md"], created);
                await view.CloseAccountTablesAsync();
                await view.OpenVaultAsync();
                Assert.Equal(note, view.Documents!.Get(path)!.Content);
                var persisted = SyncJournal.Open(new FolderAssistantStorage(Path.Combine(queue, "notes")));
                Assert.Equal(created, persisted.State.Ops.Select(op => op.Path));
                Assert.All(persisted.State.Ops, op => Assert.Equal(SyncOperationStatus.Pending, op.Status));
                Assert.Equal(note, persisted.ReadPayload(persisted.State.Ops.Single(op => op.Path == path).ContentHash!));
                return true;
            }
            finally
            {
                await view.CloseAccountTablesAsync();
                window.Close();
                try { Directory.Delete(dir, true); } catch (IOException) { }
            }
        }, CancellationToken.None));
}
