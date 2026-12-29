using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Lunet.Client;
using Lunet.Client.Shell;
using Lunet.Client.Views;

namespace Lunet.Tests;

/// <summary>
/// Medium/wide workspace (≥ <see cref="ShellState.ExpandedMinWidth"/>): Explorer as a fixed column (never a drawer),
/// support beside or under the editor without covering it, and short landscape keeping the editor visible. Compact
/// widths (320 / 600 / 800×400) keep the phone behaviour.
/// </summary>
public sealed class WorkspaceWideLayoutTests
{
    private static (Window Window, LunetShell Shell) Open(string root, double width, double height)
    {
        var shell = new LunetShell(root) { HardwareKeyboard = false };
        var window = new Window { Width = width, Height = height, Content = shell };
        window.Show();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        shell.CreateProject();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        return (window, shell);
    }

    private static bool Shows(Window w, string name) =>
        w.GetVisualDescendants().OfType<Control>().Any(c => c.Name == name && c.IsEffectivelyVisible && c.Bounds.Width > 0 && c.Bounds.Height > 0);

    private static Rect BoundsIn(Control c, Visual relative) =>
        new(c.TranslatePoint(default, relative) ?? default, c.Bounds.Size);

    private static bool Overlaps(Rect a, Rect b) =>
        a.Width > 0 && a.Height > 0 && b.Width > 0 && b.Height > 0
        && a.Left < b.Right && b.Left < a.Right && a.Top < b.Bottom && b.Top < a.Bottom;

    private static void AssertNoOverlap(Window w, params Control[] parts)
    {
        for (int i = 0; i < parts.Length; i++)
        for (int j = i + 1; j < parts.Length; j++)
        {
            if (!parts[i].IsEffectivelyVisible || !parts[j].IsEffectivelyVisible) continue;
            var a = BoundsIn(parts[i], w);
            var b = BoundsIn(parts[j], w);
            Assert.False(Overlaps(a, b), $"{parts[i].Name ?? parts[i].GetType().Name} overlaps {parts[j].Name ?? parts[j].GetType().Name}: {a} vs {b}");
        }
    }

    private static void AssertEditorVisible(LunetShell shell, Window w, double minHeight = 80)
    {
        var code = shell.WorkspaceView.Code;
        Assert.True(code.IsAttachedToVisualTree());
        Assert.True(code.IsEffectivelyVisible);
        Assert.True(code.Bounds.Width >= 100, $"editor width {code.Bounds.Width}");
        Assert.True(code.Bounds.Height >= minHeight, $"editor height {code.Bounds.Height} at {w.Width}×{w.Height}");
    }

    [Theory]
    [InlineData(320, 640)]
    [InlineData(600, 800)]
    [InlineData(800, 400)] // phone landscape under the expanded breakpoint: drawer / compact unchanged
    public void CompactWidths_KeepDrawerExplorer_AndEditorVisible(double width, double height)
    {
        var root = Directory.CreateTempSubdirectory("lunet-wide-compact-").FullName;
        try
        {
            UiSession.Run(() =>
            {
                var (w, shell) = Open(root, width, height);
                Assert.Equal(ShellLayout.Compact, shell.State.Layout);
                Assert.False(Shows(w, "ExplorerColumn"));
                AssertEditorVisible(shell, w, height <= 400 ? 60 : 80);

                shell.State.ShowPanel(SupportPanel.Explorer);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.True(Shows(w, "ExplorerDrawer"));
                Assert.False(Shows(w, "ExplorerColumn"));

                shell.State.ShowPanel(SupportPanel.None);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                AssertEditorVisible(shell, w, height <= 400 ? 60 : 80);
                AssertNoOverlap(w, shell.WorkspaceView.Code);
                w.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Theory]
    [InlineData(840, 900)]
    [InlineData(1200, 800)]
    public void ExpandedWidths_PinExplorerBesideEditor_WithoutDrawer(double width, double height)
    {
        var root = Directory.CreateTempSubdirectory("lunet-wide-exp-").FullName;
        try
        {
            UiSession.Run(() =>
            {
                var (w, shell) = Open(root, width, height);
                Assert.Equal(ShellLayout.Expanded, shell.State.Layout);
                Assert.True(Shows(w, "ExplorerColumn"));
                Assert.False(Shows(w, "ExplorerDrawer"));
                Assert.False(Shows(w, "ExplorerScrim"));
                AssertEditorVisible(shell, w);

                var explorer = w.GetVisualDescendants().OfType<Border>().First(c => c.Name == "ExplorerColumn");
                AssertNoOverlap(w, explorer, shell.WorkspaceView.Code);

                // CI journey names (filesux) stay on the Explorer even when it is a column instead of a drawer.
                Assert.Contains(w.GetVisualDescendants().OfType<Control>(), c => c.Name == "ExplorerNewFile");
                Assert.Contains(w.GetVisualDescendants().OfType<Control>(), c => c.Name == "ExplorerNewMenu");
                Assert.True(Shows(w, "WorkspaceTabBar"));
                Assert.Contains(w.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Código" && t.IsEffectivelyVisible);
                w.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Theory]
    [InlineData(840, 900, false)]  // portrait expanded → support under the editor
    [InlineData(1200, 800, true)]  // landscape → support column
    [InlineData(840, 400, true)]   // short landscape → support column, editor keeps height
    public void ExpandedSupport_DocksBesideOrBelow_WithoutCoveringEditor(double width, double height, bool beside)
    {
        var root = Directory.CreateTempSubdirectory("lunet-wide-support-").FullName;
        try
        {
            UiSession.Run(() =>
            {
                var (w, shell) = Open(root, width, height);
                Assert.Equal(beside, shell.State.SupportBeside(width, height));

                shell.State.ShowPanel(SupportPanel.Console);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.True(shell.WorkspaceView.Support.IsEffectivelyVisible);
                AssertEditorVisible(shell, w, height <= ShellState.ShortHeightMax ? 80 : 100);

                if (beside)
                {
                    Assert.True(Shows(w, "SupportColumn"));
                    Assert.False(Shows(w, "SupportBottom"));
                    var column = w.GetVisualDescendants().OfType<Border>().First(c => c.Name == "SupportColumn");
                    AssertNoOverlap(w, column, shell.WorkspaceView.Code);
                }
                else
                {
                    Assert.True(Shows(w, "SupportBottom"));
                    Assert.False(Shows(w, "SupportColumn"));
                    var bottom = w.GetVisualDescendants().OfType<Border>().First(c => c.Name == "SupportBottom");
                    AssertNoOverlap(w, bottom, shell.WorkspaceView.Code);
                }

                // Title in the top bar must not be clipped to empty.
                Assert.False(string.IsNullOrWhiteSpace(shell.State.Project));
                var title = w.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Text == shell.State.Project);
                Assert.NotNull(title);
                Assert.True(title!.Bounds.Width > 0 && title.Bounds.Height > 0);
                w.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void ShortExpandedLandscape_KeyboardCollapsesSupport_EditorStaysVisible()
    {
        var root = Directory.CreateTempSubdirectory("lunet-wide-short-kb-").FullName;
        try
        {
            UiSession.Run(() =>
            {
                var (w, shell) = Open(root, 900, 400);
                Assert.True(shell.State.ShortHeight);
                shell.State.ShowPanel(SupportPanel.Problems);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.True(Shows(w, "SupportColumn"));

                shell.WorkspaceView.Code.ShowKeyboard();
                shell.SetKeyboard(true);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.False(Shows(w, "SupportColumn")); // collapsed: keyboard must not hide the editor
                AssertEditorVisible(shell, w, 80);

                shell.WorkspaceView.Code.HideKeyboard();
                shell.SetKeyboard(false);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.True(Shows(w, "SupportColumn"));
                w.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    /// <summary>
    /// Regression: Rebuild with the system keyboard open must not hide expanded support on a tall/wide window.
    /// Only short landscape (height ≤ <see cref="ShellState.ShortHeightMax"/>) collapses the side column.
    /// </summary>
    [Theory]
    [InlineData(1200, 1600, false)]
    [InlineData(840, 400, true)]
    public void ExpandedSupport_RebuildWithKeyboardOpen_CollapsesOnlyWhenShort(double width, double height, bool collapsesSide)
    {
        var root = Directory.CreateTempSubdirectory("lunet-wide-kb-rebuild-").FullName;
        try
        {
            UiSession.Run(() =>
            {
                var (w, shell) = Open(root, width, height);
                Assert.Equal(collapsesSide, shell.State.ShortHeight);
                shell.State.ShowPanel(SupportPanel.Console);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.True(shell.WorkspaceView.Support.IsEffectivelyVisible);

                shell.WorkspaceView.Code.ShowKeyboard();
                shell.SetKeyboard(true);
                // The defect: a rebuild while the keyboard is open cleared SupportColumn on every expanded size.
                shell.WorkspaceView.Rebuild();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                if (collapsesSide)
                {
                    Assert.True(Shows(w, "SupportColumn") is false);
                    AssertEditorVisible(shell, w, 80);
                }
                else
                {
                    Assert.True(
                        Shows(w, "SupportColumn") || Shows(w, "SupportBottom"),
                        "tall expanded: support must survive keyboard + Rebuild");
                    Assert.True(shell.WorkspaceView.Support.IsEffectivelyVisible);
                    AssertEditorVisible(shell, w, 100);
                }
                w.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void ShellState_ShortHeightOnlyWhenExpandedAndLow()
    {
        var s = new ShellState();
        Assert.False(s.Resize(412, 400));
        Assert.Equal(ShellLayout.Compact, s.Layout);
        Assert.False(s.ShortHeight); // compact never flips short-height (phone behaviour unchanged)

        Assert.True(s.Resize(ShellState.ExpandedMinWidth, 900));
        Assert.Equal(ShellLayout.Expanded, s.Layout);
        Assert.False(s.ShortHeight);

        Assert.True(s.Resize(900, 400));
        Assert.True(s.ShortHeight);
        Assert.True(s.SupportBeside(900, 400));
        Assert.False(s.SupportBeside(840, 900)); // portrait expanded → under the editor

        Assert.True(s.Resize(600, 400));
        Assert.Equal(ShellLayout.Compact, s.Layout);
        Assert.False(s.ShortHeight);
    }
}
