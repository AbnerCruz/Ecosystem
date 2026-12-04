using Lunet.Content;
using Lunet.Graphics;
using Lunet.Runtime.Graphics;

namespace Lunet.Studio.Shaders;

/// <summary>Compiles a vertex/fragment pair and reads pixels from the runtime's offscreen Vulkan target.</summary>
public static class ShaderPreview
{
    public const int Width = 384;
    public const int Height = 216;

    public const string InitialSource = """
        struct VertexOut {
            @builtin(position) position: vec4f,
            @location(0) uv: vec2f,
        };

        @vertex fn vs(@builtin(vertex_index) i: u32) -> VertexOut {
            let points = array(vec2f(-1, -1), vec2f(3, -1), vec2f(-1, 3));
            let p = points[i];
            return VertexOut(vec4f(p, 0, 1), p * vec2f(0.5, -0.5) + vec2f(0.5));
        }

        @fragment fn fs(in: VertexOut) -> @location(0) vec4f {
            return vec4f(in.uv.x, in.uv.y * 0.6, 0.85, 1);
        }
        """;

    public static string InitialMaterial(string shader) => $$"""
        {
          "version": 1,
          "shader": "{{System.Text.Json.JsonEncodedText.Encode(shader)}}",
          "vertex": "vs",
          "fragment": "fs",
          "blend": "opaque",
          "bindings": []
        }
        """;

    public static byte[] RenderMaterial(string json, Func<string, byte[]> read, CancellationToken token)
    {
        MaterialDefinition definition = MaterialDefinition.Parse(json);
        if (definition.Slots.Length != 0)
            throw new NotSupportedException("A prévia de tela inteira usa vertex_index. Slots personalizados são preenchidos pelo código do jogo.");
        token.ThrowIfCancellationRequested();
        using var backend = new WgpuGraphicsBackend();
        backend.Resize(Width, Height);
        var device = new GraphicsDevice(backend, Width, Height);
        device.Resize(Width, Height);
        var textures = new Dictionary<(string, TextureFilter), Texture2D>();
        try
        {
            using var material = GraphicsMaterial.Create(device, definition,
                path => System.Text.Encoding.UTF8.GetString(read(path)), (path, filter) =>
                {
                    if (textures.TryGetValue((path, filter), out var existing)) return existing;
                    var image = PngDecoder.Decode(read(path));
                    return textures[(path, filter)] = Texture2D.FromPixels(device, image.Width, image.Height, image.Rgba, filter);
                });
            return ReadFrame(backend, device, material.Bindings, token);
        }
        finally
        {
            foreach (var texture in textures.Values) texture.Dispose();
        }
    }

    public static byte[] Render(string source, string vertexEntry, string fragmentEntry, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var backend = new WgpuGraphicsBackend();
        backend.Resize(Width, Height);
        var device = new GraphicsDevice(backend, Width, Height);
        device.Resize(Width, Height);
        using var pipeline = device.CreateRenderPipeline(source, vertexEntry, fragmentEntry, [], [],
            new RasterState(blend: BlendMode.Opaque));
        using var bindings = pipeline.Bind([]);
        return ReadFrame(backend, device, bindings, cancellationToken);
    }

    private static byte[] ReadFrame(WgpuGraphicsBackend backend, GraphicsDevice device, RenderBindings bindings,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!backend.BeginFrame()) throw new InvalidOperationException("Não foi possível abrir o quadro Vulkan.");
        try
        {
            device.Clear(Color.Transparent);
            device.DrawPrimitives(bindings, [], 3);
        }
        finally { backend.EndFrame(true); }

        cancellationToken.ThrowIfCancellationRequested();
        var pixels = new byte[Width * Height * 4];
        backend.CopyScreenRgba(pixels);
        cancellationToken.ThrowIfCancellationRequested();
        return pixels;
    }
}
