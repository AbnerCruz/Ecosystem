using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using Lunet.Graphics;
using Lunet.Runtime.Profiling;

namespace Lunet.Runtime.Graphics;

/// <summary>Runs the sprite contract on a wgpu device. The host owns the render thread and surface.</summary>
public unsafe partial class WgpuGraphicsBackend : IGraphicsBackend, ISpatialGraphicsBackend, IComputeGraphicsBackend, IProgrammableGraphicsBackend, IAdvancedTargetBackend, IGraphicsCapabilitiesProvider, IDisposable
{
    private readonly record struct Texture(nint Native, TextureFilter Filter);

    private Matrix4x4[] _instanceTransforms = new Matrix4x4[1];
    private readonly Dictionary<int, Texture> _textures = [];
    private readonly Dictionary<int, int> _targets = [];
    private readonly Dictionary<int, (nint Native, int Triangles)> _meshes = [];
    private readonly Dictionary<int, nint> _depthBuffers = [];
    private readonly Dictionary<int, (nint Native, SpriteUniformLayout Uniforms)> _shaders = [];
    private readonly TextureAllocationTracker _memory = new();
    private readonly SpriteVertex[] _staging = new SpriteVertex[SpriteBatch.MaxQuads * 4];
    private readonly nint _surface;
    private readonly int _thread = Environment.CurrentManagedThreadId;
    private readonly bool _offscreen;
    private nint _renderer, _screen, _white, _meshRenderer;
    private int _nextHandle = 1;
    private int _width, _height, _screenWidth, _screenHeight, _target;
    private RectI _viewport;
    private DrawState _state = DrawState.Default;
    private bool _frameOpen;

    public WgpuGraphicsBackend(nint window = 0)
    {
        _offscreen = window == 0;
        if (Native.RuntimeApiVersion() != 3)
            throw new InvalidOperationException("A biblioteca wgpu instalada tem uma versão incompatível com este Framework.");
        _surface = Native.SurfaceOpen(window);
        if (_surface == 0) throw new InvalidOperationException("Não foi possível abrir o dispositivo wgpu.");
        try
        {
            _renderer = Native.SpritesOpen(_surface, SpriteBatch.MaxQuads);
            if (_renderer == 0) throw new InvalidOperationException("Não foi possível iniciar o pipeline de sprites wgpu.");
            ReadOnlySpan<byte> white = [255, 255, 255, 255];
            _white = OpenTexture(1, 1, white);
        }
        catch
        {
            Native.SpritesClose(_renderer);
            Native.SurfaceClose(_surface);
            throw;
        }
    }

    GraphicsCapabilities IGraphicsCapabilitiesProvider.Capabilities
    {
        get
        {
            Guard();
            Span<byte> label = stackalloc byte[384];
            label.Clear();
            fixed (byte* name = label)
            {
                Native.AdapterInfo(_surface, name, (nuint)label.Length, out int acceleration, out int maxTexture);
                int end = label.IndexOf((byte)0);
                var limits = ((IComputeGraphicsBackend)this).Limits;
                return new GraphicsCapabilities("wgpu", Encoding.UTF8.GetString(end < 0 ? label : label[..end]),
                    (GraphicsAcceleration)acceleration, maxTexture, true, true, limits.MaxWorkgroupsPerAxis > 0 ? limits : null, RenderLimits());
            }
        }
    }

    public long EstimatedTextureBytes => _memory.LiveBytes;
    public long PeakTextureBytes => _memory.PeakBytes;
    public int LiveTextureCount => _memory.LiveCount;
    public int FrameDrawCalls { get; private set; }
    public int FrameTriangles { get; private set; }

    public void Resize(int width, int height)
    {
        Guard();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (_frameOpen) throw new InvalidOperationException("Finalize o quadro antes de redimensionar.");
        if (width == _screenWidth && height == _screenHeight) return;
        if (_offscreen)
        {
            nint next = OpenTexture(width, height, []);
            Native.TextureClose(_screen);
            _screen = next;
        }
        DeleteDepth(0);
        _screenWidth = width;
        _screenHeight = height;
        if (_target == 0)
        {
            _width = width;
            _height = height;
            _viewport = new RectI(0, 0, width, height);
        }
    }

    public bool BeginFrame()
    {
        Guard();
        if (_frameOpen) throw new InvalidOperationException("Já existe um quadro aberto.");
        if (_screenWidth == 0 || _screenHeight == 0) return false;
        int status = _offscreen ? 1 : Native.SurfaceBegin(_surface, _screenWidth, _screenHeight);
        if (status < 0) throw new InvalidOperationException(status == -1 ? "A superfície wgpu foi perdida." : "Falha ao obter a imagem wgpu.");
        FrameDrawCalls = FrameTriangles = 0;
        if (status == 1) Native.CommandsBegin(_surface);
        return _frameOpen = status == 1;
    }

    public void EndFrame(bool present)
    {
        Guard();
        if (!_frameOpen) throw new InvalidOperationException("Não há quadro aberto.");
        _frameOpen = false;
        bool submitted = Native.CommandsEnd(_surface, present ? 1 : 0) != 0;
        if (!_offscreen && Native.SurfaceEnd(_surface, present && submitted ? 1 : 0) != 0)
            throw new InvalidOperationException("Falha ao apresentar a imagem wgpu.");
        if (!submitted) throw new InvalidOperationException("Falha ao enviar os comandos wgpu.");
    }

    public void CopyScreenRgba(Span<byte> destination)
    {
        Guard();
        if (!_offscreen || _screen == 0 || _frameOpen) throw new InvalidOperationException("A leitura exige um quadro fora da tela já encerrado.");
        fixed (byte* pixels = destination)
            if (Native.TextureRead(_renderer, _screen, pixels, (nuint)destination.Length) == 0)
                throw new InvalidOperationException("Falha ao ler os pixels wgpu.");
    }

    public int CreateTexture(int width, int height, ReadOnlySpan<byte> rgba, TextureFilter filter)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (rgba.Length != checked(width * height * 4)) throw new ArgumentException("Esperados pixels RGBA completos.", nameof(rgba));
        return AddTexture(width, height, rgba, filter);
    }

    public void DeleteTexture(int handle)
    {
        Guard();
        if (!_textures.Remove(handle, out var texture)) return;
        Native.TextureClose(texture.Native);
        _memory.Untrack(handle);
    }

    public int CreateRenderTarget(int width, int height, TextureFilter filter, out int textureHandle) =>
        ((IAdvancedTargetBackend)this).CreateTarget(width, height, RenderTargetFormat.Rgba8, filter, out textureHandle);

    int IAdvancedTargetBackend.CreateTarget(int width, int height, RenderTargetFormat format, TextureFilter filter, out int textureHandle)
    {
        Guard();
        nint native = Native.TextureOpenFormat(_renderer, width, height, format);
        if (native == 0) throw new InvalidOperationException("O dispositivo não abriu o alvo no formato pedido.");
        textureHandle = checked(_nextHandle++);
        _textures.Add(textureHandle, new Texture(native, filter));
        _memory.Track(textureHandle, width, height, format == RenderTargetFormat.Rgba16Float ? 8 : 4);
        int target = checked(_nextHandle++);
        _targets.Add(target, textureHandle);
        return target;
    }

    void IAdvancedTargetBackend.ReadTarget(int handle, Span<byte> destination)
    {
        Guard();
        fixed (byte* pixels = destination)
            if (Native.TextureRead(_renderer, _textures[_targets[handle]].Native, pixels, (nuint)destination.Length) == 0)
                throw new InvalidOperationException("Falha ao copiar os pixels do alvo wgpu.");
    }

    public void DeleteRenderTarget(int handle)
    {
        Guard();
        if (!_targets.Remove(handle, out int texture)) return;
        DeleteDepth(texture);
        DeleteTexture(texture);
    }

    public void SetRenderTarget(int handle, int width, int height)
    {
        Guard();
        _target = handle == 0 ? 0 : _targets[handle];
        _width = width;
        _height = height;
    }

    public void SetViewport(int x, int y, int width, int height) => _viewport = new RectI(x, y, width, height);

    public void Clear(Color color)
    {
        EnsureFrame();
        var clip = Clip(_viewport);
        if (clip.Width == 0 || clip.Height == 0) return;
        uint rgba = color.PackedRgba;
        if (clip.X == 0 && clip.Y == 0 && clip.Width == _width && clip.Height == _height)
        {
            if (Native.SpriteClear(_surface, CurrentTarget(), rgba) == 0)
                throw new InvalidOperationException("Falha ao limpar o alvo wgpu.");
            return;
        }
        Span<SpriteVertex> vertices = stackalloc SpriteVertex[4]
        {
            new() { Position = new(-1, 1), Color = rgba },
            new() { Position = new(1, 1), Color = rgba },
            new() { Position = new(1, -1), Color = rgba },
            new() { Position = new(-1, -1), Color = rgba },
        };
        Draw(_white, vertices, 1, BlendMode.Opaque, TextureFilter.Point, TextureWrap.Clamp, clip);
    }

    public void SetDrawState(DrawState state) => _state = state;

    public int CreateShader(string fragmentSource)
    {
        Guard();
        if (!fragmentSource.StartsWith(Shader.Prelude, StringComparison.Ordinal))
            throw new ShaderCompileException("O shader GLSL precisa usar o prelúdio de sprites do Lunet.");
        const string prelude = """
            #version 310 es
            precision mediump float;
            layout(location = 0) in vec2 vUv;
            layout(location = 1) in vec4 vColor;
            layout(set = 0, binding = 0) uniform mediump texture2D lunet_internal_texture;
            layout(set = 0, binding = 1) uniform mediump sampler lunet_internal_sampler;
            #define uTex sampler2D(lunet_internal_texture, lunet_internal_sampler)
            layout(location = 0) out vec4 outColor;
            #line 1

            """;
        string source = prelude + fragmentSource[Shader.Prelude.Length..];
        Span<byte> diagnostic = stackalloc byte[4096];
        diagnostic.Clear();
        fixed (byte* error = diagnostic)
        {
            uint* code = Native.GlslCompile(source, out nuint size, error, (nuint)diagnostic.Length);
            if (code is null) throw InvalidShader(diagnostic);
            try
            {
                var uniforms = new SpriteUniformLayout(new ReadOnlySpan<uint>(code, checked((int)size)));
                nint shader = Native.ShaderOpen(_renderer, code, checked((uint)size), error, (nuint)diagnostic.Length);
                if (shader == 0) throw InvalidShader(diagnostic);
                int handle = checked(_nextHandle++);
                _shaders.Add(handle, (shader, uniforms));
                return handle;
            }
            finally { Native.GlslFree(code); }
        }
    }

    public void DeleteShader(int handle)
    {
        Guard();
        if (_shaders.Remove(handle, out var shader)) Native.ShaderClose(shader.Native);
    }

    private static ShaderCompileException InvalidShader(ReadOnlySpan<byte> message)
    {
        int end = message.IndexOf((byte)0);
        if (end >= 0) message = message[..end];
        return new ShaderCompileException(message.IsEmpty ? "O wgpu rejeitou o shader." : Encoding.UTF8.GetString(message));
    }

    public void DrawQuads(int textureHandle, ReadOnlySpan<SpriteVertex> vertices, int quadCount, in Matrix4x4 projection)
    {
        EnsureFrame();
        var clip = Clip(_state.Scissor ?? _viewport);
        if (clip.Width == 0 || clip.Height == 0 || quadCount == 0) return;
        var texture = _textures[textureHandle];
        float scaleX = (float)_viewport.Width / _width;
        float scaleY = (float)_viewport.Height / _height;
        float offsetX = 2f * _viewport.X / _width + scaleX - 1;
        float offsetY = 2f * _viewport.Y / _height + scaleY - 1;
        var upload = _staging.AsSpan(0, checked(quadCount * 4));
        for (int i = 0; i < upload.Length; i++)
        {
            var vertex = vertices[i];
            var position = Vector4.Transform(new Vector4(vertex.Position, 0, 1), projection);
            vertex.Position = new(position.X / position.W * scaleX + offsetX, position.Y / position.W * scaleY + offsetY);
            // The legacy target projection is Y-up. Store its first row at the top to preserve sampling.
            if (_target != 0) vertex.Position.Y = -vertex.Position.Y;
            upload[i] = vertex;
        }
        Draw(texture.Native, upload, quadCount, _state.Blend, _state.Sampler?.Filter ?? texture.Filter,
            _state.Sampler?.Wrap ?? TextureWrap.Clamp, clip, _state.Shader);
        FrameDrawCalls++;
        FrameTriangles += quadCount * 2;
    }

    private void Draw(nint source, ReadOnlySpan<SpriteVertex> vertices, int count, BlendMode blend, TextureFilter filter, TextureWrap wrap, RectI clip, int shaderHandle = 0)
    {
        nint shader = 0;
        ReadOnlySpan<float> uniforms = [];
        if (shaderHandle != 0)
        {
            var program = _shaders[shaderHandle];
            shader = program.Native;
            uniforms = program.Uniforms.Pack(_state.Uniforms);
        }
        nint target = _target == 0 ? _screen : _textures[_target].Native;
        fixed (SpriteVertex* data = vertices)
        fixed (float* packed = uniforms)
            if (Native.SpritesDraw(_renderer, target, source, data, count, (int)blend, filter == TextureFilter.Linear ? 1 : 0,
                (int)wrap, shader, packed, uniforms.Length * sizeof(float), clip.X, clip.Y, clip.Width, clip.Height) == 0)
                throw new InvalidOperationException("Falha ao enviar sprites ao dispositivo wgpu.");
    }

    int ISpatialGraphicsBackend.CreateMesh(ReadOnlySpan<MeshVertex> vertices, ReadOnlySpan<uint> indices)
    {
        Guard();
        nint renderer = MeshRenderer();
        int handle = checked(_nextHandle++);
        fixed (MeshVertex* vertexData = vertices)
        fixed (uint* indexData = indices)
        {
            nint mesh = Native.MeshOpen(renderer, vertexData, vertices.Length, indexData, indices.Length);
            if (mesh == 0) throw new InvalidOperationException("A malha excede os limites do dispositivo ou não pôde ser enviada.");
            _meshes.Add(handle, (mesh, indices.Length / 3));
        }
        return handle;
    }

    void ISpatialGraphicsBackend.DeleteMesh(int handle)
    {
        Guard();
        if (_meshes.Remove(handle, out var mesh)) Native.MeshClose(mesh.Native);
    }

    void ISpatialGraphicsBackend.ClearDepth(float depth)
    {
        EnsureFrame();
        if (Native.DepthClear(MeshRenderer(), DepthBuffer(), CurrentTarget(), depth) == 0)
            throw new InvalidOperationException("Falha ao limpar a profundidade wgpu.");
    }

    void ISpatialGraphicsBackend.DrawMeshInstances(int handle, int textureHandle, ReadOnlySpan<Matrix4x4> worlds, in Matrix4x4 projection, MeshDrawState state, RectI? clip)
    {
        EnsureFrame();
        var scissor = Clip(clip ?? _viewport);
        if (scissor.Width <= 0 || scissor.Height <= 0) return;
        float scaleX = (float)_viewport.Width / _width;
        float scaleY = (float)_viewport.Height / _height;
        var viewportTransform = Matrix4x4.CreateScale(scaleX, scaleY, 1);
        viewportTransform.Translation = new Vector3(2f * _viewport.X / _width + scaleX - 1, 2f * _viewport.Y / _height + scaleY - 1, 0);
        var clipTransform = projection * viewportTransform;
        var texture = _textures[textureHandle];
        nint target = CurrentTarget();
        nint renderer = MeshRenderer(), depth = DepthBuffer();
        int flags = (state.DepthTest ? 1 : 0) | (state.DepthWrite ? 2 : 0);
        var mesh = _meshes[handle];
        const int maxInstances = 16384; // 64 bytes per matrix in one 1 MiB upload page.
        int needed = Math.Min(worlds.Length, maxInstances);
        if (_instanceTransforms.Length < needed) Array.Resize(ref _instanceTransforms, needed);
        while (!worlds.IsEmpty)
        {
            int count = Math.Min(worlds.Length, maxInstances);
            for (int i = 0; i < count; i++) _instanceTransforms[i] = worlds[i] * clipTransform;
            fixed (Matrix4x4* transforms = _instanceTransforms)
                if (Native.MeshDrawInstanced(renderer, mesh.Native, depth, target, texture.Native,
                    transforms, count, state.AlphaCutoff ?? -1, (int)state.Blend.Mode,
                    (state.Sampler?.Filter ?? texture.Filter) == TextureFilter.Linear ? 1 : 0,
                    (int)(state.Sampler?.Wrap ?? TextureWrap.Clamp), (int)state.Cull, flags,
                    scissor.X, scissor.Y, scissor.Width, scissor.Height) == 0)
                    throw new InvalidOperationException("Falha ao desenhar instâncias da malha wgpu.");
            FrameDrawCalls++;
            FrameTriangles = (int)Math.Min(int.MaxValue, FrameTriangles + (long)mesh.Triangles * count);
            worlds = worlds[count..];
        }
    }

    private nint MeshRenderer()
    {
        if (_meshRenderer == 0) _meshRenderer = Native.MeshRendererOpen(_surface);
        if (_meshRenderer == 0) throw new InvalidOperationException("Não foi possível abrir o pipeline espacial wgpu.");
        return _meshRenderer;
    }

    private nint DepthBuffer()
    {
        if (_depthBuffers.TryGetValue(_target, out nint depth)) return depth;
        nint renderer = MeshRenderer();
        depth = Native.DepthOpen(renderer, _width, _height);
        if (depth == 0) throw new InvalidOperationException("Não foi possível criar a textura de profundidade.");
        if (Native.DepthClear(renderer, depth, CurrentTarget(), 1) == 0)
        {
            Native.DepthClose(depth);
            throw new InvalidOperationException("Não foi possível inicializar a textura de profundidade.");
        }
        _depthBuffers.Add(_target, depth);
        return depth;
    }

    private void DeleteDepth(int target)
    {
        if (_depthBuffers.Remove(target, out nint depth)) Native.DepthClose(depth);
    }

    private nint CurrentTarget() => _target == 0 ? _screen : _textures[_target].Native;

    public (int RenderPasses, int RenderSubmissions, long UploadedBytes) FrameCommands
    {
        get
        {
            Guard();
            Native.CommandsStats(_surface, out int passes, out int submits, out long bytes);
            return (passes, submits, bytes);
        }
    }

    private RectI Clip(RectI rect)
    {
        int x0 = Math.Clamp(rect.X, 0, _width);
        int y0 = Math.Clamp(rect.Y, 0, _height);
        int x1 = Math.Clamp(rect.Right, x0, _width);
        int y1 = Math.Clamp(rect.Bottom, y0, _height);
        return new RectI(x0, _target == 0 ? _height - y1 : y0, x1 - x0, y1 - y0);
    }

    private int AddTexture(int width, int height, ReadOnlySpan<byte> rgba, TextureFilter filter)
    {
        Guard();
        int handle = checked(_nextHandle++);
        _textures.Add(handle, new Texture(OpenTexture(width, height, rgba), filter));
        _memory.Track(handle, width, height);
        return handle;
    }

    private nint OpenTexture(int width, int height, ReadOnlySpan<byte> rgba)
    {
        fixed (byte* pixels = rgba)
        {
            nint result = Native.TextureOpen(_renderer, width, height, pixels);
            if (result == 0) throw new InvalidOperationException("Falha ao criar a textura wgpu.");
            return result;
        }
    }

    private void EnsureFrame()
    {
        Guard();
        if (!_frameOpen) throw new InvalidOperationException("Abra o quadro antes de desenhar.");
    }

    private void Guard()
    {
        ObjectDisposedException.ThrowIf(_renderer == 0, this);
        if (Environment.CurrentManagedThreadId != _thread) throw new InvalidOperationException("A operação gráfica pertence à thread de renderização.");
    }

    public void Dispose()
    {
        if (_renderer == 0) return;
        Guard();
        ReleasePrograms();
        ReleaseCompute();
        foreach (var texture in _textures.Values) Native.TextureClose(texture.Native);
        _textures.Clear();
        _targets.Clear();
        foreach (var shader in _shaders.Values) Native.ShaderClose(shader.Native);
        _shaders.Clear();
        foreach (var mesh in _meshes.Values) Native.MeshClose(mesh.Native);
        _meshes.Clear();
        foreach (nint depth in _depthBuffers.Values) Native.DepthClose(depth);
        _depthBuffers.Clear();
        Native.MeshRendererClose(_meshRenderer);
        _memory.Reset();
        Native.TextureClose(_white);
        Native.TextureClose(_screen);
        Native.SpritesClose(_renderer);
        Native.SurfaceClose(_surface);
        _renderer = 0;
    }

    private static partial class Native
    {
        private const string Library = "lunet_wgpu_runtime";
        [DllImport(Library, EntryPoint = "lunet_surface_adapter")]
        public static extern void AdapterInfo(nint surface, byte* name, nuint capacity, out int acceleration, out int maxTexture);
        [DllImport(Library, EntryPoint = "lunet_surface_open")] public static extern nint SurfaceOpen(nint window);
        [DllImport(Library, EntryPoint = "lunet_surface_close")] public static extern void SurfaceClose(nint surface);
        [DllImport(Library, EntryPoint = "lunet_surface_api_version")] public static extern int RuntimeApiVersion();
        [DllImport(Library, EntryPoint = "lunet_commands_begin")] public static extern void CommandsBegin(nint surface);
        [DllImport(Library, EntryPoint = "lunet_commands_end")] public static extern int CommandsEnd(nint surface, int submit);
        [DllImport(Library, EntryPoint = "lunet_commands_stats")]
        public static extern void CommandsStats(nint surface, out int passes, out int submits, out long bytes);
        [DllImport(Library, EntryPoint = "lunet_sprite_clear")] public static extern int SpriteClear(nint surface, nint target, uint rgba);
        [DllImport(Library, EntryPoint = "lunet_surface_begin")] public static extern int SurfaceBegin(nint surface, int width, int height);
        [DllImport(Library, EntryPoint = "lunet_surface_end")] public static extern int SurfaceEnd(nint surface, int present);
        [DllImport(Library, EntryPoint = "lunet_sprites_open")] public static extern nint SpritesOpen(nint surface, int maxQuads);
        [DllImport(Library, EntryPoint = "lunet_sprites_close")] public static extern void SpritesClose(nint renderer);
        [DllImport(Library, EntryPoint = "lunet_texture_open_format")]
        public static extern nint TextureOpenFormat(nint renderer, int width, int height, RenderTargetFormat format);
        [DllImport(Library, EntryPoint = "lunet_texture_open")] public static extern nint TextureOpen(nint renderer, int width, int height, byte* bytes);
        [DllImport(Library, EntryPoint = "lunet_texture_close")] public static extern void TextureClose(nint texture);
        [DllImport(Library, EntryPoint = "lunet_texture_read")] public static extern int TextureRead(nint renderer, nint texture, byte* destination, nuint size);
        [DllImport(Library, EntryPoint = "lunet_mesh_renderer_open")] public static extern nint MeshRendererOpen(nint surface);
        [DllImport(Library, EntryPoint = "lunet_mesh_renderer_close")] public static extern void MeshRendererClose(nint renderer);
        [DllImport(Library, EntryPoint = "lunet_mesh_open")]
        public static extern nint MeshOpen(nint renderer, MeshVertex* vertices, int vertexCount, uint* indices, int indexCount);
        [DllImport(Library, EntryPoint = "lunet_mesh_close")] public static extern void MeshClose(nint mesh);
        [DllImport(Library, EntryPoint = "lunet_depth_open")] public static extern nint DepthOpen(nint renderer, int width, int height);
        [DllImport(Library, EntryPoint = "lunet_depth_close")] public static extern void DepthClose(nint depth);
        [DllImport(Library, EntryPoint = "lunet_depth_clear")] public static extern int DepthClear(nint renderer, nint depth, nint target, float value);
        [DllImport(Library, EntryPoint = "lunet_mesh_draw_instanced")]
        public static extern int MeshDrawInstanced(nint renderer, nint mesh, nint depth, nint target, nint texture,
            Matrix4x4* transforms, int instances, float alphaCutoff, int mode, int filter, int wrap, int cull, int depthFlags, int x, int y, int width, int height);
        [DllImport(Library, EntryPoint = "lunet_glsl_compile")]
        public static extern uint* GlslCompile([MarshalAs(UnmanagedType.LPUTF8Str)] string source, out nuint wordCount, byte* error, nuint capacity);
        [DllImport(Library, EntryPoint = "lunet_glsl_free")] public static extern void GlslFree(uint* words);
        [DllImport(Library, EntryPoint = "lunet_sprite_shader_open")]
        public static extern nint ShaderOpen(nint renderer, uint* words, uint count, byte* error, nuint capacity);
        [DllImport(Library, EntryPoint = "lunet_sprite_shader_close")] public static extern void ShaderClose(nint shader);
        [DllImport(Library, EntryPoint = "lunet_sprites_draw")]
        public static extern int SpritesDraw(nint renderer, nint target, nint source, SpriteVertex* vertices, int count, int mode, int filter, int wrap,
            nint shader, float* uniforms, int uniformBytes, int x, int y, int width, int height);
    }
}
