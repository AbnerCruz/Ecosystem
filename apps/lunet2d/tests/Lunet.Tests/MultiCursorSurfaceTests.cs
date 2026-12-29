using Avalonia.Controls;
using Avalonia.VisualTree;
using Lunet.Client;
using Lunet.Client.Views;

namespace Lunet.Tests;

/// <summary>
/// Multi-cursor on the Avalonia <see cref="CodeSurface"/> (LUNET-559): accumulate carets, edit all, Esc, one undo.
/// Headless — not DEVICE (ADD-0035).
/// </summary>
public sealed class MultiCursorSurfaceTests
{
    [Fact]
    public void SelectNextOccurrence_AccumulatesCarets_TypesEverywhere_UndoesOnce_AndEscClears()
    {
        UiSession.Run(() =>
        {
            var code = new CodeSurface();
            var window = new Window { Width = 412, Height = 800, Content = code.View };
            window.Show();
            code.Text = "foo bar foo baz foo\n";
            code.Caret = 1; // inside first "foo"
            Assert.True(code.SelectNextOccurrence());
            Assert.Equal(0, code.ExtraCursorCount);
            Assert.Equal("foo", code.Text[code.SelectionStart..code.SelectionEnd]);
            Assert.True(code.SelectNextOccurrence());
            Assert.Equal(1, code.ExtraCursorCount);
            Assert.Equal(8, code.SelectionStart); // second "foo" is primary
            Assert.True(code.SelectNextOccurrence());
            Assert.Equal(2, code.ExtraCursorCount);

            code.Replace(code.SelectionStart, code.SelectionEnd, "X", code.SelectionStart + 1);
            Assert.Equal("X bar X baz X\n", code.Text);
            Assert.Equal(2, code.ExtraCursorCount);
            Assert.True(code.Editor.Document.UndoStack.CanUndo);

            code.Editor.Document.UndoStack.Undo();
            Assert.Equal("foo bar foo baz foo\n", code.Text);
            // Undo may clear extras via SelectionChanged; Esc / ClearExtraCursors also leaves a single caret.
            code.ClearExtraCursors();
            Assert.Equal(0, code.ExtraCursorCount);
            window.Close();
        });
    }

    [Fact]
    public void AddCursorAt_AndArrows_MoveEveryCaret()
    {
        UiSession.Run(() =>
        {
            var code = new CodeSurface();
            var window = new Window { Width = 412, Height = 800, Content = code.View };
            window.Show();
            code.Text = "a b c";
            code.Caret = 1;
            code.AddCursorAt(3);
            code.AddCursorAt(5);
            Assert.Equal(2, code.ExtraCursorCount);
            code.MoveCarets(Lunet.Client.Shell.CodeKeys.Left);
            Assert.Equal([0, 2, 4], code.AllSelections().Select(s => s.Start).OrderBy(x => x).ToArray());
            code.Replace(code.SelectionStart, code.SelectionEnd, "Z", code.SelectionStart + 1);
            Assert.Equal("Za Zb Zc", code.Text);
            window.Close();
        });
    }

    [Fact]
    public void DocumentEdit_ReplicatesToExtras_AsOneUndoStep()
    {
        UiSession.Run(() =>
        {
            var code = new CodeSurface();
            var window = new Window { Width = 412, Height = 800, Content = code.View };
            window.Show();
            code.Text = "abc abc";
            code.Select(3, 3);
            code.AddCursorAt(7);
            Assert.Equal(1, code.ExtraCursorCount);
            Assert.Equal(7, code.SelectionStart); // newest caret is primary
            // Simulate a single-caret backspace at the primary; replication fans it out.
            code.Editor.Document.Replace(6, 1, "");
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.Equal("ab ab", code.Text);
            Assert.True(code.Editor.Document.UndoStack.CanUndo);
            code.Editor.Document.UndoStack.Undo();
            Assert.Equal("abc abc", code.Text);
            window.Close();
        });
    }

    [Fact]
    public void FileMenu_ExposesSelectNextOccurrence_AndCompletionsStayOnPrimary()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-mc-" + Guid.NewGuid().ToString("N"));
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root);
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                shell.CreateProject();
                var editor = shell.WorkspaceView.Code;
                var code = (CodeSurface)editor.Surface;
                code.Text = "score = score + 1;\n";
                code.Caret = 1;
                editor.ToggleFileMenu();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Assert.True(editor.FileMenuOpen);
                Assert.Contains(window.GetVisualDescendants().OfType<Button>(), b => b.Name == "SelectNextOccurrence");
                editor.ToggleFileMenu();

                Assert.True(editor.SelectNextOccurrence());
                Assert.Equal("score", code.Text[code.SelectionStart..code.SelectionEnd]);
                Assert.True(editor.SelectNextOccurrence());
                Assert.Equal(1, code.ExtraCursorCount);
                // Primary caret is the only one completions/hover consult (DocumentEditor.SuggestCodeAsync uses Caret).
                Assert.Equal(code.SelectionEnd, code.Caret);
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }
}
