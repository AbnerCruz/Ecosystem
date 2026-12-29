using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Lunet.Client;
using Lunet.Client.Views;
using Lunet.Compiler;
using Lunet.Editor;

namespace Lunet.Tests;

/// <summary>
/// Symbol hover / «Info do símbolo»: Roslyn signature + XML-doc summary, dismiss on type, command at caret.
/// Headless only — not DEVICE (ADD-0035 / NN-017).
/// </summary>
public sealed class CodeHoverTests
{
    private static string NewRoot() => Path.Combine(Path.GetTempPath(), "lunet-hover-" + Guid.NewGuid().ToString("N"));

    private static void Wait(Task task)
    {
        var deadline = DateTime.UtcNow.AddSeconds(60);
        while (!task.IsCompleted && DateTime.UtcNow < deadline)
        {
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
        Assert.True(task.IsCompleted, "hover task did not finish");
        task.GetAwaiter().GetResult();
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
    public void Analyzer_Hover_MethodFieldAndLocal_ShowSignatures()
    {
        const string src = """
            using Lunet;
            public sealed class Player : Game
            {
                int score;
                /// <summary>Impulso vertical do pulo.</summary>
                public void Jump(float force) { var height = force * 2; height++; }
            }
            """;
        var a = new CodeAnalyzer(new LoadedAssembliesReferenceProvider(typeof(Lunet.Game).Assembly));
        a.SetFile("Player.cs", src);

        var jump = a.GetHover("Player.cs", src.IndexOf("Jump(", StringComparison.Ordinal) + 1)!;
        Assert.Contains("Jump", jump.Signature, StringComparison.Ordinal);
        Assert.Contains("force", jump.Signature, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Method", jump.Kind);
        Assert.Contains("Impulso", jump.Documentation ?? "", StringComparison.Ordinal);

        var score = a.GetHover("Player.cs", src.IndexOf("score", StringComparison.Ordinal) + 1)!;
        Assert.Contains("score", score.Signature, StringComparison.Ordinal);
        Assert.Equal("Field", score.Kind);

        var height = a.GetHover("Player.cs", src.IndexOf("height++", StringComparison.Ordinal) + 1)!;
        Assert.Contains("height", height.Signature, StringComparison.Ordinal);
        Assert.Equal("Local", height.Kind);
    }

    [Fact]
    public void Analyzer_Hover_WhitespaceAndComment_ReturnsNull()
    {
        const string src = "using Lunet;\npublic class A : Game { int x; /* c */ // tip\n void M() { x++; } }\n";
        var a = new CodeAnalyzer(new LoadedAssembliesReferenceProvider(typeof(Lunet.Game).Assembly));
        a.SetFile("A.cs", src);
        Assert.Null(a.GetHover("A.cs", src.IndexOf("  int", StringComparison.Ordinal) + 1)); // space before int
        Assert.Null(a.GetHover("A.cs", src.IndexOf("/* c", StringComparison.Ordinal) + 2));
        Assert.Null(a.GetHover("A.cs", src.IndexOf("// tip", StringComparison.Ordinal) + 3));
    }

    [Fact]
    public void ShowSymbolInfo_UsesCaretPosition()
    {
        var root = NewRoot();
        try
        {
            UiSession.Run(() =>
            {
                var (window, _, editor, code) = OpenEditor(root);
                code.Text = "using Lunet;\npublic sealed class G : Game\n{\n    int score;\n    void M() { score++; }\n}\n";
                Wait(editor.AnalyzeNow());
                code.Caret = code.Text.IndexOf("score++", StringComparison.Ordinal) + 2;
                Wait(editor.ShowSymbolInfoAsync());
                Assert.True(editor.IsHoverOpen);
                Assert.Contains("score", editor.HoverSignature ?? "", StringComparison.Ordinal);
                var popup = window.GetVisualDescendants().OfType<CodeHoverPopup>().First(p => p.IsVisible);
                Assert.Equal("CodeHoverPopup", popup.Name);
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void Typing_ClosesHoverTooltip()
    {
        var root = NewRoot();
        try
        {
            UiSession.Run(() =>
            {
                var (window, _, editor, code) = OpenEditor(root);
                code.Text = "using Lunet;\npublic sealed class G : Game { void Jump(float force) { } void M() { Jump(1); } }\n";
                Wait(editor.AnalyzeNow());
                code.Caret = code.Text.IndexOf("Jump(1)", StringComparison.Ordinal) + 1;
                Wait(editor.ShowSymbolInfoAsync());
                Assert.True(editor.IsHoverOpen);
                var at = code.Caret;
                code.Replace(at, at, "x", at + 1);
                WaitUntil(() => !editor.IsHoverOpen);
                Assert.False(editor.IsHoverOpen);
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void CtrlI_OpensSymbolInfoAtCaret()
    {
        var root = NewRoot();
        try
        {
            UiSession.Run(() =>
            {
                var (window, shell, editor, code) = OpenEditor(root);
                code.Text = "using Lunet;\npublic sealed class G : Game { int score; void M() { score++; } }\n";
                Wait(editor.AnalyzeNow());
                code.Caret = code.Text.IndexOf("score++", StringComparison.Ordinal) + 1;
                var key = new KeyEventArgs
                {
                    RoutedEvent = InputElement.KeyDownEvent,
                    Key = Key.I,
                    KeyModifiers = KeyModifiers.Control,
                };
                window.RaiseEvent(key);
                Assert.True(key.Handled);
                WaitUntil(() => editor.IsHoverOpen);
                Assert.Contains("score", editor.HoverSignature ?? "", StringComparison.Ordinal);
                Assert.True(shell.Back()); // CloseHover
                Assert.False(editor.IsHoverOpen);
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }
}
