using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Lunet.Client.Ui;

namespace Lunet.Tests;

public sealed class StudioSheetDetentTests
{
    private static (Window, StudioSheet) Open()
    {
        var sheet = new StudioSheet { VerticalAlignment = Avalonia.Layout.VerticalAlignment.Bottom };
        sheet.Add("Ferramentas", () => new TextBlock { Text = "x" });
        sheet.Fit(640, 190);
        var window = new Window { Width = 320, Height = 640, Content = new Panel { Children = { sheet } } };
        window.Show();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        return (window, sheet);
    }

    [Fact]
    public void ExpandButton_CyclesMediumAndLarge()
    {
        UiSession.Run(() =>
        {
            var (window, sheet) = Open();
            sheet.Open("Ferramentas");
            Assert.Equal(SheetDetent.Medium, sheet.Detent);
            Assert.Equal(190, sheet.Height);
            var large = sheet.GetLogicalDescendants().OfType<Button>().Single(b => b.Name == "SheetLarge");
            large.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(SheetDetent.Large, sheet.Detent);
            Assert.Equal(640 * 0.78, sheet.Height, 1);
            large.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(190, sheet.Height);
            sheet.Expanded = false;
            Assert.Equal(SheetDetent.Peek, sheet.Nearest(sheet.Height));
            Assert.False(large.IsVisible);
            window.Close();
        });
    }

    [Fact]
    public void DraggingTheHeader_SettlesOnTheNearestDetent()
    {
        UiSession.Run(() =>
        {
            var (window, sheet) = Open();
            sheet.Open("Ferramentas");
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            double top = 640 - sheet.Height + 10;
            window.MouseDown(new Point(60, top), MouseButton.Left);
            window.MouseMove(new Point(60, top - 260));
            window.MouseUp(new Point(60, top - 260), MouseButton.Left);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.Equal(SheetDetent.Large, sheet.Detent);
            Assert.Equal(SheetDetent.Medium, sheet.Nearest(200));
            Assert.Equal(SheetDetent.Peek, sheet.Nearest(60));
            window.Close();
        });
    }

    [Fact]
    public void StudioTitle_StaysOnOneLine_OnA320Phone()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-title-" + Guid.NewGuid().ToString("N"));
        try
        {
            UiSession.Run(() =>
            {
                var shell = new Lunet.Client.LunetShell(root);
                var window = new Window { Width = 320, Height = 640, Content = shell };
                window.Show();
                shell.CreateProject();
                var studio = shell.WorkspaceView.NewSprite();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                var title = studio.GetLogicalDescendants().OfType<TextBlock>().First(t => t.Name == "StudioTitle");
                Assert.True(title.Bounds.Height < title.FontSize * 2, $"título com {title.Bounds.Height:0} px de altura");
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }
}
