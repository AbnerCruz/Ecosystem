using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Urbe.Client.Ui;
using Urbe.Client;

namespace Urbe.Client.Tests;

public sealed partial class HeadlessUiTests
{
    [Fact]
    public async Task TypedData_PhoneOpensFromCreateByTouch() => Assert.True(await Session.Dispatch<bool>(async () =>
    {
        var dir = Path.Combine(Path.GetTempPath(), "urbe-create-table-" + Guid.NewGuid().ToString("N"));
        var vault = Path.Combine(dir, "Cofre");
        Directory.CreateDirectory(vault);
        var previousState = UrbeApp.LocalStatePath;
        var previousRoot = MainView.TypedDataFolder;
        UrbeApp.LocalStatePath = Path.Combine(dir, "app", "state.json");
        MainView.TypedDataFolder = Path.Combine(dir, "typed");
        var view = new MainView(new FolderVaultStorage(_ => Task.FromResult<string?>(vault), Path.Combine(dir, "app", "sel.json")));
        var window = new Window { Width = 360, Height = 640, Content = view };
        async Task Tap(Control control)
        {
            Assert.True(control.IsEffectivelyVisible);
            var at = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
            Assert.True(window.ClientSize.Width > at.X && at.X > 0 && window.ClientSize.Height > at.Y && at.Y > 0);
            var finger = window.TouchBegin(at, RawInputModifiers.None);
            window.TouchEnd(finger, at, RawInputModifiers.None);
            await Settle(window, view);
        }
        async Task OpenCreate()
        {
            if (!view.Explorer.IsVisible)
            {
                await Tap(Named(view.Workspace, "Menu de navegação"));
                await Tap(Named(view.Workspace, "Pastas"));
            }
            await Tap(view.Explorer.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == "Nova nota"));
            await UntilDialogSays(view, "Criar");
        }
        IEnumerable<TextBlock> Entries() => view.Dialogs.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Text == "Tabela de dados");
        try
        {
            window.Show();
            await Settle(window, view);
            await OpenCreate();
            Assert.Empty(Entries());
            Assert.True(view.HandleSystemBack());
            await Settle(window, view);
            await view.OpenVaultAsync();
            await Settle(window, view);
            await UntilNotesSaved(view);
            var documents = view.Documents;
            Assert.NotNull(documents);
            Assert.Null(view.TypedDataPanel);
            await OpenCreate();
            await Tap(Assert.Single(Entries()));
            Assert.False(view.Dialogs.IsOpen);
            var panel = Assert.IsType<TypedDataPanel>(view.TypedDataPanel);
            Assert.True(panel.IsEffectivelyVisible);
            Assert.True(view.HandleSystemBack());
            Assert.False(panel.IsVisible);
            await Settle(window, view);
            await OpenCreate();
            await Tap(Assert.Single(Entries()));
            Assert.Same(documents, view.Documents);
            Assert.Same(panel, view.TypedDataPanel);
            Assert.True(panel.IsEffectivelyVisible);
            return true;
        }
        finally
        {
            window.Close();
            UrbeApp.LocalStatePath = previousState;
            MainView.TypedDataFolder = previousRoot;
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }, CancellationToken.None));
}
