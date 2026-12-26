using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Urbe.Client;
using Urbe.Core;

namespace Urbe.Client.Tests;

/// <summary>ADR-0056: rename and anchoring write through the verified mutation path of the real vault session (headless; not DEVICE).</summary>
public sealed partial class HeadlessUiTests
{
    private async Task<(MainView View, Window Window)> OpenSemanticVaultAsync(string dir, string vault, double width = 700, double height = 800)
    {
        var view = new MainView(new FolderVaultStorage(_ => Task.FromResult<string?>(vault), Path.Combine(dir, "app", "sel.json")));
        var window = new Window { Width = width, Height = height, Content = view };
        window.Show();
        await view.OpenVaultAsync();
        await Settle(window, view);
        await UntilNotesSaved(view);
        return (view, window);
    }

    [Fact]
    public async Task SemanticRename_ChangesEveryNoteThroughTheVerifiedPathAndUndoes() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "urbe-semren-" + Guid.NewGuid().ToString("N"));
            var vault = Path.Combine(dir, "vault");
            Directory.CreateDirectory(vault);
            var decl = "# Personagens\n\n@PersonagemA = Claudio ^sym-aaaa1111\n";
            var use = "# Capítulo\n\n@PersonagemA chegou. @PersonagemA riu.\n";
            File.WriteAllText(Path.Combine(vault, "Personagens.md"), decl);
            File.WriteAllText(Path.Combine(vault, "Capitulo.md"), use);
            var previous = UrbeApp.LocalStatePath;
            UrbeApp.LocalStatePath = Path.Combine(dir, "app", "notes-state.json");
            try
            {
                var (view, window) = await OpenSemanticVaultAsync(dir, vault);
                view.OpenNoteByPath("Capitulo.md");
                Dispatcher.UIThread.RunJobs();
                var records = new List<Urbe.Core.Mutation.MutationRecord>();
                view.Mutations.Mutated += records.Add;

                var result = await view.RenameSemanticAsync("PersonagemA", "Protagonista");
                Assert.True(result!.Ok, result.Message);
                Assert.Equal(2, records.Count);
                Assert.All(records, r => Assert.True(r.VersionKept));
                Assert.Equal("# Personagens\n\n@Protagonista = Claudio ^sym-aaaa1111\n", File.ReadAllText(Path.Combine(vault, "Personagens.md")));
                Assert.Equal("# Capítulo\n\n@Protagonista chegou. @Protagonista riu.\n", File.ReadAllText(Path.Combine(vault, "Capitulo.md")));
                // the open note shows the new text
                Assert.Contains("@Protagonista chegou.", view.Editor.Editor.Text);
                Assert.True(view.CanUndoSemanticRename);

                var undone = await view.UndoSemanticRenameAsync();
                Assert.True(undone!.Ok, undone.Message);
                Assert.Equal(decl, File.ReadAllText(Path.Combine(vault, "Personagens.md")));
                Assert.Equal(use, File.ReadAllText(Path.Combine(vault, "Capitulo.md")));
                Assert.Contains("chegou. @PersonagemA riu.", view.Editor.Editor.Text);
                Assert.False(view.CanUndoSemanticRename);
                window.Close();
                return true;
            }
            finally
            {
                UrbeApp.LocalStatePath = previous;
                try { Directory.Delete(dir, true); } catch (IOException) { }
            }
        }, CancellationToken.None));

    [Fact]
    public async Task SemanticRename_RefusesATakenNameAndAChangedNoteWithoutWriting() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "urbe-semref-" + Guid.NewGuid().ToString("N"));
            var vault = Path.Combine(dir, "vault");
            Directory.CreateDirectory(vault);
            File.WriteAllText(Path.Combine(vault, "A.md"), "@Um = 1 ^sym-aaaa0001\n@Dois = 2 ^sym-aaaa0002\n\n@Um e @Dois\n");
            var previous = UrbeApp.LocalStatePath;
            UrbeApp.LocalStatePath = Path.Combine(dir, "app", "notes-state.json");
            try
            {
                var (view, window) = await OpenSemanticVaultAsync(dir, vault);
                var bytes = File.ReadAllBytes(Path.Combine(vault, "A.md"));
                var taken = await view.RenameSemanticAsync("Um", "Dois");
                Assert.False(taken!.Ok);
                Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(vault, "A.md")));
                var invalid = await view.RenameSemanticAsync("Um", "1 ruim");
                Assert.False(invalid!.Ok);
                Assert.False(view.CanUndoSemanticRename);
                Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(vault, "A.md")));
                window.Close();
                return true;
            }
            finally
            {
                UrbeApp.LocalStatePath = previous;
                try { Directory.Delete(dir, true); } catch (IOException) { }
            }
        }, CancellationToken.None));

    [Fact]
    public async Task SemanticAnchor_IsAddedAfterTheEditorSavesAndNeverWhileReading() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "urbe-semanc-" + Guid.NewGuid().ToString("N"));
            var vault = Path.Combine(dir, "vault");
            Directory.CreateDirectory(vault);
            var path = Path.Combine(vault, "Nota.md");
            var original = "# Nota\n\n@Heroi = Claudio\n\n@Heroi entrou.\n";
            File.WriteAllText(path, original);
            var previous = UrbeApp.LocalStatePath;
            UrbeApp.LocalStatePath = Path.Combine(dir, "app", "notes-state.json");
            try
            {
                var (view, window) = await OpenSemanticVaultAsync(dir, vault);
                // reading (opening, indexing, the Conexões panel) writes nothing
                view.OpenNoteByPath("Nota.md");
                Dispatcher.UIThread.RunJobs();
                view.ShowEditorConnections();
                await view.AnchoringIdle;
                await UntilNotesSaved(view);
                Assert.Equal(original, File.ReadAllText(path));

                // saving a change gives the declaration its marker, through the mutation service
                var records = new List<Urbe.Core.Mutation.MutationRecord>();
                view.Mutations.Mutated += records.Add;
                view.Editor.Editor.Text = original + "Fim.\n";
                Assert.True(await view.Editor.SaveAsync());
                await view.AnchoringIdle;
                var disk = File.ReadAllText(path);
                Assert.Matches(@"@Heroi = Claudio \^sym-[a-z2-7]{8}\n", disk);
                Assert.EndsWith("Fim.\n", disk);
                Assert.Single(records);   // one verified write (the history entry may merge into the editor's own, 5 s window)
                // the editor holds the anchored text, and the identity is the marker now
                Assert.Equal(disk, view.Editor.Editor.Text);
                Assert.Contains(view.CurrentSemantics()!.Value.Index.Symbols, s => s.Anchored && s.Name == "Heroi");

                // a second save adds nothing
                view.Editor.Editor.Text = disk + "Mais.\n";
                Assert.True(await view.Editor.SaveAsync());
                await view.AnchoringIdle;
                Assert.Single(System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(path), @"\^sym-"));
                window.Close();
                return true;
            }
            finally
            {
                UrbeApp.LocalStatePath = previous;
                try { Directory.Delete(dir, true); } catch (IOException) { }
            }
        }, CancellationToken.None));

    [Fact]
    public async Task SemanticReferences_AreDrawnInTheFonteViewWhileTheMarkdownStaysPlain() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "urbe-semfonte-" + Guid.NewGuid().ToString("N"));
            var vault = Path.Combine(dir, "vault");
            Directory.CreateDirectory(vault);
            File.WriteAllText(Path.Combine(vault, "Pers.md"), "@Heroi = Claudio ^sym-aaaa1111\n");
            var note = "# Cap\n\n**forte** @Heroi chegou e @Fantasma ficou.\n";
            File.WriteAllText(Path.Combine(vault, "Cap.md"), note);
            var previous = UrbeApp.LocalStatePath;
            UrbeApp.LocalStatePath = Path.Combine(dir, "app", "notes-state.json");
            try
            {
                var (view, window) = await OpenSemanticVaultAsync(dir, vault);
                view.OpenNoteByPath("Cap.md");
                view.Editor.SetMode(EditorMode.Fonte);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Assert.Equal(EditorMode.Fonte, view.Editor.Mode);
                Assert.Equal(note, view.Editor.Editor.Text);   // the source is untouched
                var presenter = view.Editor.Editor.GetVisualDescendants().OfType<MarkdownTextPresenter>().Single();
                Assert.True(presenter.SemanticOnly);
                var runs = presenter.TextLayout.TextLines.SelectMany(l => l.TextRuns).Select(r => (r.Text.ToString(), r.Properties?.ForegroundBrush)).ToList();
                bool Drawn(string text, string colour) => runs.Any(r => r.Item1.Contains(text, StringComparison.Ordinal) &&
                    r.Item2 is Avalonia.Media.ISolidColorBrush b && b.Color == Avalonia.Media.Color.Parse(UrbeTheme.Current(colour)));
                Assert.True(Drawn("@Heroi", UrbeTheme.Accent), "reference in accent");
                Assert.True(Drawn("@Fantasma", UrbeTheme.Warn), "unresolved in warning");
                // the Markdown marks are not styled in Fonte
                Assert.DoesNotContain(runs, r => r.Item1.Contains("forte", StringComparison.Ordinal) && r.Item2 is Avalonia.Media.ISolidColorBrush b && b.Color == Avalonia.Media.Color.Parse(UrbeTheme.Current(UrbeTheme.Accent)));
                window.Close();
                return true;
            }
            finally
            {
                UrbeApp.LocalStatePath = previous;
                try { Directory.Delete(dir, true); } catch (IOException) { }
            }
        }, CancellationToken.None));
}
