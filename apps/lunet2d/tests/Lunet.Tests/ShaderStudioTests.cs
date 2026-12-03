using Avalonia.Controls;
using Avalonia.LogicalTree;
using AvaloniaEdit;
using Lunet.Client;
using Lunet.Client.Views;
using Lunet.Core;

namespace Lunet.Tests;

public sealed class ShaderStudioTests
{
    [Fact]
    public void ShaderSourceSurvivesGlobalCreationThenReopensInProjectStudio()
    {
        string root = Path.Combine(Path.GetTempPath(), "lunet-wgsl-" + Guid.NewGuid().ToString("N"));
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root);
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                try
                {
                    var studios = shell.Home.ShowStudios();
                    string path = ShaderStudioView.NewPath(studios.Storage);
                    var view = studios.OpenShader(path);
                    var editor = view.GetLogicalDescendants().OfType<TextEditor>().Single();
                    Assert.Equal("WGSL", editor.SyntaxHighlighting?.Name);
                    var edited = editor.Text.Replace("0.85", "0.25", StringComparison.Ordinal);
                    Assert.NotEqual(edited, editor.Text);
                    editor.Text = edited;
                    Assert.True(view.Close());
                    Assert.Equal(edited, studios.Storage.ReadText(path));
                    Assert.True(studios.Activate(path));
                    window.UpdateLayout();
                    Assert.Equal(edited, studios.Studio!.GetLogicalDescendants().OfType<TextEditor>().Single().Text);
                    Assert.True(studios.Back());

                    shell.CreateProject();
                    var imported = shell.WorkspaceView.ResourcesTab.Import("shader.wgsl", studios.Storage.ReadBytes(path));
                    Assert.Equal("Content/Shaders/shader.wgsl", imported);
                    shell.WorkspaceView.OpenFile(imported);
                    window.UpdateLayout();
                    var projectView = Assert.IsType<ShaderStudioView>(shell.WorkspaceView.Studio);
                    Assert.Equal(edited, projectView.GetLogicalDescendants().OfType<TextEditor>().Single().Text);
                    Assert.Equal(ProjectAssetKind.Shader, ProjectAssetCatalog.Build([imported]).Single().Kind);
                }
                finally { window.Close(); }
            });
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
