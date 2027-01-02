using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Lunet.Client;
using Lunet.Client.Ui;
using Lunet.Client.Views;
using Lunet.Editor;

namespace Lunet.Tests;

/// <summary>
/// Explicit completions (Ctrl+Space / «Sugerir código»): open without a prefix, filter with a prefix, accept,
/// Esc closes, read-only is a no-op. Headless only — not DEVICE (ADD-0035 / NN-017).
/// </summary>
public sealed class CodeCompletionTests
{
    private static string NewRoot() => Path.Combine(Path.GetTempPath(), "lunet-completion-" + Guid.NewGuid().ToString("N"));

    private static void Wait(Task task)
    {
        var deadline = DateTime.UtcNow.AddSeconds(60);
        while (!task.IsCompleted && DateTime.UtcNow < deadline)
        {
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
        Assert.True(task.IsCompleted, "completion did not finish");
        task.GetAwaiter().GetResult();
    }

    private static (Window Window, LunetShell Shell, DocumentEditor Editor, CodeSurface Code) OpenEditor(string root)
    {
        var shell = new LunetShell(root);
        var window = new Window { Width = 412, Height = 915, Content = shell };
        window.Show();
        shell.CreateProject();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var editor = shell.WorkspaceView.Code;
        var code = Assert.IsType<CodeSurface>(editor.Surface);
        return (window, shell, editor, code);
    }

    [Fact]
    public void CtrlSpace_OpensCompletionsWithoutPrefix()
    {
        var root = NewRoot();
        try
        {
            UiSession.Run(() =>
            {
                var (window, shell, editor, code) = OpenEditor(root);
                code.Text = "using Lunet;\nusing Lunet.Graphics;\npublic sealed class G : Game\n{\n    void M() {  }\n}\n";
                code.Caret = code.Text.IndexOf("{  }", StringComparison.Ordinal) + 3;
                Wait(editor.AnalyzeNow());

                Assert.False(editor.IsCompletionOpen);
                var key = new KeyEventArgs
                {
                    RoutedEvent = InputElement.KeyDownEvent,
                    Key = Key.Space,
                    KeyModifiers = KeyModifiers.Control,
                };
                window.RaiseEvent(key);
                Assert.True(key.Handled);
                // OnKeyDown starts SuggestCodeAsync; wait until the list is open.
                var deadline = DateTime.UtcNow.AddSeconds(30);
                while (!editor.IsCompletionOpen && DateTime.UtcNow < deadline)
                {
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    Thread.Sleep(10);
                }
                Assert.True(editor.IsCompletionOpen);
                Assert.NotEmpty(editor.CompletionItems);
                Assert.True(editor.CompletionSelectedIndex >= 0);
                var popup = window.GetVisualDescendants().OfType<CodeCompletionPopup>().First(p => p.IsVisible);
                Assert.Equal("Lista de sugestões de código", Avalonia.Automation.AutomationProperties.GetName(popup));
                var row = popup.GetVisualDescendants().OfType<Border>()
                    .FirstOrDefault(b => (Avalonia.Automation.AutomationProperties.GetName(b) ?? "").StartsWith("Sugestão ", StringComparison.Ordinal));
                Assert.NotNull(row);
                Assert.True(row!.MinHeight >= LunetTokens.MinTouch - 0.5);
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void SuggestCode_FiltersByPrefix()
    {
        var root = NewRoot();
        try
        {
            UiSession.Run(() =>
            {
                var (window, _, editor, code) = OpenEditor(root);
                code.Text = "using Lunet;\nusing Lunet.Graphics;\npublic sealed class G : Game\n{\n    SpriteBatch b = null!;\n    void M() { b.Dr }\n}\n";
                code.Caret = code.Text.IndexOf("b.Dr", StringComparison.Ordinal) + 4;
                Wait(editor.SuggestCodeAsync());
                Assert.True(editor.IsCompletionOpen);
                Assert.Contains(editor.CompletionItems, c => c.Label == "Draw");
                Assert.All(editor.CompletionItems, c => Assert.Contains("Dr", c.Label, StringComparison.OrdinalIgnoreCase));
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void Accept_InsertsCompletionText()
    {
        var root = NewRoot();
        try
        {
            UiSession.Run(() =>
            {
                var (window, _, editor, code) = OpenEditor(root);
                code.Text = "using Lunet;\nusing Lunet.Graphics;\npublic sealed class G : Game\n{\n    SpriteBatch b = null!;\n    void M() { b.Dr }\n}\n";
                code.Caret = code.Text.IndexOf("b.Dr", StringComparison.Ordinal) + 4;
                Wait(editor.SuggestCodeAsync());
                Assert.Contains(editor.CompletionItems, c => c.Label == "Draw");
                while (editor.CompletionItems[editor.CompletionSelectedIndex].Label != "Draw")
                    Assert.True(editor.MoveCompletionSelection(+1));
                Assert.True(editor.AcceptSelectedCompletion());
                Assert.False(editor.IsCompletionOpen);
                Assert.Contains("b.Draw()", code.Text);
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void Escape_ClosesCompletionList()
    {
        var root = NewRoot();
        try
        {
            UiSession.Run(() =>
            {
                var (window, shell, editor, code) = OpenEditor(root);
                code.Text = "using Lunet;\npublic sealed class G : Game { void M() { int x = 1; } }\n";
                code.Caret = code.Text.IndexOf("int", StringComparison.Ordinal);
                Wait(editor.SuggestCodeAsync());
                Assert.True(editor.IsCompletionOpen);
                Assert.True(editor.HandleCompletionKey(Key.Escape));
                Assert.False(editor.IsCompletionOpen);
                code.Caret = code.Text.IndexOf("x", StringComparison.Ordinal);
                Wait(editor.SuggestCodeAsync());
                Assert.True(editor.IsCompletionOpen);
                Assert.True(shell.Back()); // BeforeBack → CloseCompletion
                Assert.False(editor.IsCompletionOpen);
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void SuggestCode_DoesNothingWhenReadOnly()
    {
        var root = NewRoot();
        try
        {
            UiSession.Run(() =>
            {
                var (window, _, editor, code) = OpenEditor(root);
                code.Text = "using Lunet;\nusing Lunet.Graphics;\npublic sealed class G : Game\n{\n    SpriteBatch b = null!;\n    void M() { b. }\n}\n";
                code.Caret = code.Text.IndexOf("b.", StringComparison.Ordinal) + 2;
                code.Editor.IsReadOnly = true;
                var before = code.Text;
                Wait(editor.SuggestCodeAsync());
                Assert.False(editor.IsCompletionOpen);
                Assert.Empty(editor.CompletionItems);
                Assert.Equal(before, code.Text);
                Assert.False(editor.AcceptSelectedCompletion());
                Assert.False(editor.HandleCompletionKey(Key.Escape));
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void KindName_IsPortuguese()
    {
        Assert.Equal("método", CodeCompletionPopup.KindName(CompletionKind.Method));
        Assert.Equal("palavra-chave", CodeCompletionPopup.KindName(CompletionKind.Keyword));
        Assert.Equal("propriedade", CodeCompletionPopup.KindName(CompletionKind.Property));
        Assert.Equal("classe", CodeCompletionPopup.KindName(CompletionKind.Class));
    }

    [Fact]
    public void Typing_WithListOpen_RefiltersSuggestions()
    {
        var root = NewRoot();
        try
        {
            UiSession.Run(() =>
            {
                var (window, _, editor, code) = OpenEditor(root);
                code.Text = "using Lunet;\nusing Lunet.Graphics;\npublic sealed class G : Game\n{\n    SpriteBatch b = null!;\n    void M() { b. }\n}\n";
                code.Caret = code.Text.IndexOf("b.", StringComparison.Ordinal) + 2;
                Wait(editor.SuggestCodeAsync());
                Assert.True(editor.IsCompletionOpen);
                Assert.True(editor.CompletionItems.Count > 1);

                var at = code.Caret;
                code.Replace(at, at, "Dr", at + 2);
                WaitUntil(() => editor.IsCompletionOpen
                    && editor.CompletionItems.Any(c => c.Label == "Draw")
                    && editor.CompletionItems.All(c => c.Label.Contains("Dr", StringComparison.OrdinalIgnoreCase)));
                Assert.Contains(editor.CompletionItems, c => c.Label == "Draw");
                Assert.All(editor.CompletionItems, c => Assert.Contains("Dr", c.Label, StringComparison.OrdinalIgnoreCase));
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void Accept_AfterTyping_ReplacesCurrentPrefixOnly()
    {
        var root = NewRoot();
        try
        {
            UiSession.Run(() =>
            {
                var (window, _, editor, code) = OpenEditor(root);
                code.Text = "using Lunet;\nusing Lunet.Graphics;\npublic sealed class G : Game\n{\n    SpriteBatch b = null!;\n    void M() { b. }\n}\n";
                code.Caret = code.Text.IndexOf("b.", StringComparison.Ordinal) + 2;
                Wait(editor.SuggestCodeAsync());
                Assert.True(editor.IsCompletionOpen);

                var at = code.Caret;
                code.Replace(at, at, "Dr", at + 2);
                WaitUntil(() => editor.IsCompletionOpen && editor.CompletionItems.Any(c => c.Label == "Draw"));
                while (editor.CompletionItems[editor.CompletionSelectedIndex].Label != "Draw")
                    Assert.True(editor.MoveCompletionSelection(+1));
                Assert.True(editor.AcceptSelectedCompletion());
                Assert.False(editor.IsCompletionOpen);
                Assert.Contains("b.Draw()", code.Text);
                Assert.DoesNotContain("b.DrDraw", code.Text);
                Assert.DoesNotContain("b.DrawDr", code.Text);
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void MovingCaretOutsideWord_ClosesCompletionList()
    {
        var root = NewRoot();
        try
        {
            UiSession.Run(() =>
            {
                var (window, _, editor, code) = OpenEditor(root);
                code.Text = "using Lunet;\nusing Lunet.Graphics;\npublic sealed class G : Game\n{\n    SpriteBatch b = null!;\n    void M() { b.Dr }\n}\n";
                code.Caret = code.Text.IndexOf("b.Dr", StringComparison.Ordinal) + 4;
                Wait(editor.SuggestCodeAsync());
                Assert.True(editor.IsCompletionOpen);
                Assert.True(editor.CompletionAnchor >= 0);

                // Leave the identifier: caret before the member access.
                code.Caret = code.Text.IndexOf("b.", StringComparison.Ordinal);
                WaitUntil(() => !editor.IsCompletionOpen);
                Assert.False(editor.IsCompletionOpen);
                Assert.Equal(-1, editor.CompletionAnchor);
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void EditingOutsideCurrentWord_ClosesCompletionList()
    {
        var root = NewRoot();
        try
        {
            UiSession.Run(() =>
            {
                var (window, _, editor, code) = OpenEditor(root);
                code.Text = "using Lunet;\nusing Lunet.Graphics;\npublic sealed class G : Game\n{\n    SpriteBatch b = null!;\n    void M() { b.Dr }\n}\n";
                code.Caret = code.Text.IndexOf("b.Dr", StringComparison.Ordinal) + 4;
                Wait(editor.SuggestCodeAsync());
                Assert.True(editor.IsCompletionOpen);
                var caretInWord = code.Caret;

                // An edit after the word leaves the caret inside it, and still closes the list.
                code.Editor.Document.Insert(code.Text.Length, "// fora\n");
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.Equal(caretInWord, code.Caret);
                Assert.False(editor.IsCompletionOpen);
                Assert.Equal(-1, editor.CompletionAnchor);

                // So does an edit before it.
                Wait(editor.SuggestCodeAsync());
                Assert.True(editor.IsCompletionOpen);
                code.Editor.Document.Insert(0, " ");
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.False(editor.IsCompletionOpen);
                Assert.Equal(-1, editor.CompletionAnchor);
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void TypingNonIdentifier_ClosesCompletionList()
    {
        var root = NewRoot();
        try
        {
            UiSession.Run(() =>
            {
                var (window, _, editor, code) = OpenEditor(root);
                code.Text = "using Lunet;\nusing Lunet.Graphics;\npublic sealed class G : Game\n{\n    SpriteBatch b = null!;\n    void M() { b.Dr }\n}\n";
                code.Caret = code.Text.IndexOf("b.Dr", StringComparison.Ordinal) + 4;
                Wait(editor.SuggestCodeAsync());
                Assert.True(editor.IsCompletionOpen);
                var at = code.Caret;
                code.Replace(at, at, " ", at + 1);
                WaitUntil(() => !editor.IsCompletionOpen);
                Assert.False(editor.IsCompletionOpen);
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    private static void WaitUntil(Func<bool> ready)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (!ready() && DateTime.UtcNow < deadline)
        {
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
        Assert.True(ready(), "condition did not become true");
    }
}
