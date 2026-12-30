using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.VisualTree;
using Lunet.Client;
using Lunet.Client.Shell;
using Lunet.Client.Views;

namespace Lunet.Tests;

/// <summary>
/// Multi-cursor on the Avalonia <see cref="CodeSurface"/> (LUNET-559), driven by the same key, text and pointer
/// events the person sends. Headless — not DEVICE (ADD-0035).
/// </summary>
public sealed class MultiCursorSurfaceTests
{
    private static void Pump() => Avalonia.Threading.Dispatcher.UIThread.RunJobs();

    private static void InSurface(string text, int caret, Action<Window, CodeSurface> test) => UiSession.Run(() =>
    {
        var code = new CodeSurface();
        var window = new Window { Width = 412, Height = 800, Content = code.View };
        window.Show();
        try
        {
            code.Text = text;
            code.Caret = caret;
            code.Focus();
            Pump();
            window.UpdateLayout();
            test(window, code);
        }
        finally { window.Close(); }
    });

    private static void InShell(Action<Window, LunetShell, DocumentEditor, CodeSurface> test)
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-mc-" + Guid.NewGuid().ToString("N"));
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root);
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                try
                {
                    shell.CreateProject();
                    Pump();
                    window.UpdateLayout();
                    var editor = shell.WorkspaceView.Code;
                    test(window, shell, editor, (CodeSurface)editor.Surface);
                }
                finally { window.Close(); }
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    private static void Press(Window window, PhysicalKey key, RawInputModifiers mods = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, mods);
        window.KeyReleaseQwerty(key, mods);
        Pump();
    }

    private static void Type(Window window, string text)
    {
        window.KeyTextInput(text);
        Pump();
    }

    private static int[] Starts(CodeSurface code) => code.AllSelections().Select(s => s.Start).ToArray();

    private static Point PointAt(Window window, CodeSurface code, int offset)
    {
        var view = code.Editor.TextArea.TextView;
        var position = new AvaloniaEdit.TextViewPosition(code.Editor.Document.GetLocation(offset));
        var at = view.GetVisualPosition(position, AvaloniaEdit.Rendering.VisualYPosition.LineMiddle) - view.ScrollOffset;
        return view.TranslatePoint(at, window)!.Value;
    }

    [Fact]
    public void CtrlD_AccumulatesOccurrences_TypingReplacesAll_UndoIsOneStep_EscLeavesOne() => InShell((window, _, _, code) =>
    {
        const string source = "foo bar foo baz foo\n";
        code.Text = source;
        code.Caret = 1;
        code.Focus();
        Pump();

        Press(window, PhysicalKey.D, RawInputModifiers.Control);
        Assert.Equal(source, code.Text); // AvaloniaEdit's own Ctrl+D (delete line) must not run
        Assert.Equal("foo", code.Text[code.SelectionStart..code.SelectionEnd]);
        Press(window, PhysicalKey.D, RawInputModifiers.Control);
        Assert.Equal(8, code.SelectionStart);
        Press(window, PhysicalKey.D, RawInputModifiers.Control);
        Assert.Equal([0, 8, 16], Starts(code));
        Assert.False(code.SelectNextOccurrence());

        Type(window, "X");
        Assert.Equal("X bar X baz X\n", code.Text);
        Assert.Equal([1, 7, 13], Starts(code));
        Assert.Equal(13, code.Caret); // the primary stays the same caret

        Press(window, PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal(source, code.Text);
        Assert.Equal([0, 8, 16], Starts(code));
        Press(window, PhysicalKey.Y, RawInputModifiers.Control);
        Assert.Equal("X bar X baz X\n", code.Text);
        Assert.Equal([1, 7, 13], Starts(code));

        Press(window, PhysicalKey.Escape);
        Assert.Equal(0, code.ExtraCursorCount);
        Assert.Equal(13, code.Caret);
        Type(window, "Y");
        Assert.Equal("X bar X baz XY\n", code.Text);
    });

    [Fact]
    public void SelectNextOccurrence_KeepsGoingAfterWrappingAround() => InSurface("a1 a1 a1 a1", 7, (_, code) =>
    {
        for (var i = 0; i < 4; i++) Assert.True(code.SelectNextOccurrence());
        Assert.Equal([0, 3, 6, 9], Starts(code));
        Assert.False(code.SelectNextOccurrence());
    });

    [Fact]
    public void AltClick_AddsACaret_AndAPlainClickGoesBackToOne() => InSurface("abc\nabc\nabc", 1, (window, code) =>
    {
        var at = PointAt(window, code, 5);
        window.MouseDown(at, MouseButton.Left, RawInputModifiers.Alt);
        window.MouseUp(at, MouseButton.Left, RawInputModifiers.Alt);
        Pump();
        Assert.Equal([1, 5], Starts(code));
        Assert.Equal(1, code.Caret);
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        using (var frame = window.CaptureRenderedFrame()) Assert.NotNull(frame);

        Type(window, "z");
        Assert.Equal("azbc\nazbc\nabc", code.Text);

        var other = PointAt(window, code, 12);
        window.MouseDown(other, MouseButton.Left);
        window.MouseUp(other, MouseButton.Left);
        Pump();
        Assert.Equal(0, code.ExtraCursorCount);
    });

    [Fact]
    public void DeleteAndArrows_ApplyToEveryCaret() => InSurface("abc\nabc\nabc", 2, (window, code) =>
    {
        code.AddCursorAt(6);
        Press(window, PhysicalKey.Backspace);
        Assert.Equal("ac\nac\nabc", code.Text);
        Press(window, PhysicalKey.Delete);
        Assert.Equal("a\na\nabc", code.Text);
        Assert.Equal([1, 3], Starts(code));

        Press(window, PhysicalKey.ArrowLeft);
        Assert.Equal([0, 2], Starts(code));
        Press(window, PhysicalKey.ArrowDown);
        Assert.Equal([2, 4], Starts(code));
        Press(window, PhysicalKey.ArrowUp);
        Assert.Equal([0, 2], Starts(code));
        Press(window, PhysicalKey.ArrowRight, RawInputModifiers.Shift);
        Assert.All(code.AllSelections(), s => Assert.Equal(1, s.Length));
        Type(window, "Q");
        Assert.Equal("Q\nQ\nabc", code.Text);

        Press(window, PhysicalKey.Enter);
        Assert.Equal("Q\n\nQ\n\nabc", code.Text);
        code.Undo();
        Assert.Equal("Q\nQ\nabc", code.Text);
        Assert.Equal(1, code.ExtraCursorCount);
    });

    [Fact]
    public void Paste_GoesToEveryCaret_AsOneUndoStep() => UiSession.RunAsync(async () =>
    {
        var code = new CodeSurface();
        var window = new Window { Width = 412, Height = 800, Content = code.View };
        window.Show();
        try
        {
            code.Text = "abc abc";
            code.Select(0, 3);
            code.SelectNextOccurrence();
            code.Focus();
            Pump();
            await window.Clipboard!.SetTextAsync("ZZ");
            window.KeyPressQwerty(PhysicalKey.V, RawInputModifiers.Control);
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (code.Text == "abc abc" && DateTime.UtcNow < deadline) { await Task.Delay(10); Pump(); }
            Pump();
            Assert.Equal("ZZ ZZ", code.Text);
            Assert.Equal([2, 5], Starts(code));
            code.Undo();
            Assert.Equal("abc abc", code.Text);
            Assert.Equal([0, 4], Starts(code));
        }
        finally { window.Close(); }
    });

    [Fact]
    public void SystemKeyboard_TypesAndDeletesAtEveryCaret() => InSurface("abc abc", 1, (window, code) =>
    {
        code.AddCursorAt(5);
        var ime = new AndroidImeSimulator(window, AndroidImeSimulator.ClientOf(code.Editor.TextArea)!);
        ime.CommitText("q");
        Pump();
        Assert.Equal("aqbc aqbc", code.Text);
        Assert.Equal([2, 7], Starts(code));
        ime.DeleteSurroundingText(1, 0);
        Pump();
        Assert.Equal("abc abc", code.Text);
        Assert.Equal([1, 5], Starts(code));

        ime.SetComposingText("x");
        ime.SetComposingText("xy");
        ime.CommitText("xy");
        Pump();
        Assert.Equal("axybc axybc", code.Text);
        Assert.Equal(1, code.ExtraCursorCount);
    });

    [Fact]
    public void CodeBarKeys_KeepPairsAndMoveEveryCaret() => InShell((_, _, editor, code) =>
    {
        code.Text = "a b";
        code.Caret = 0;
        code.Focus();
        Pump();
        var bar = editor.Keyboard!;
        code.AddCursorAt(2);
        bar.Shortcut("(");
        Assert.Equal("()a ()b", code.Text);
        Assert.Equal([1, 5], Starts(code));
        bar.Shortcut(CodeKeys.Right);
        Assert.Equal([2, 6], Starts(code));
    });

    [Fact]
    public void FileMenuAndPalette_SelectTheNextOccurrence() => InShell((window, shell, editor, code) =>
    {
        code.Text = "score = score + score;\n";
        code.Caret = 1;
        editor.ToggleFileMenu();
        Pump();
        window.UpdateLayout();
        var button = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "SelectNextOccurrence");
        Assert.Equal("Selecionar próxima ocorrência", Avalonia.Automation.AutomationProperties.GetName(button));
        button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Pump();
        Assert.False(editor.FileMenuOpen);
        Assert.Equal("score", code.Text[code.SelectionStart..code.SelectionEnd]);

        shell.OpenPalette();
        Pump();
        var palette = shell.WorkspaceView.Support.Palette;
        palette.SetQuery(">Selecionar próxima ocorrência");
        Pump();
        palette.Run(palette.Items.First(i => i.Title == "Selecionar próxima ocorrência"));
        Pump();
        Assert.Equal([0, 8], Starts(code));
    });

    [Fact]
    public void Completion_ReadsThePrimaryCaret_AndEscClosesTheListFirst() => InShell((window, _, editor, code) =>
    {
        code.Text = "using Lunet;\npublic sealed class G : Game\n{\n    int alphaValue;\n    int betaValue;\n    void M() { alpha; beta; }\n}\n";
        var primary = code.Text.IndexOf("alpha;", StringComparison.Ordinal) + 5;
        var extra = code.Text.IndexOf("beta;", StringComparison.Ordinal) + 4;
        code.Caret = primary;
        code.Focus();
        code.AddCursorAt(extra);
        Wait(editor.AnalyzeNow());
        Wait(editor.SuggestCodeAsync());
        Pump();
        Assert.True(editor.IsCompletionOpen);
        Assert.Contains(editor.CompletionItems, i => i.Label == "alphaValue");
        Assert.DoesNotContain(editor.CompletionItems, i => i.Label == "betaValue");

        Press(window, PhysicalKey.Escape);
        Assert.False(editor.IsCompletionOpen);
        Assert.Equal(1, code.ExtraCursorCount);
        Press(window, PhysicalKey.Escape);
        Assert.Equal(0, code.ExtraCursorCount);
    });

    private static void Wait(Task task)
    {
        var deadline = DateTime.UtcNow.AddSeconds(60);
        while (!task.IsCompleted && DateTime.UtcNow < deadline) { Pump(); Thread.Sleep(10); }
        Assert.True(task.IsCompleted);
        task.GetAwaiter().GetResult();
    }
}
