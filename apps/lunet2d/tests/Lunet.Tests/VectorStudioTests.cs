using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using AvaloniaEdit;
using Lunet.Client.Views;
using Lunet.Content;
using Lunet.Core;

namespace Lunet.Tests;

public sealed class VectorStudioTests
{
    [Fact]
    public void ExportDrawsActualGeometryAndRejectsExternalReferences()
    {
        string root = Path.Combine(Path.GetTempPath(), "lunet-svg-" + Guid.NewGuid().ToString("N"));
        try
        {
            UiSession.Run(() =>
            {
                const string source = """
                    <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 16 16">
                      <g transform="translate(3 2)">
                        <path d="M0 0 L10 0 Q10 10 0 10 Z" fill="#ff0000"/>
                      </g>
                    </svg>
                    """;
                var storage = new StudioAssetWorkspace(root);
                const string path = "Content/Vectors/shape.svg";
                storage.WriteText(path, source);
                var view = new VectorStudioView(storage, path, () => { });
                var window = new Window { Width = 412, Height = 915, Content = view };
                window.Show();
                try
                {
                    var buttons = view.GetLogicalDescendants().OfType<Button>().ToArray();
                    buttons.Single(button => button.Name == "VectorExportPng")
                        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    var image = PngDecoder.Decode(storage.ReadBytes("Content/Vectors/shape.png"));
                    Assert.Equal(256, image.Width);
                    int red = (60 * image.Width + 62) * 4;
                    Assert.Equal(new byte[] { 255, 0, 0, 255 }, image.Rgba.AsSpan(red, 4).ToArray());
                    Assert.Equal(0, image.Rgba[3]);

                    var editor = view.GetLogicalDescendants().OfType<TextEditor>().Single();
                    editor.Text = """<svg xmlns="http://www.w3.org/2000/svg"><image href="https://example.org/texture.png"/></svg>""";
                    Assert.False(view.Close());
                    Assert.Equal(source, storage.ReadText(path));
                }
                finally { window.Close(); }
            });
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void ASvgEndingInANewline_OpensAndSaves_ButInstructionsAreStillRefused()
    {
        string root = Path.Combine(Path.GetTempPath(), "lunet-svg-nl-" + Guid.NewGuid().ToString("N"));
        try
        {
            UiSession.Run(() =>
            {
                var storage = new StudioAssetWorkspace(root);
                const string path = "Content/Vectors/nl.svg";
                const string source = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 8 8\"><rect width=\"8\" height=\"8\" fill=\"#00ff00\"/></svg>\n";
                storage.WriteText(path, source);
                var view = new VectorStudioView(storage, path, () => { });
                var editor = view.GetLogicalDescendants().OfType<TextEditor>().Single();
                editor.Text = source + "\n";
                Assert.True(view.Close());
                Assert.Equal(source + "\n", storage.ReadText(path));

                var refused = new VectorStudioView(storage, path, () => { });
                refused.GetLogicalDescendants().OfType<TextEditor>().Single().Text = "<?xml-stylesheet href=\"x.css\"?>" + source;
                Assert.False(refused.Close());
                Assert.Equal(source + "\n", storage.ReadText(path));
            });
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }
}
