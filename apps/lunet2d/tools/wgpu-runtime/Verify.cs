#:project ../../src/Lunet.Runtime/Lunet.Runtime.csproj
using System.Runtime.InteropServices;
using System.Numerics;
using Lunet;
using Lunet.Graphics;
using Lunet.Content;
using Lunet.Runtime.Graphics;

var w = 33;
var h = 32;
using var backend = new WgpuGraphicsBackend();
backend.Resize(w, h);
var scene = new Scene(backend);
var host = new GameHost(scene, backend);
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
Expect(23,16,new Color(0,255,0).PackedRgba);
Expect(23,9,new Color(0,255,0).PackedRgba);
Expect(10,16,new Color(255,0,0).PackedRgba);
Expect(20,16,new Color(255,255,0).PackedRgba);
for (int i = 0; i < 5; i++) Expect(4 + i * 4, 22, i == 1 ? new Color(255,0,255).PackedRgba : i == 3 ? Color.Black.PackedRgba : new Color(255,0,0).PackedRgba);
int shaderPixel = (4 * w + 20) * 4;
if (pixels[shaderPixel] is < 127 or > 128 || pixels[shaderPixel + 1] is < 63 or > 64 ||
    pixels[shaderPixel + 2] != 0 || pixels[shaderPixel + 3] != 255)
    throw new Exception($"legacy shader output: {Convert.ToHexString(pixels.AsSpan(shaderPixel, 4))}");
int otherShaderPixel = (4 * w + 26) * 4;
if (pixels[otherShaderPixel] != 0 || pixels[otherShaderPixel + 1] is < 63 or > 64)
    throw new Exception("Um uniform posterior sobrescreveu o draw anterior.");
Expect(4, 28, new Color(0,255,0).PackedRgba);
Expect(23, 28, new Color(255,0,0).PackedRgba);
host.Stop();
var computed = scene.Output!.GetAwaiter().GetResult();
uint[] expected = [3, 7, 21, 101];
if (!System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(computed).SequenceEqual(expected))
    throw new Exception("Os valores de compute não conferem.");
{
    var device = new GraphicsDevice(backend, w, h);
    device.Resize(w, h);
    using var content = new ContentManager(new MaterialContent(), device);
    using var material = content.LoadGraphicsMaterial("Materials/test.material.json");
    if (!backend.BeginFrame()) throw new Exception("material frame");
    using var previousTarget = new RenderTarget2D(device, 7, 7);
    device.SetRenderTarget(previousTarget);
    using (device.BeginRenderPass(null, Color.Black))
    {
        try
        {
            using var nested = device.BeginRenderPass(null);
            throw new Exception("O dispositivo aceitou uma passagem aninhada.");
        }
        catch (InvalidOperationException) { }
        device.DrawPrimitives(material.Bindings, [], 3, clip: new RectangleF(8, 8, 17, 16));
    }
    if (device.RenderTarget != previousTarget) throw new Exception("A passagem não restaurou o alvo anterior.");
    device.SetRenderTarget(null);
    backend.EndFrame(true);
    backend.CopyScreenRgba(pixels);
    Expect(16, 15, new Color(0, 64, 0).PackedRgba);
    Expect(3, 3, Color.Black.PackedRgba);
}
{
    var device = new GraphicsDevice(backend, w, h);
    device.Resize(w, h);
    using var blue = Texture2D.CreateSolid(device, 1, 1, new Color(0, 0, 255));
    using var yellow = Texture2D.CreateSolid(device, 1, 1, new Color(255, 255, 0));
    using var actor = device.CreateSpatialSprite(blue, Vector2.One, new(0.5f, 0.5f));
    using var ground = device.CreateSpatialQuad(yellow, [new(-1, 1, -1), new(1, 1, -1), new(1, -1, -1), new(-1, -1, -1)]);
    var camera = new Camera3D(Matrix4x4.CreateLookAt(new(0, 0, 3), Vector3.Zero, Vector3.UnitY),
        Matrix4x4.CreateOrthographic(2, 2, 0.1f, 20));
    var opaque = new MeshDrawState { Cull = MeshCullMode.Back };
    if (!backend.BeginFrame()) throw new Exception("spatial sprite frame");
    using (device.BeginRenderPass(null, Color.Black, clearDepth: 1))
    {
        actor.DrawBillboard(camera, Vector3.Zero, Vector2.One, BillboardMode.Cylindrical, state: opaque);
        ground.Draw(camera, Matrix4x4.Identity, opaque);
    }
    backend.EndFrame(true);
    backend.CopyScreenRgba(pixels);
    Expect(16, 15, new Color(0, 0, 255).PackedRgba);
    Expect(3, 3, new Color(255, 255, 0).PackedRgba);
}
{
    var device = new GraphicsDevice(backend, w, h);
    device.Resize(w, h);
    using var storage = device.CreateStorageBuffer(4);
    using var compute = device.CreateComputePipeline("""
        @group(0) @binding(0) var<storage, read_write> result: u32;
        @compute @workgroup_size(1) fn main() { result = 128u; }
        """, [StorageAccess.ReadWrite]);
    using var pipeline = device.CreateRenderPipeline("""
        @group(0) @binding(0) var<storage, read> result: u32;
        @vertex fn vs(@builtin(vertex_index) i: u32) -> @builtin(position) vec4f {
            let p = array(vec2f(-1,-1), vec2f(3,-1), vec2f(-1,3));
            return vec4f(p[i], 0, 1);
        }
        @fragment fn fs() -> @location(0) vec4f { return vec4f(f32(result) / 255, 0, 0, 1); }
        """, "vs", "fs", [], [RenderBindingKind.Storage], new RasterState(blend: BlendMode.Opaque));
    using var group = pipeline.Bind([RenderBinding.Storage(storage)]);
    if (!backend.BeginFrame()) throw new Exception("compute interoperability frame");
    device.Dispatch(compute, [storage], 1);
    using (device.BeginRenderPass(null, Color.Black))
        device.DrawPrimitives(group, [], 3);
    backend.EndFrame(true);
    backend.CopyScreenRgba(pixels);
    Expect(16, 15, new Color(128, 0, 0).PackedRgba);
}
{
    var device = new GraphicsDevice(backend, w, h);
    device.Resize(w, h);
    using var content = new ContentManager(new MaterialContent(), device);
    using var composition = content.LoadSpatialComposition("Compositions/pond.composition.json");
    var camera = composition.CreateCamera("principal", (float)w / h);
    if (!backend.BeginFrame()) throw new Exception("composition frame");
    using (device.BeginRenderPass(null, composition.Background, 1))
        composition.Draw(camera, Matrix4x4.Identity);
    backend.EndFrame(true);
    backend.CopyScreenRgba(pixels);
    Expect(14, 22, new Color(0, 0, 255).PackedRgba);
    Expect(21, 22, new Color(0, 255, 0).PackedRgba);
    Expect(30, 10, new Color(12, 14, 18).PackedRgba);
}
{
    const string shader = """
        @vertex fn vs(@builtin(vertex_index) i: u32) -> @builtin(position) vec4f {
            let p = array(vec2f(-1,-1), vec2f(3,-1), vec2f(-1,3));
            return vec4f(p[i], 0.5, 1);
        }
        @fragment fn fs() -> @location(0) vec4f { return vec4f(1.0, 0, 0, 1); }
        """;
    var device = new GraphicsDevice(backend, w, h);
    device.Resize(w, h);
    var write = new StencilFace(DepthCompare.Always, pass: StencilOperation.Replace);
    var read = new StencilFace(DepthCompare.Equal, pass: StencilOperation.Keep);
    using var writer = device.CreateRenderPipeline(shader, "vs", "fs", [], [], new RasterState(blend: BlendMode.Opaque)
        { Stencil = new StencilState(write, write), ColorMask = ColorWriteChannels.None });
    using var reader = device.CreateRenderPipeline(shader, "vs", "fs", [], [], new RasterState(blend: BlendMode.Opaque)
        { Stencil = new StencilState(read, read, writeMask: 0) });
    using var writeGroup = writer.Bind([]);
    using var readGroup = reader.Bind([]);
    if (!backend.BeginFrame()) throw new Exception("stencil frame");
    using (device.BeginRenderPass(null, Color.Black, clearStencil: 0))
        device.DrawPrimitives(writeGroup, [], 3, clip: new RectangleF(8, 8, 16, 16), stencilReference: 2);
    backend.EndFrame(true);
    backend.CopyScreenRgba(pixels);
    Expect(16, 15, Color.Black.PackedRgba);
    if (!backend.BeginFrame()) throw new Exception("stencil read frame");
    using (device.BeginRenderPass(null))
        device.DrawPrimitives(readGroup, [], 3, stencilReference: 2);
    backend.EndFrame(true);
    backend.CopyScreenRgba(pixels);
    Expect(16, 15, new Color(255, 0, 0).PackedRgba);
    Expect(2, 2, Color.Black.PackedRgba);
}
{
    var device = new GraphicsDevice(backend, w, h);
    device.Resize(w, h);
    using var hdr = new RenderTarget2D(device, 4, 4, RenderTargetFormat.Rgba16Float, TextureFilter.Point);
    using var srgb = new RenderTarget2D(device, 4, 4, RenderTargetFormat.Rgba8Srgb, TextureFilter.Point);
    const string shader = """
        @vertex fn vs(@builtin(vertex_index) i: u32) -> @builtin(position) vec4f {
            let p = array(vec2f(-1,-1), vec2f(3,-1), vec2f(-1,3));
            return vec4f(p[i], 0, 1);
        }
        @fragment fn fs() -> @location(0) vec4f { return vec4f(2, -1, 0.5, 1); }
        """;
    using var pipeline = device.CreateRenderPipeline(shader, "vs", "fs", [], [], new RasterState(blend: BlendMode.Opaque));
    using var group = pipeline.Bind([]);
    if (!backend.BeginFrame()) throw new Exception("format frame");
    using (device.BeginRenderPass(hdr, Color.Black))
    {
        device.DrawPrimitives(group, [], 3);
        try { hdr.Dispose(); throw new Exception("Descarte indevido do alvo ativo."); }
        catch (InvalidOperationException) when (!hdr.IsDisposed) { }
    }
    var native = new byte[4 * 4 * hdr.BytesPerPixel];
    hdr.CopyPixels(native);
    var values = MemoryMarshal.Cast<byte, Half>(native);
    if ((float)values[0] != 2 || (float)values[1] != -1 || (float)values[2] != 0.5f)
        throw new Exception("As amostras HDR foram limitadas durante escrita ou leitura.");
    using (device.BeginRenderPass(srgb, Color.Black)) device.DrawPrimitives(group, [], 3);
    var encoded = new byte[4 * 4 * srgb.BytesPerPixel];
    srgb.CopyPixels(encoded);
    if (encoded[0] != 255 || encoded[1] != 0 || encoded[2] is < 187 or > 188)
        throw new Exception("O attachment sRGB não codificou a saída linear.");
    var batch = new SpriteBatch(device);
    using (device.BeginRenderPass(null, Color.Black))
    {
        batch.Begin(BlendState.Opaque);
        batch.Draw(hdr.Texture, new RectangleF(0, 0, w, h), Color.White);
        batch.End();
    }
    backend.EndFrame(true);
    backend.CopyScreenRgba(pixels);
    int middle = (15 * w + 16) * 4;
    if (pixels[middle] != 255 || pixels[middle + 1] != 0 || pixels[middle + 2] is < 127 or > 128)
        throw new Exception("SpriteBatch não amostrou o attachment HDR.");
}
Console.WriteLine("GameHost Vulkan readback matched expected pixels");
sealed class Scene(WgpuGraphicsBackend nativeBackend) : Game
{
    readonly static BlendState[] blends = [BlendState.Alpha, BlendState.Additive, BlendState.Opaque, BlendState.Multiply, BlendState.Premultiplied];
    SpriteBatch batch = null!;
    Texture2D red = null!;
    RenderTarget2D target = null!;
    Shader shader = null!;
    Mesh3D near = null!, far = null!;
    Texture2D transparent = null!;
    Camera3D camera = null!;
    StorageBuffer storage = null!;
    ComputePipeline compute = null!;
    RenderTarget2D programTarget = null!;
    GraphicsBuffer positions = null!, offsets = null!, parameters = null!, indices = null!;
    RenderPipeline program = null!;
    RenderBindings bindings = null!;
    public Task<byte[]>? Output { get; private set; }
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
        try
        {
            using var invalid = Shader.FromFragmentSource(GraphicsDevice, "void main() { outColor = ; }");
            throw new Exception("GLSL inválido foi aceito.");
        }
        catch (ShaderCompileException exception) when (exception.Message.Contains("ERROR:", StringComparison.Ordinal))
        {
            Console.WriteLine(exception.Message);
        }
        shader = Shader.FromFragmentSource(GraphicsDevice, """
            uniform vec3 uWeights;
            uniform float uAmount;
            uniform vec4 uBias;
            uniform vec2 uScale;
            void main() {
                vec4 c = texture(uTex, vUv * uScale) * vColor;
                float level = dot(c.rgb, uWeights);
                outColor = vec4(mix(c.rgb, vec3(level), uAmount), c.a) + uBias;
            }
            """);
        shader.SetVector3("uWeights", new(0, 1, 0));
        shader.SetFloat("uAmount", 0.5f);
        shader.SetVector4("uBias", new(0, 0.25f, 0, 0));
        shader.SetVector2("uScale", new(1, 1));

        var caps = GraphicsDevice.Capabilities;
        if (caps.Backend != "wgpu" || caps.MaxTextureDimension2D <= 0 || !caps.SpatialDrawing || !caps.GlslSpriteShaders ||
            !caps.Instancing || !caps.WgslDrawing || caps.Render is not { MaxVertexSlots: > 1, MaxUniformBytes: > 0 })
            throw new Exception("Capabilities do adaptador incompletas.");
        Console.WriteLine($"{caps.Backend}: {caps.Adapter} ({caps.Acceleration})");
        if (GraphicsDevice.ComputeLimits is not { MaxWorkgroupsPerAxis: > 0 }) throw new Exception("Compute indisponível.");
        try
        {
            using var invalid = GraphicsDevice.CreateComputePipeline("@compute fn broken{", []);
            throw new Exception("WGSL inválido foi aceito.");
        }
        catch (ShaderCompileException exception) when (exception.Message.Contains("wgsl:", StringComparison.Ordinal))
        {
            Console.WriteLine(exception.Message);
        }
        compute = GraphicsDevice.CreateComputePipeline("""
            @group(0) @binding(0) var<storage, read_write> values: array<u32>;
            @compute @workgroup_size(1) fn twice(@builtin(global_invocation_id) id: vec3u) {
                values[id.x] = values[id.x] * 2u + 1u;
            }
            """, [StorageAccess.ReadWrite], "twice");
        storage = GraphicsDevice.CreateStorageBuffer(16);
        storage.Write<uint>([1u, 3u, 10u, 50u]);
        if (!GraphicsDevice.SupportsSpatialDrawing) throw new Exception("Recursos espaciais indisponíveis.");
        near = Triangle(new Color(0, 255, 0));
        far = Triangle(new Color(255, 0, 0));
        transparent = Texture2D.CreateSolid(GraphicsDevice, 1, 1, Color.Transparent);
        if (!GraphicsDevice.SupportsProgrammableDrawing) throw new Exception("Desenho programável indisponível.");
        programTarget = new(GraphicsDevice, 32, 8, TextureFilter.Point);
        program = GraphicsDevice.CreateRenderPipeline("""
            struct Params { color: vec4f };
            @group(0) @binding(0) var<uniform> params: Params;
            @vertex fn vs(@location(0) point: vec2f, @location(1) offset: f32) -> @builtin(position) vec4f {
                return vec4f(point.x + offset, point.y, 0.25, 1.0);
            }
            @fragment fn fs() -> @location(0) vec4f { return params.color; }
            """, "vs", "fs",
            [new(8, false, [new(0, VertexFormat.Float2, 0)]), new(4, true, [new(1, VertexFormat.Float, 0)])],
            [RenderBindingKind.Uniform], new(PrimitiveTopology.TriangleStrip, BlendMode.Opaque,
                depth: DepthCompare.Less, depthWrite: true));
        positions = GraphicsDevice.CreateGraphicsBuffer(GraphicsBufferKind.Vertex, 32);
        offsets = GraphicsDevice.CreateGraphicsBuffer(GraphicsBufferKind.Vertex, 8);
        parameters = GraphicsDevice.CreateGraphicsBuffer(GraphicsBufferKind.Uniform, 16);
        indices = GraphicsDevice.CreateGraphicsBuffer(GraphicsBufferKind.Index, 8);
        bindings = program.Bind([RenderBinding.Uniform(parameters)]);
        positions.Write(0, MemoryMarshal.AsBytes<float>([-0.23f, 1, -0.23f,-1, 0.23f,1, 0.23f,-1]));
        offsets.Write(0, MemoryMarshal.AsBytes<float>([-0.72f, -0.25f]));
        indices.Write(0, MemoryMarshal.AsBytes<ushort>([0, 1, 2, 3]));
        camera = new Camera3D(Matrix4x4.Identity, Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 2, 1, 0.1f, 20));
    }

    private Mesh3D Triangle(Color color)
    {
        var packed = color.PackedRgba;
        return GraphicsDevice.CreateMesh(
            [new(new(-0.35f, -0.3f, 0), Vector2.Zero, packed),
             new(new(0.35f, -0.3f, 0), Vector2.Zero, packed),
             new(new(0, 0.45f, 0), Vector2.Zero, packed)],
            [0u, 1u, 2u]);
    }
    protected override void Draw(GameTime _)
    {
        if (!initialized)
        {
            GraphicsDevice.SetRenderTarget(programTarget);
            GraphicsDevice.Clear(Color.Black);
            parameters.Write(0, MemoryMarshal.AsBytes<float>([0, 1, 0, 1]));
            GraphicsDevice.DrawPrimitives(bindings, [positions, offsets], 4, instances: 2, indices: indices);
            int submitted = nativeBackend.FrameCommands.RenderSubmissions;
            offsets.Write(0, MemoryMarshal.AsBytes<float>([0.44f, 0.92f]));
            parameters.Write(0, MemoryMarshal.AsBytes<float>([1, 0, 0, 1]));
            if (nativeBackend.FrameCommands.RenderSubmissions != submitted)
                throw new Exception("A atualização pequena do buffer submeteu os draws pendentes.");
            GraphicsDevice.DrawPrimitives(bindings, [positions, offsets], 4, instances: 2, indices: indices);
            GraphicsDevice.SetRenderTarget(target);
            GraphicsDevice.Clear(new Color(0,0,255));
            batch.Begin(BlendState.Opaque);
            batch.Draw(red, new RectangleF(0, 0, 8, 4), Color.White);
            batch.End();
            GraphicsDevice.SetRenderTarget(null);
            GraphicsDevice.Dispatch(compute, [storage], 4);
            Output = storage.ReadAsync(0, 16);
            initialized = true;
        }
        GraphicsDevice.Clear(new Color(0,0,255));
        batch.Begin(BlendState.Opaque);
        batch.Draw(target.Texture, new RectangleF(4, 4, 8, 8), Color.White);
        batch.End();
        shader.SetFloat("uAmount", 0.5f);
        batch.Begin(BlendState.Opaque, shader: shader);
        batch.Draw(red, new RectangleF(20, 4, 4, 4), Color.White);
        batch.End();
        shader.SetFloat("uAmount", 1);
        batch.Begin(BlendState.Opaque, shader: shader);
        batch.Draw(red, new RectangleF(26, 4, 4, 4), Color.White);
        batch.End();
        GraphicsDevice.ClearDepth();
        var cullBack = new MeshDrawState { Cull = MeshCullMode.Back };
        GraphicsDevice.DrawMeshInstances(near, camera,
            [Matrix4x4.CreateTranslation(0.6f, 0, -1.4f), Matrix4x4.CreateTranslation(0.6f, 0.6f, -1.4f)], state: cullBack);
        GraphicsDevice.DrawMesh(far, camera, Matrix4x4.CreateScale(2) * Matrix4x4.CreateTranslation(1.2f, 0, -2.8f), state: cullBack);
        GraphicsDevice.DrawMesh(near, camera, Matrix4x4.CreateTranslation(-0.55f, 0, -1.4f), transparent,
            cullBack with { AlphaCutoff = 0.5f });
        GraphicsDevice.DrawMesh(far, camera, Matrix4x4.CreateScale(2) * Matrix4x4.CreateTranslation(-1.1f, 0, -2.8f), state: cullBack);
        batch.Begin(BlendState.Opaque);
        batch.Draw(GraphicsDevice.WhiteTexture, new RectangleF(20, 16, 1, 1), new Color(255, 255, 0));
        batch.End();
        batch.Begin(BlendState.Opaque);
        batch.Draw(programTarget.Texture, new RectangleF(0, 24, 32, 8), Color.White);
        batch.End();
        for (int i = 0; i < blends.Length; i++)
        {
            batch.Begin(blends[i]);
            batch.Draw(red, new RectangleF(4 + i * 4, 22, 2, 2), Color.White);
            batch.End();
        }
    }
    protected override void UnloadContent() { target.Dispose(); red.Dispose(); shader.Dispose(); near.Dispose(); far.Dispose(); transparent.Dispose(); storage.Dispose(); compute.Dispose();
        bindings.Dispose(); program.Dispose(); positions.Dispose(); offsets.Dispose(); parameters.Dispose(); indices.Dispose(); programTarget.Dispose();
    }
}

sealed class MaterialContent : IContentSource
{
    private static readonly Dictionary<string, byte[]> Assets = new()
    {
        ["Textures/green.png"] = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGNg+M/wHwAEAQH/cetH5QAAAABJRU5ErkJggg=="),
        ["Textures/blue.png"] = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVQI12NgYPj/HwADAgH/HXJk1AAAAABJRU5ErkJggg=="),
        ["Data/pond.tilemap.json"] = System.Text.Encoding.UTF8.GetBytes("""
            {"version":1,"texture":"Textures/blue.png","width":1,"height":1,"tileWidth":1,"tileHeight":1,
             "layers":[{"name":"água","visible":true,"tiles":[1]}]}
            """),
        ["Compositions/pond.composition.json"] = System.Text.Encoding.UTF8.GetBytes("""
            {
                "version": 1, "background": [12,14,18,255],
                "cameras": [{"id":"principal", "eye":[0,0,6], "target":[0,0,0], "orthographicHeight":2}],
                "objects": [
                    {"id":"pond", "kind":"tileMap", "source":"Data/pond.tilemap.json", "position":[-1,0,0]},
                    {"id":"actor", "kind":"sprite", "source":"Textures/green.png", "parent":"actors", "position":[0,-0.5,0], "billboard":"spherical"},
                    {"id":"actors", "kind":"group", "position":[0,0,-0.3]}
                ]
            }
            """),
        ["Materials/test.material.json"] = System.Text.Encoding.UTF8.GetBytes("""
            {
                "version": 1, "shader": "Shaders/test.wgsl", "blend": "opaque",
                "bindings": [
                    { "kind": "uniform", "values": [1, 0.25, 1, 1] },
                    { "kind": "texture", "path": "Textures/green.png" },
                    { "kind": "sampler", "filter": "point" }
                ]
            }
            """),
        ["Shaders/test.wgsl"] = System.Text.Encoding.UTF8.GetBytes("""
            @group(0) @binding(0) var<uniform> tint: vec4f;
            @group(0) @binding(1) var image: texture_2d<f32>;
            @group(0) @binding(2) var nearest: sampler;
            @vertex fn vs(@builtin(vertex_index) i: u32) -> @builtin(position) vec4f {
                let p = array(vec2f(-1,-1), vec2f(3,-1), vec2f(-1,3));
                return vec4f(p[i], 0, 1);
            }
            @fragment fn fs() -> @location(0) vec4f {
                return textureSample(image, nearest, vec2f(0.5)) * tint;
            }
            """),
    };
    public bool Exists(string path) => Assets.ContainsKey(path);
    public Stream Open(string path) => new MemoryStream(Assets[path], writable: false);
}
