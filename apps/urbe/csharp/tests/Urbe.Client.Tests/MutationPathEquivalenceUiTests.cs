using Avalonia.Controls;
using Avalonia.Threading;
using Urbe.Client;
using Urbe.Core;
using Urbe.Core.Mutation;

namespace Urbe.Client.Tests;

/// <summary>
/// NUM-R16 / ADR-0056: every way a note's text is written inside the app leaves the same auditable trail as the editor's own
/// save: the text it replaced in "Versões anteriores" (under the caller's name), the "nota:salva" event, and the
/// protected authorship guard. Editor, plugin, Assistente, semantic rename, link rewrite and import are driven through the
/// real app; typed data is shown to write no note at all.
/// </summary>
public sealed partial class HeadlessUiTests
{
    private const string Before = "um\n", After = "um\ndois\n";
    private static string AiSeal(string model) => "{ia:\"" + model + "\"}";

    private sealed class WatcherPlugin : IUrbePlugin
    {
        public PluginManifest Manifest { get; } = new("vigia", "Vigia", "1.0", "Observa e grava notas.",
            [PluginPermissions.ReadNotes, PluginPermissions.WriteNotes, PluginPermissions.Events]);
        public IPluginApi? Api { get; private set; }
        public List<string> Saved { get; } = [];
        public void Start(IPluginApi api) { Api = api; api.On("nota:salva", Saved.Add); }
    }

    private static async Task<(WatcherPlugin Watcher, IAssistantApp App)> WatchAsync(MainView view)
    {
        view.Customization.Device = new MemoryDeviceStore();
        var watcher = new WatcherPlugin();
        view.AddPlugin(() => watcher);
        view.SetNativePlugin("vigia", true);
        await Task.CompletedTask;
        return (watcher, view);
    }

    /// <summary>What every path must leave for a change of one existing note from <see cref="Before"/>: one kept version of the replaced text.</summary>
    private static void AssertTrail(MainView view, string path, string by, string replaced, string now, string? disk)
    {
        var id = view.Documents!.Get(path)!.Id;
        var versions = view.History.List(id);
        var version = Assert.Single(versions);
        Assert.Equal(replaced, version.Content);
        Assert.Equal(path, version.Path);
        Assert.Equal(by, version.By ?? "");
        Assert.Equal(now, view.Documents.Get(path)!.Content);
        Assert.Equal(now, disk);
    }

    [Fact]
    public async Task MutationPathEquivalence_EveryWritePathLeavesTheEditorsTrail() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var (view, window, vault, dir) = await OpenCreateVault();
            try
            {
                var (watcher, app) = await WatchAsync(view);
                string Disk(string p) => File.ReadAllText(Path.Combine(vault, p));

                // the reference: the editor's own save (the person types; the version is captured as they type)
                await app.CreateNoteAsync("Editor.md", Before);
                view.OpenNoteByPath("Editor.md");
                Dispatcher.UIThread.RunJobs();
                view.Editor.SetMode(EditorMode.Fonte);
                Dispatcher.UIThread.RunJobs();
                view.Editor.Editor.Text = After;
                Dispatcher.UIThread.RunJobs();
                await UiWait.UntilAsync(() => view.Editor.SaveState == "saved" && !view.Editor.HasChanges && Disk("Editor.md") == After, "editor saved");
                AssertTrail(view, "Editor.md", "", Before, After, Disk("Editor.md"));
                Assert.Contains("Editor.md", watcher.Saved);

                // the plugin's write
                await app.CreateNoteAsync("Plugin.md", Before);
                watcher.Saved.Clear();
                watcher.Api!.ReadNote("Plugin.md");
                await watcher.Api.WriteNoteAsync("Plugin.md", After);
                AssertTrail(view, "Plugin.md", "plugin:vigia", Before, After, Disk("Plugin.md"));
                Assert.Empty(watcher.Saved);   // by design a plugin's own write is not fed back to the plugins (a handler that writes would loop)

                // the Assistente's write
                await app.CreateNoteAsync("Agente.md", Before);
                watcher.Saved.Clear();
                await app.SaveNoteAsync(view.Documents!.Get("Agente.md")!, After, "Luna");
                AssertTrail(view, "Agente.md", "Luna", Before, After, Disk("Agente.md"));
                Assert.Equal(["Agente.md"], watcher.Saved);

                // the semantic rename: every note it touches keeps the replaced text
                const string decl = "# Personagens\n\n@PersonagemA = Claudio ^sym-aaaa1111\n", use = "# Capítulo\n\n@PersonagemA chegou.\n";
                await app.CreateNoteAsync("Personagens.md", decl);
                await app.CreateNoteAsync("Capitulo.md", use);
                watcher.Saved.Clear();
                var renamed = await view.RenameSemanticAsync("PersonagemA", "Protagonista");
                Assert.True(renamed?.Ok, renamed?.Message);
                AssertTrail(view, "Personagens.md", "", decl, Disk("Personagens.md"), Disk("Personagens.md"));
                AssertTrail(view, "Capitulo.md", "", use, Disk("Capitulo.md"), Disk("Capitulo.md"));
                Assert.Contains("@Protagonista", Disk("Capitulo.md"));
                Assert.Equal(["Capitulo.md", "Personagens.md"], watcher.Saved.Order(StringComparer.Ordinal));

                // the link rewrite of a rename
                await app.CreateNoteAsync("Alvo.md", "alvo\n");
                const string linker = "veja [[Alvo]]\n";
                await app.CreateNoteAsync("Liga.md", linker);
                watcher.Saved.Clear();
                await app.RenameNoteAsync(view.Documents!.Get("Alvo.md")!, "Novo Alvo.md");
                AssertTrail(view, "Liga.md", "", linker, Disk("Liga.md"), Disk("Liga.md"));
                Assert.Contains("[[Novo Alvo]]", Disk("Liga.md"));
                Assert.Contains("Liga.md", watcher.Saved);

                window.Close();
                return true;
            }
            finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
        }, CancellationToken.None));

    [Fact]
    public async Task MutationPathEquivalence_EveryWritePathRefusesWhatTheEditorsAuthorshipGuardRefuses() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var (view, window, vault, dir) = await OpenCreateVault();
            try
            {
                var (watcher, app) = await WatchAsync(view);
                var sealedText = "Escrito pela IA " + AiSeal("m") + "\n";
                const string stripped = "Escrito pela IA\n";
                string Disk(string p) => File.ReadAllText(Path.Combine(vault, p));

                // plugin and Assistente (without the engine's own seals) are refused the same way, and nothing moves
                foreach (var name in new[] { "P.md", "A.md" })
                {
                    await app.CreateNoteAsync(name, sealedText);
                    watcher.Saved.Clear();
                    var bad = name == "P.md"
                        ? await Assert.ThrowsAsync<NoteMutationException>(() => { watcher.Api!.ReadNote(name); return watcher.Api.WriteNoteAsync(name, stripped); })
                        : await Assert.ThrowsAsync<NoteMutationException>(() => view.Mutations.ApplyAsync(new(name, stripped, MutationActor.Assistant("Luna"), MutationMode.Update)));
                    Assert.Equal(MutationRefusal.ProtectedAuthorship, bad.Reason);
                    Assert.Equal(sealedText, Disk(name));
                    Assert.Equal(sealedText, view.Documents!.Get(name)!.Content);
                    Assert.Empty(view.History.List(view.Documents.Get(name)!.Id));
                    Assert.Empty(watcher.Saved);
                }

                // the editor's own save asks the very same rule: a person's change that drops the seal is refused with the same words
                Assert.True(NoteMutationService.RefusesAuthorship("E.md", sealedText, stripped, MutationActorKind.Person));
                Assert.False(NoteMutationService.RefusesAuthorship("E.md", sealedText, sealedText + "Meu comentário\n", MutationActorKind.Person));
                Assert.False(NoteMutationService.RefusesAuthorship("E.txt", sealedText, stripped, MutationActorKind.Person));

                // import never replaces: a note that exists with other text is kept, so no seal can be dropped by it
                await app.CreateNoteAsync("I.md", sealedText);
                view.ImportPicker = _ => Task.FromResult<ImportSelection?>(Files(false, ("I.md", stripped), ("Junto.md", "junto\n")));
                await PickFromNotesMenu(view, "Importar arquivos", async () =>
                {
                    ClickButtonWithText(view.Dialogs, "Arquivos");
                    await Task.Delay(50);
                    Dispatcher.UIThread.RunJobs();
                    ClickButtonWithText(view.Dialogs, "Continuar");
                    await Task.Delay(300);
                    Dispatcher.UIThread.RunJobs();
                });
                Assert.Equal(sealedText, Disk("I.md"));
                window.Close();
                return true;
            }
            finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
        }, CancellationToken.None));

    [Fact]
    public async Task MutationPathEquivalence_ImportCreatesNotesThroughThePathWithTheEvent() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var (view, window, vault, dir) = await OpenCreateVault();
            try
            {
                var (watcher, _) = await WatchAsync(view);
                int versionsBefore = view.History.Export().Length;
                view.ImportPicker = _ => Task.FromResult<ImportSelection?>(Files(true, ("Trazida.md", "# Trazida\n"), ("Pasta/Dentro.md", "# Dentro\n")));
                await PickFromNotesMenu(view, "Importar arquivos", async () =>
                {
                    ClickButtonWithText(view.Dialogs, "Pasta inteira");
                    await Task.Delay(50);
                    Dispatcher.UIThread.RunJobs();
                    ClickButtonWithText(view.Dialogs, "Continuar");
                    await Task.Delay(300);
                    Dispatcher.UIThread.RunJobs();
                });
                Assert.Equal("# Trazida\n", File.ReadAllText(Path.Combine(vault, "Trazida.md")));
                Assert.Equal("# Dentro\n", File.ReadAllText(Path.Combine(vault, "Pasta", "Dentro.md")));
                // the same record a created note has: a document of the vault, the event, and no version (nothing was replaced)
                Assert.NotNull(view.Documents!.Get("Trazida.md"));
                Assert.NotNull(view.Documents.Get("Pasta/Dentro.md"));
                Assert.Equal(["Pasta/Dentro.md", "Trazida.md"], watcher.Saved.Order(StringComparer.Ordinal));
                Assert.Empty(view.History.List(view.Documents.Get("Trazida.md")!.Id));
                Assert.Equal(versionsBefore, view.History.Export().Length);
                window.Close();
                return true;
            }
            finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
        }, CancellationToken.None));

    [Fact]
    public async Task MutationPathEquivalence_TypedDataWritesNoNoteAndTheVaultStaysUntouched() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var (view, window, vault, dir) = await OpenCreateVault();
            var previousRoot = MainView.TypedDataFolder;
            MainView.TypedDataFolder = Path.Combine(dir, "app", "typed");
            try
            {
                var (watcher, _) = await WatchAsync(view);
                string Snapshot() => string.Join("|", Directory.GetFiles(vault, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
                    .Select(f => Path.GetRelativePath(vault, f) + ":" + File.ReadAllText(f).GetHashCode()));
                var before = Snapshot();
                var historyBefore = view.History.Export();
                Assert.True(view.Search.Execute("data.table"));
                Dispatcher.UIThread.RunJobs();
                var panel = view.TypedDataPanel!;
                FieldNamed(panel, "Nome da tabela").Text = "Compras";
                FieldNamed(panel, "Colunas").Text = "Item:texto, Qtd:número";
                ClickButtonWithText(panel, "Criar tabela");
                Assert.Null(panel.Table.Error);
                FieldNamed(panel, "Novo Item").Text = "Caneta";
                FieldNamed(panel, "Novo Qtd").Text = "4";
                ClickButtonWithText(panel, "Adicionar linha");
                Assert.Null(panel.Table.Error);
                // the typed store is the app's own, outside the vault (ADR-0055): no note, no version, no event
                Assert.Equal(before, Snapshot());
                Assert.Equal(historyBefore, view.History.Export());
                Assert.Empty(watcher.Saved);
                Assert.True(Directory.Exists(MainView.TypedDataFolder));
                window.Close();
                return true;
            }
            finally
            {
                MainView.TypedDataFolder = previousRoot;
                try { Directory.Delete(dir, true); } catch (IOException) { }
            }
        }, CancellationToken.None));
}
