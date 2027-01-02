using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using AvaloniaEdit;
using AvaloniaEdit.Rendering;
using Lunet.Client;
using Lunet.Client.Shell;
using Lunet.Client.Ui;
using Lunet.Client.Views;
using Lunet.Compiler;
using Lunet.Editor;

namespace Lunet.Tests;

/// <summary>
/// Symbol hover / «Info do símbolo»: Roslyn signature + XML-doc summary, dismissed by typing, scrolling or leaving.
/// Headless only — not DEVICE (ADD-0035 / NN-017).
/// </summary>
public sealed class CodeHoverTests
{
    private const string Source = """
        using Lunet;
        using Lunet.Graphics;
        public sealed class Player : Game
        {
            int score;
            /// <summary>Impulso de <see cref="Player"/>.</summary>
            public void Jump(float force)
            {
                var height = force * 2;
                height++;
            }
            void M(SpriteBatch b)
            {
                // Jump
                Jump(1);
                score++;
                b.Begin();
            }
        }
        """;

    private static int At(string marker) => Source.IndexOf(marker, StringComparison.Ordinal);

    private static async Task Until(Func<bool> ready, string what)
    {
        var watch = Stopwatch.StartNew();
        while (!ready())
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30), "tempo esgotado: " + what);
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }

    private static void WithEditor(double width, Func<Window, LunetShell, DocumentEditor, CodeSurface, Task> body, string text = Source)
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-hover-" + Guid.NewGuid().ToString("N"));
        try
        {
            UiSession.RunAsync(async () =>
            {
                var shell = new LunetShell(root);
                var window = new Window { Width = width, Height = 800, Content = shell };
                window.Show();
                try
                {
                    shell.CreateProject();
                    shell.State.SelectTab(WorkspaceTab.Code);
                    var editor = shell.WorkspaceView.Code;
                    var code = Assert.IsType<CodeSurface>(editor.Surface);
                    code.Text = text;
                    await editor.AnalyzeNow();
                    Layout(window);
                    await body(window, shell, editor, code);
                }
                finally { window.Close(); }
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    private static void Layout(Window window)
    {
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    }

    /// <summary>The middle of the character at <paramref name="offset"/>, in window coordinates.</summary>
    private static Point CharPoint(Window window, CodeSurface code, int offset)
    {
        Layout(window);
        var view = code.Editor.TextArea.TextView;
        view.EnsureVisualLines();
        var doc = code.Editor.Document;
        var left = view.GetVisualPosition(new TextViewPosition(doc.GetLocation(offset)), VisualYPosition.LineMiddle);
        var right = view.GetVisualPosition(new TextViewPosition(doc.GetLocation(offset + 1)), VisualYPosition.LineMiddle);
        var middle = new Point((left.X + right.X) / 2, left.Y) - view.ScrollOffset;
        return view.TranslatePoint(middle, window)!.Value;
    }

    private static async Task Hover(Window window, DocumentEditor editor, CodeSurface code, int offset)
    {
        window.MouseMove(CharPoint(window, code, offset));
        await Until(() => editor.IsHoverOpen, "hover");
    }

    [Fact]
    public void MouseHover_ShowsSignatureOfMethodFieldAndLocal() => WithEditor(1200, async (window, _, editor, code) =>
    {
        window.MouseMove(CharPoint(window, code, At("Jump(1)") + 1));
        Assert.False(editor.IsHoverOpen); // only after the dwell
        await Until(() => editor.IsHoverOpen, "hover do método");
        Assert.Equal("void Player.Jump(float force)", editor.HoverSignature);
        Assert.Equal("Impulso de Player.", editor.HoverDocumentation);
        var popup = window.GetVisualDescendants().OfType<CodeHoverPopup>().Single();
        Assert.Equal("CodeHoverPopup", popup.Name);
        Assert.Equal("Informação do símbolo", AutomationProperties.GetName(popup));

        // Moving inside the same word keeps it.
        window.MouseMove(CharPoint(window, code, At("Jump(1)") + 3));
        Assert.True(editor.IsHoverOpen);

        await Hover(window, editor, code, At("score++") + 2);
        Assert.Equal("int Player.score", editor.HoverSignature);
        Assert.Null(editor.HoverDocumentation);

        await Hover(window, editor, code, At("height++") + 2);
        Assert.Equal("float height", editor.HoverSignature);

        await Hover(window, editor, code, At("Begin") + 1);
        Assert.StartsWith("void SpriteBatch.Begin(", editor.HoverSignature);
        Assert.False(string.IsNullOrWhiteSpace(editor.HoverDocumentation));

        window.MouseMove(new Point(2, 2));
        Assert.False(editor.IsHoverOpen);
    });

    [Fact]
    public void MouseHover_OnWhitespaceCommentOrPunctuation_ShowsNothing() => WithEditor(1200, async (window, _, editor, code) =>
    {
        foreach (var offset in new[] { At("    int score") + 1, At("// Jump") + 4, At("(1)"), At("Jump(1)") - 1 })
        {
            window.MouseMove(CharPoint(window, code, offset));
            await Task.Delay(900, TestContext.Current.CancellationToken);
            Assert.False(editor.IsHoverOpen, $"hover indevido em {offset}: {editor.HoverSignature}");
        }
    });

    [Fact]
    public void Typing_ClosesHoverTooltip() => WithEditor(1200, async (window, _, editor, code) =>
    {
        code.Focus();
        code.Caret = At("score++");
        await Hover(window, editor, code, At("Jump(1)") + 1);
        window.KeyTextInput("x");
        Assert.False(editor.IsHoverOpen);

        // Typing during the dwell cancels the pending lookup.
        window.MouseMove(CharPoint(window, code, At("height++") + 1));
        window.KeyTextInput("y");
        await Task.Delay(900, TestContext.Current.CancellationToken);
        Assert.False(editor.IsHoverOpen);
    });

    [Fact]
    public void Scrolling_ClosesHover_AndHoverFollowsTheScrolledText() => WithEditor(1200, async (window, _, editor, code) =>
    {
        var padding = string.Concat(Enumerable.Repeat("// linha\n", 80));
        code.Text = padding + Source + "\n" + padding;
        await editor.AnalyzeNow();
        Layout(window);
        var view = code.Editor.TextArea.TextView;
        var scroll = code.Editor.GetVisualDescendants().OfType<ScrollViewer>().First();
        scroll.Offset = new Vector(0, view.GetVisualTopByDocumentLine(81));
        Layout(window);
        Assert.True(view.ScrollOffset.Y > 0);
        await Hover(window, editor, code, padding.Length + At("score++") + 1);
        Assert.Equal("int Player.score", editor.HoverSignature);
        scroll.Offset = scroll.Offset + new Vector(0, 40);
        Layout(window);
        Assert.False(editor.IsHoverOpen);
    });

    [Fact]
    public void TouchCommand_UsesCaretPosition_At320() => WithEditor(320, async (window, shell, editor, code) =>
    {
        shell.HardwareKeyboard = false;
        code.Caret = At("score++") + 5; // right after the identifier
        editor.ToggleFileMenu();
        Layout(window);
        var button = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ShowSymbolInfo");
        Assert.Equal("Info do símbolo", AutomationProperties.GetName(button));
        Assert.True(button.Bounds.Height >= LunetTokens.MinTouch - 0.5);
        var at = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
        var finger = window.TouchBegin(at, RawInputModifiers.None);
        window.TouchEnd(finger, at, RawInputModifiers.None);
        await Until(() => editor.IsHoverOpen, "menu do arquivo");
        Assert.False(editor.FileMenuOpen);
        Assert.Equal("int Player.score", editor.HoverSignature);
        Layout(window);
        var popup = window.GetVisualDescendants().OfType<CodeHoverPopup>().Single();
        var host = (Control)popup.Parent!;
        Assert.True(popup.Bounds.Left >= 0 && popup.Bounds.Right <= host.Bounds.Width + 0.5, $"{popup.Bounds} em {host.Bounds}");
        Assert.True(popup.Bounds.Top >= 0 && popup.Bounds.Bottom <= host.Bounds.Height + 0.5, $"{popup.Bounds} em {host.Bounds}");
        Assert.True(shell.Back());
        Assert.False(editor.IsHoverOpen);

        code.Caret = At("height++") + 2;
        shell.OpenPalette("Info do símbolo");
        var palette = shell.WorkspaceView.Support.Palette;
        await palette.RefreshAsync();
        palette.Run(palette.Items.First(i => i.Title == "Info do símbolo"));
        await Until(() => editor.IsHoverOpen, "paleta");
        await Task.Delay(300, TestContext.Current.CancellationToken);
        Assert.Equal("float height", editor.HoverSignature);
    });

    [Fact]
    public void CtrlI_OpensSymbolInfoAtCaret() => WithEditor(1200, async (window, _, editor, code) =>
    {
        code.Focus();
        code.Caret = At("Jump(1)") + 1;
        window.KeyPress(Key.I, RawInputModifiers.Control, PhysicalKey.I, null);
        await Until(() => editor.IsHoverOpen, "Ctrl+I");
        Assert.Equal("void Player.Jump(float force)", editor.HoverSignature);
        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Assert.False(editor.IsHoverOpen);
    });

    [Fact]
    public void Analyzer_ExactHover_IgnoresGapsAndComments()
    {
        var a = new CodeAnalyzer(new LoadedAssembliesReferenceProvider(typeof(Lunet.Game).Assembly));
        a.SetFile("Player.cs", Source);
        Assert.Null(a.GetHoverAt("Player.cs", At("    int score") + 1, TestContext.Current.CancellationToken));
        Assert.Null(a.GetHoverAt("Player.cs", At("// Jump") + 4, TestContext.Current.CancellationToken));
        Assert.Null(a.GetHoverAt("Player.cs", At("Impulso") + 1, TestContext.Current.CancellationToken));
        Assert.Null(a.GetHoverAt("Player.cs", Source.Length, TestContext.Current.CancellationToken));
        Assert.Equal("Local", a.GetHoverAt("Player.cs", At("height++"), TestContext.Current.CancellationToken)!.Kind);
    }
}
