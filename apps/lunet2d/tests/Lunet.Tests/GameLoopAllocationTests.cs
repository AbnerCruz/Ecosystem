using System.Numerics;
using Lunet.Content;
using Lunet.Graphics;
using Lunet.Runtime;
namespace Lunet.Tests;
/// <summary>LUNET-547 §5.2: after warm-up, a frame of the game loop with 500 sprites allocates nothing (no GC per sprite or per frame).</summary>
[Collection("Frame allocation")]
public sealed class GameLoopAllocationTests
{
    private sealed class G : Game
    {
        SpriteBatch _b = null!; Texture2D _t = null!;
        protected override void LoadContent() { _b = new SpriteBatch(GraphicsDevice); _t = Texture2D.CreateSolid(GraphicsDevice, 8, 8, Color.White); }
        protected override void Update(GameTime time) { }
        protected override void Draw(GameTime time) { GraphicsDevice.Clear(Color.Black); _b.Begin(); for (int i = 0; i < 500; i++) _b.Draw(_t, new Vector2(i, i), Color.White); _b.End(); }
    }
    [Fact]
    public void TheGameLoop_AllocatesNothingPerFrame_AfterWarmUp()
    {
        var host = new GameHost(new G(), new HeadlessGraphicsBackend(), new DirectoryContentSource(Path.GetTempPath()));
        Assert.True(host.Start(720, 1280));
        var bytes = Allocation.Steady(() => { for (int i = 0; i < 200; i++) host.Tick(1d / 60); }, () => { for (int i = 0; i < 100; i++) host.Tick(1d / 60); });
        Assert.Equal(0, bytes);
        host.Stop();
    }
}
