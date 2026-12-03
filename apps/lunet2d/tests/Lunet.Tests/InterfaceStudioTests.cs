using System.Numerics;
using Lunet.Content;
using Lunet.Graphics;
using Lunet.Input;
using Lunet.UI;
using Lunet.Studio.Interface;

namespace Lunet.Tests;

public sealed class InterfaceStudioTests
{
    [Theory]
    [InlineData(360, 640)]
    [InlineData(640, 360)]
    public void AuthoredHudDrawsWithSafeAreaAndDispatchesTouchByName(int width, int height)
    {
        string source = InterfacePreviewSession.Add(InterfacePreviewSession.Initial, "hud", "exit", InterfaceElement.Button, "Voltar");
        using var target = new InterfacePreviewSession(source, width, height, true, _ => false, _ => throw new FileNotFoundException());
        byte[] frame = target.Frame();
        var button = (110 * width + 60) * 4;
        Assert.Equal(new byte[] { 60, 64, 95, 255 }, frame.AsSpan(button, 4).ToArray());
        target.PointerAt(new Vector2(60, 110), true, true, false);
        target.PointerAt(new Vector2(60, 110), false, false, true);
        Assert.Equal("start", target.LastEvent);
        Assert.Contains("exit", target.Ids);
    }

    [Fact]
    public void ListClippingAndScrollControlHitTesting()
    {
        const string json = """
            {
              "version":1,
              "root":{"id":"list","kind":"list","children":[
                  {"id":"first","kind":"button","extent":50},
                  {"id":"last","kind":"button","extent":50}
              ]}
            }
            """;
        var device = new GraphicsDevice(new HeadlessGraphicsBackend(), 100, 50);
        using var content = new ContentManager(new DirectoryContentSource(Path.GetTempPath()), device);
        using var layout = new InterfaceLayout(InterfaceLayout.Parse(json), device, content);
        layout.Arrange(new RectangleF(0, 0, 100, 50));
        var events = new List<string>();
        void Tap(float y)
        {
            var p = new Vector2(10, y);
            void OnEvent(string name, float? _) => events.Add(name);
            layout.Update(new Pointer(true, true, false, p), OnEvent);
            layout.Update(new Pointer(false, false, true, p), OnEvent);
        }
        Tap(75);
        Assert.Empty(events);
        layout.SetScroll("list", 50);
        Tap(24);
        Assert.Equal("last", Assert.Single(events));
    }
}
