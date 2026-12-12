using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Urbe.Client;
using Urbe.Core.Study;

namespace Urbe.Client.Tests;

public sealed partial class HeadlessUiTests
{
    /// <summary>#956: a study session keeps its sources by id; opening it shows them and opens one beside the note.</summary>
    [Fact]
    public async Task StudySession_ReferencesSourcesAndOpensOneInEstudo() => Assert.True(await Session.Dispatch<bool>(async () =>
    {
        var dir = Path.Combine(Path.GetTempPath(), "urbe-session-" + Guid.NewGuid().ToString("N"));
        var vault = Path.Combine(dir, "vault");
        Directory.CreateDirectory(vault);
        File.WriteAllText(Path.Combine(vault, "Newton.md"), "# Newton\n\nF = ma\n");
        File.WriteAllText(Path.Combine(vault, "Anotações.md"), "# Anotações\n");
        var view = new MainView(new FolderVaultStorage(_ => Task.FromResult<string?>(vault), Path.Combine(dir, "app", "sel.json")));
        var window = new Window { Width = 412, Height = 860, Content = view };
        window.Show();
        async Task Click(string label)
        {
            bool Has() => view.Dialogs.IsOpen && view.Dialogs.GetLogicalDescendants().OfType<TextBlock>().Any(t => t.Text == label);
            await UiWait.UntilAsync(() => Has(), "Has()");
            ClickButtonWithText(view.Dialogs, label);
        }
        async Task Type(string text, string confirm)
        {
            await UiWait.UntilAsync(() => view.Dialogs.GetLogicalDescendants().OfType<TextBox>().Any(), "view.Dialogs.GetLogicalDescendants().OfType<TextBox>().Any()");
            view.Dialogs.GetLogicalDescendants().OfType<TextBox>().First().Text = text;
            ClickButtonWithText(view.Dialogs, confirm);
            for (int i = 0; i < 5; i++) { await Task.Delay(5); Dispatcher.UIThread.RunJobs(); }
        }
        try
        {
            await view.OpenVaultAsync();
            await Settle(window, view);
            var create = view.CreateStudySessionAsync();
            await Type("Física", "Continuar");
            await Type("Leis de Newton", "Escolher fontes");
            await Click("Newton.md");
            await Click("Concluir");
            var path = await create;
            Assert.Equal("Estudos/Física.estudo.json", path);
            var session = StudySession.Parse(File.ReadAllText(Path.Combine(vault, "Estudos", "Física.estudo.json")));
            Assert.Equal(view.Documents!.Get("Newton.md")!.Id, session.Sources.Single().DocumentId);
            Assert.Equal("Leis de Newton", session.Objectives.Single());
            var open = view.OpenStudySessionAsync(path!);
            await Click("Newton.md");
            await open;
            await Settle(window, view);
            Assert.True(view.StudyOpen);
            var mapped = view.OpenStudySessionAsync(path!);
            await Click("Mapa da sessão");
            await mapped;
            await Settle(window, view);
            Assert.True(File.Exists(Path.Combine(vault, "Estudos", "Física.grafo.json")));
            Assert.True(view.GraphOpen);
            Assert.Contains(view.OpenGraph!.Nodes, n => n.Target == "Newton.md");
            // #956 acceptance 4: a note the person adds on the map, from the graph screen, survives making the map again
            ClickButtonWithText(view.GraphsPanel, "+ Texto");
            await Type("Dúvida minha: e a terceira lei?", "Adicionar");
            await Settle(window, view);
            var mapFile = Path.Combine(vault, "Estudos", "Física.grafo.json");
            var newtonBefore = File.ReadAllText(Path.Combine(vault, "Newton.md"));
            // the app may still be writing the map when the test looks (CI: "being used by another process", 18:36 run): a read that finds the
            // file held is made again for a moment; any other failure, and a file that stays held, still fail the test
            bool OnMap()
            {
                for (var attempt = 0; ; attempt++)
                {
                    try { return Urbe.Core.GraphDocument.Parse(File.ReadAllText(mapFile)).Nodes.Any(n => n.Label == "Dúvida minha: e a terceira lei?"); }
                    catch (IOException) when (attempt < 100) { Thread.Sleep(20); }
                }
            }
            Assert.True(OnMap());
            var again = view.OpenStudySessionAsync(path!);
            await Click("Mapa da sessão");
            await again;
            await Settle(window, view);
            Assert.True(OnMap());
            Assert.Contains(view.OpenGraph!.Nodes, n => n.Label == "Dúvida minha: e a terceira lei?");
            Assert.Equal(newtonBefore, File.ReadAllText(Path.Combine(vault, "Newton.md")));   // the source is never touched
            var podcast = view.OpenStudySessionAsync(path!);
            await Click("Podcast da sessão");
            await podcast;
            await Settle(window, view);
            Assert.Contains("[[Newton]]", File.ReadAllText(Path.Combine(vault, "Estudos", "Física.podcast.md")));
            Assert.Equal("Estudos/Física.podcast.md", view.Editor.Current?.Path);

            // #956 acceptance 2: the source note edited after it was studied is told on opening, with its kind
            await ((IAssistantApp)view).SaveNoteAsync(view.Documents!.Get("Newton.md")!, "# Newton\n\nF = m·a, a segunda lei.\n");
            await Settle(window, view);
            var changed = view.OpenStudySessionAsync(path!);
            await UiWait.UntilAsync(() => view.Dialogs.GetLogicalDescendants().OfType<TextBlock>().Any(t => t.Text == "Marcar como revistas"), "view.Dialogs.GetLogicalDescendants().OfType<TextBlock>().Any(t => t.Text == \"Marcar como revistas\")");
            var shown = string.Join(" | ", view.Dialogs.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text));
            Assert.True(shown.Contains("Mudaram desde a última vez: Newton.md (texto)"), shown);
            ClickButtonWithText(view.Dialogs, "Marcar como revistas");
            await changed;
            await Settle(window, view);
            var reviewed = StudySession.Parse(File.ReadAllText(Path.Combine(vault, "Estudos", "Física.estudo.json")));
            Assert.Empty(reviewed.Changes(id => view.Documents!.Get(id)?.Content));
            return true;
        }
        finally { window.Close(); try { Directory.Delete(dir, true); } catch (IOException) { } }
    }, CancellationToken.None));
}
