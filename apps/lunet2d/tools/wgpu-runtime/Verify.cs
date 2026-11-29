#:project ../../src/Lunet.Runtime/Lunet.Runtime.csproj
using Lunet;
using Lunet.Graphics;
using Lunet.Runtime.Graphics;

var w = 33;
var h = 32;
using var backend = new WgpuGraphicsBackend();
backend.Resize(w, h);
var host = new GameHost(new Scene(), backend);
if (!host.Start(w, h)) throw host.Fault!;
for (int i = 0; i < 3; i++)
{
    if (!backend.BeginFrame()) throw new Exception("begin");
    host.Tick(1.0/30);
    if (host.IsFaulted) throw host.Fault!;
    backend.EndFrame(true);
}
byte[] pixels = new byte[w * h * 4];
backend.CopyScreenRgba(pixels);
void Expect(int x, int y, uint expected)
{
    uint actual = BitConverter.ToUInt32(pixels, (y * w + x) * 4);
    if (actual != expected) throw new Exception($"pixel {x},{y} = {actual:X8}, expected {expected:X8}");
}
Expect(32,16,Color.Black.PackedRgba);
Expect(0,0,new Color(0,0,255).PackedRgba);
Expect(7,7,new Color(255,0,0).PackedRgba);
Expect(7,12,new Color(0,0,255).PackedRgba);
for (int i = 0; i < 5; i++) Expect(4 + i * 4, 22, i == 1 ? new Color(255,0,255).PackedRgba : i == 3 ? Color.Black.PackedRgba : new Color(255,0,0).PackedRgba);
host.Stop();
Console.WriteLine("GameHost Vulkan readback matched expected pixels");
sealed class Scene : Game
{
    readonly static BlendState[] blends = [BlendState.Alpha, BlendState.Additive, BlendState.Opaque, BlendState.Multiply, BlendState.Premultiplied];
    SpriteBatch batch = null!;
    Texture2D red = null!;
    RenderTarget2D target = null!;
    bool initialized;
    protected override void Initialize()
    {
        Configuration.VirtualWidth = 32;
        Configuration.VirtualHeight = 32;
    }
    protected override void LoadContent()
    {
        batch = new(GraphicsDevice);
        red = Texture2D.CreateSolid(GraphicsDevice, 1,1,new Color(255,0,0));
        target = new(GraphicsDevice, 8,8,TextureFilter.Point);
    }
    protected override void Draw(GameTime _)
    {
        if (!initialized)
        {
            GraphicsDevice.SetRenderTarget(target);
            GraphicsDevice.Clear(new Color(0,0,255));
            batch.Begin(BlendState.Opaque);
            batch.Draw(red, new RectangleF(0, 0, 8, 4), Color.White);
            batch.End();
            GraphicsDevice.SetRenderTarget(null);
            initialized = true;
        }
        GraphicsDevice.Clear(new Color(0,0,255));
        batch.Begin(BlendState.Opaque);
        batch.Draw(target.Texture, new RectangleF(4, 4, 8, 8), Color.White);
        batch.End();
        for (int i = 0; i < blends.Length; i++)
        {
            batch.Begin(blends[i]);
            batch.Draw(red, new RectangleF(4 + i * 4, 22, 2, 2), Color.White);
            batch.End();
        }
    }
    protected override void UnloadContent() { target.Dispose(); red.Dispose(); }
}
