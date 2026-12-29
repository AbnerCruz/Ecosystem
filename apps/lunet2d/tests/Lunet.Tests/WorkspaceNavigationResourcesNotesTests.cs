using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Lunet.Client;
using Lunet.Client.Shell;
using Lunet.Client.Views;
using Lunet.Core;

namespace Lunet.Tests;

/// <summary>
/// Empty Blank projects must reach Recursos and Notas without an existing asset or note file.
/// Persistent workspace entries + Explorer Novo + command palette cover the first sprite and first note.
/// </summary>
public sealed class WorkspaceNavigationResourcesNotesTests
{
    private static void Click(Button b)
    {
        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    }

    private static Button Named(Window w, string name) =>
        w.GetVisualDescendants().OfType<Button>().First(b => b.Name == name && b.IsEffectivelyVisible);

    private static (Window Window, LunetShell Shell) OpenBlank(string root, double width = 320)
    {
        var shell = new LunetShell(root) { HardwareKeyboard = false };
        var window = new Window { Width = width, Height = 720, Content = shell };
        window.Show();
        shell.CreateProject("Vazio", ProjectTemplate.Blank, "landscape");
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal(WorkspaceTab.Code, shell.State.Tab);
        Assert.Equal("Game.cs", shell.WorkspaceView.Code.OpenPath);
        return (window, shell);
    }

    [Theory]
    [InlineData(320)]
    [InlineData(960)]
    public void EmptyProject_OpensResourcesAndCreatesSpriteFromWorkspaceTab(double width)
    {
        var root = Directory.CreateTempSubdirectory("lunet-nav-res-").FullName;
        try
        {
            UiSession.Run(() =>
            {
                var (w, shell) = OpenBlank(root, width);
                Assert.Contains(w.GetVisualDescendants().OfType<Control>(), c => c.Name == "WorkspaceTabBar" && c.IsEffectivelyVisible);
                var recursos = Named(w, "WorkspaceTabArt");
                Assert.True(recursos.MinHeight >= 48);
                Assert.Equal("Recursos", Avalonia.Automation.AutomationProperties.GetName(recursos));
                Click(recursos);
                Assert.Equal(WorkspaceTab.Art, shell.State.Tab);
                var page = w.GetVisualDescendants().OfType<ResourcesPage>().Single(p => p.IsEffectivelyVisible);
                Assert.True(Named(w, "NewSprite").IsEffectivelyVisible);
                Assert.True(Named(w, "ImportFiles").IsEffectivelyVisible);
                Assert.Empty(page.Shown);

                Click(Named(w, "NewSprite"));
                var studio = Assert.IsType<SpriteStudioView>(shell.WorkspaceView.Studio);
                studio.Paint(1, 1, first: true); // marks dirty so Close writes .sprite.json
                Assert.True(shell.Back());
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.Equal(WorkspaceTab.Art, shell.State.Tab);
                page = w.GetVisualDescendants().OfType<ResourcesPage>().Single(p => p.IsEffectivelyVisible);
                Assert.Contains("Content/Textures/sprite-1.sprite.json", page.Shown);

                var openCode = shell.WorkspaceView.Code.OpenPath;
                Click(Named(w, "WorkspaceTabCode"));
                Assert.Equal(WorkspaceTab.Code, shell.State.Tab);
                Assert.Equal(openCode, shell.WorkspaceView.Code.OpenPath);
                w.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void EmptyProject_OpensNotesAndCreatesFirstNoteFromTabAndExplorerNew()
    {
        var root = Directory.CreateTempSubdirectory("lunet-nav-notes-").FullName;
        try
        {
            UiSession.Run(() =>
            {
                var (w, shell) = OpenBlank(root);
                var kept = shell.WorkspaceView.Code.OpenPath;
                Click(Named(w, "WorkspaceTabNotes"));
                Assert.Equal(WorkspaceTab.Notes, shell.State.Tab);
                Assert.Null(shell.WorkspaceView.Notes.OpenPath);
                Assert.Contains(w.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Nenhuma nota neste jogo" && t.IsEffectivelyVisible);
                var emptyNova = w.GetVisualDescendants().OfType<Button>()
                    .First(b => b.IsEffectivelyVisible && Avalonia.Automation.AutomationProperties.GetName(b) == "Nova nota");
                Click(emptyNova);
                Assert.Equal("Notes/nota-1.md", shell.WorkspaceView.Notes.OpenPath);
                Assert.Contains("# Nova nota", shell.Workspace.Read("Notes/nota-1.md"));

                Click(Named(w, "WorkspaceTabCode"));
                Assert.Equal(kept, shell.WorkspaceView.Code.OpenPath);

                shell.State.ShowPanel(SupportPanel.Explorer);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Click(Named(w, "ExplorerNewMenu"));
                Assert.True(Named(w, "ExplorerNewNote").IsEffectivelyVisible);
                Click(Named(w, "ExplorerNewNote"));
                Assert.Equal(WorkspaceTab.Notes, shell.State.Tab);
                Assert.Equal("Notes/nota-2.md", shell.WorkspaceView.Notes.OpenPath);
                w.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    /// <summary>
    /// filesux journey contract: ExplorerNewFile opens the create form (Cancelar) in one tap — not the Novo menu.
    /// </summary>
    [Fact]
    public void ExplorerNewFile_OpensCreateFormWithCancel_NotTheNovoMenu()
    {
        var root = Directory.CreateTempSubdirectory("lunet-nav-create-").FullName;
        try
        {
            UiSession.Run(() =>
            {
                var (w, shell) = OpenBlank(root);
                shell.State.ShowPanel(SupportPanel.Explorer);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                var neu = Named(w, "ExplorerNewFile");
                Assert.Equal("Novo arquivo C#", Avalonia.Automation.AutomationProperties.GetName(neu));
                Click(neu);
                Assert.True(Named(w, "ExplorerCancelCreate").IsEffectivelyVisible);
                Assert.True(Named(w, "ExplorerConfirmCreate").IsEffectivelyVisible);
                Assert.DoesNotContain(w.GetVisualDescendants().OfType<Button>(),
                    b => b.Name == "ExplorerNewResource" && b.IsEffectivelyVisible);
                Click(Named(w, "ExplorerCancelCreate"));
                Assert.False(shell.WorkspaceView.Explorer.CreationOpen);
                w.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void ExplorerNewMenu_AndCommandPalette_ReachResourcesImportAndNotes()
    {
        var root = Directory.CreateTempSubdirectory("lunet-nav-palette-").FullName;
        try
        {
            UiSession.Run(() =>
            {
                var (w, shell) = OpenBlank(root);
                shell.State.ShowPanel(SupportPanel.Explorer);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Click(Named(w, "ExplorerNewMenu"));
                Assert.True(Named(w, "ExplorerNewResource").IsEffectivelyVisible);
                Assert.True(Named(w, "ExplorerImport").IsEffectivelyVisible);
                Assert.True(Named(w, "ExplorerNewCsharp").IsEffectivelyVisible);
                Assert.True(Named(w, "ExplorerNewFolder").IsEffectivelyVisible);
                Click(Named(w, "ExplorerNewResource"));
                Assert.Equal(WorkspaceTab.Art, shell.State.Tab);
                Assert.Contains(w.GetVisualDescendants().OfType<ResourcesPage>(), p => p.IsEffectivelyVisible);
                Assert.Equal(SupportPanel.None, shell.State.Panel);

                shell.OpenPalette();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                var palette = shell.WorkspaceView.Support.Palette;
                Wait(palette.RefreshAsync());
                Assert.Contains(palette.Items, i => i.Title == "Ir para Recursos");
                Assert.Contains(palette.Items, i => i.Title == "Ir para Notas");
                Assert.Contains(palette.Items, i => i.Title == "Novo recurso…");
                Assert.Contains(palette.Items, i => i.Title == "Importar…");
                Assert.Contains(palette.Items, i => i.Title == "Nova nota");
                palette.Run(palette.Items.First(i => i.Title == "Ir para Notas"));
                Assert.Equal(WorkspaceTab.Notes, shell.State.Tab);
                w.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    private static void Wait(Task task)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!task.IsCompleted && DateTime.UtcNow < deadline)
        {
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
        task.GetAwaiter().GetResult();
    }
}
