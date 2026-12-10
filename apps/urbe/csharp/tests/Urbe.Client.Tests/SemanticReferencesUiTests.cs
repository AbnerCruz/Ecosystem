using Avalonia;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Urbe.Client;
using Urbe.Core;

namespace Urbe.Client.Tests;

/// <summary>ADR-0056: <c>@PersonagemA = Claudio</c> in one note, <c>@PersonagemA</c> in another, through the real vault, editor and reading.</summary>
public sealed partial class HeadlessUiTests
{
    [Fact]
    public async Task SemanticReferences_AreDrawnWhileWritingShownAsValuesWhileReadingAndDiagnosedWhenUnresolved() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "urbe-semantic-" + Guid.NewGuid().ToString("N"));
            var vault = Path.Combine(dir, "vault");
            Directory.CreateDirectory(vault);
            var decl = "# Personagens\n\n@PersonagemA = Claudio ^sym-aaaa1111\n@Cidade = Valdória ^sym-bbbb2222\n";
            var use = "# Capítulo I\n\n@PersonagemA chegou às muralhas de @Cidade antes do anoitecer.\n\n@Fantasma não foi declarado.\n";
            File.WriteAllText(Path.Combine(vault, "Personagens.md"), decl);
            File.WriteAllText(Path.Combine(vault, "Capitulo.md"), use);
            var previous = UrbeApp.LocalStatePath;
            UrbeApp.LocalStatePath = Path.Combine(dir, "app", "notes-state.json");
            try
            {
                async Task<(MainView View, Window Window)> OpenAsync(double width, double height)
                {
                    var view = new MainView(new FolderVaultStorage(_ => Task.FromResult<string?>(vault), Path.Combine(dir, "app", "sel.json")));
                    var window = new Window { Width = width, Height = height, Content = view };
                    window.Show();
                    await view.OpenVaultAsync();
                    await Settle(window, view);
                    await UntilNotesSaved(view);
                    return (view, window);
                }
                var (view, window) = await OpenAsync(412, 860);
                var before = Directory.GetFiles(vault, "*", SearchOption.AllDirectories).ToDictionary(f => f, File.ReadAllBytes);

                // writing: the declaration and the uses are drawn as references, the one that leads nowhere as a warning
                view.OpenNoteByPath("Capitulo.md");
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var editor = view.Editor;
                var start = editor.Surface.BlockStarts[1];
                var holder = editor.Surface.BlockView(start)!;
                editor.Surface.TapBlock(start, holder, holder, new Point(8, 8), select: false);
                Dispatcher.UIThread.RunJobs();
                var box = editor.Surface.EditBox!;
                var lookup = view.CurrentSemantics()!.Value.Index.LookupFor(view.CurrentSemantics()!.Value.NoteId);
                var spans = MarkdownSyntax.Spans(box.Text!, lookup);
                Assert.Equal(2, spans.Count(s => s.Style.HasFlag(MarkdownSyntax.Style.Reference)));
                await Pump(30);
                Snapshot(window, "native-semantic-usage-phone.png");
                editor.Surface.FinishEdit();
                var ghost = editor.Surface.BlockStarts[2];
                editor.Surface.TapBlock(ghost, editor.Surface.BlockView(ghost)!, editor.Surface.BlockView(ghost)!, new Point(8, 8), select: false);
                Dispatcher.UIThread.RunJobs();
                Assert.Contains(MarkdownSyntax.Spans(editor.Surface.EditBox!.Text!, lookup), s => s.Style.HasFlag(MarkdownSyntax.Style.Unresolved));
                await Pump(30);
                Snapshot(window, "native-semantic-unresolved-phone.png");
                editor.Surface.FinishEdit();

                // the diagnostic is in the Conexões panel, with where and why
                view.ShowEditorConnections();
                Assert.Single(editor.Connections.ReferenceItems);
                Assert.Contains("@Fantasma", editor.Connections.ReferenceItems.Single());
                await Pump(30);
                Snapshot(window, "native-semantic-diagnostic-phone.png");

                // reading: the values, the declaration gone from the page, the unresolved one as written
                editor.Connections.IsVisible = false;
                editor.ReadOnly = true;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var texts = string.Join("\n", editor.Surface.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));
                var inlines = string.Join("", editor.Surface.GetVisualDescendants().OfType<TextBlock>().SelectMany(t => t.Inlines ?? []).OfType<Avalonia.Controls.Documents.Run>().Select(r => r.Text));
                var shown = texts + inlines;
                Assert.Contains("Claudio chegou às muralhas de Valdória", shown);
                Assert.Contains("@Fantasma", shown);
                Assert.DoesNotContain("@PersonagemA", shown);
                await Pump(30);
                Snapshot(window, "native-semantic-reading-phone.png");
                editor.ReadOnly = false;

                // the declaration, as written
                view.OpenNoteByPath("Personagens.md");
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var d = editor.Surface.BlockStarts[1];
                editor.Surface.TapBlock(d, editor.Surface.BlockView(d)!, editor.Surface.BlockView(d)!, new Point(8, 8), select: false);
                Dispatcher.UIThread.RunJobs();
                Assert.True(1 <= MarkdownSyntax.Spans(editor.Surface.EditBox!.Text!, view.CurrentSemantics()!.Value.Index.LookupFor(view.CurrentSemantics()!.Value.NoteId)).Count(s => s.Style.HasFlag(MarkdownSyntax.Style.Declaration)));
                await Pump(30);
                Snapshot(window, "native-semantic-declaration-phone.png");
                editor.Surface.FinishEdit();

                // nothing was written by looking
                await UntilNotesSaved(view);
                foreach (var (file, bytes) in before) Assert.Equal(bytes, File.ReadAllBytes(file));
                window.Close();

                // desktop, and reopening the vault: the same reading
                var (reopened, desk) = await OpenAsync(1100, 760);
                reopened.OpenNoteByPath("Capitulo.md");
                reopened.Editor.ReadOnly = true;
                Dispatcher.UIThread.RunJobs();
                desk.UpdateLayout();
                var again = string.Join("\n", reopened.Editor.Surface.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text)) +
                    string.Join("", reopened.Editor.Surface.GetVisualDescendants().OfType<TextBlock>().SelectMany(t => t.Inlines ?? []).OfType<Avalonia.Controls.Documents.Run>().Select(r => r.Text));
                Assert.Contains("Claudio chegou às muralhas de Valdória", again);
                await Pump(30);
                Snapshot(desk, "native-semantic-reading-desktop.png");
                desk.Close();
                return true;
            }
            finally
            {
                UrbeApp.LocalStatePath = previous;
                try { Directory.Delete(dir, true); } catch (IOException) { }
            }
        }, CancellationToken.None));
}
