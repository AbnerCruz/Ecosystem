using System.Numerics;
using System.Runtime.InteropServices;
using Lunet.Graphics;
using Lunet.Runtime.Profiling;

namespace Lunet.Runtime.Graphics;

/// <summary>Runs the sprite contract on a wgpu device. The host owns the render thread and surface.</summary>
public sealed unsafe class WgpuGraphicsBackend : IGraphicsBackend, IDisposable
{
    private readonly record struct Texture(nint Native, TextureFilter Filter);
    private readonly Dictionary<int, Texture> _textures = [];
    private readonly Dictionary<int, int> _targets = [];
    private readonly TextureAllocationTracker _memory = new();
    private readonly SpriteVertex[] _staging = new SpriteVertex[SpriteBatch.MaxQuads * 4];
    private readonly nint _surface;
    private readonly int _thread = Environment.CurrentManagedThreadId;
    private readonly bool _offscreen;
    private nint _renderer, _screen, _white;
    private int _nextHandle = 1;
    private int _width, _height, _screenWidth, _screenHeight, _target;
    private RectI _viewport;
    private DrawState _state = DrawState.Default;
    private bool _frameOpen;

    public WgpuGraphicsBackend(nint window = 0)
    {
        _offscreen = window == 0;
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
        return _frameOpen = status == 1;
    }

    public void EndFrame(bool present)
    {
        Guard();
        if (!_frameOpen) throw new InvalidOperationException("Não há quadro aberto.");
        _frameOpen = false;
        if (!_offscreen && Native.SurfaceEnd(_surface, present ? 1 : 0) != 0)
            throw new InvalidOperationException("Falha ao apresentar a imagem wgpu.");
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

    public int CreateRenderTarget(int width, int height, TextureFilter filter, out int textureHandle)
    {
        textureHandle = AddTexture(width, height, [], filter);
        int target = checked(_nextHandle++);
        _targets.Add(target, textureHandle);
        return target;
    }

    public void DeleteRenderTarget(int handle)
    {
        Guard();
        if (_targets.Remove(handle, out int texture)) DeleteTexture(texture);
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

    public int CreateShader(string fragmentSource) =>
        throw new ShaderCompileException("Este backend wgpu ainda não aceita código GLSL ES de fragmento.");

    public void DeleteShader(int handle) =>
        throw new ArgumentOutOfRangeException(nameof(handle), "Este dispositivo não contém shaders de jogo.");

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
            _state.Sampler?.Wrap ?? TextureWrap.Clamp, clip);
        FrameDrawCalls++;
        FrameTriangles += quadCount * 2;
    }

    private void Draw(nint source, ReadOnlySpan<SpriteVertex> vertices, int count, BlendMode blend, TextureFilter filter, TextureWrap wrap, RectI clip)
    {
        nint target = _target == 0 ? _screen : _textures[_target].Native;
        fixed (SpriteVertex* data = vertices)
            if (Native.SpritesDraw(_renderer, target, source, data, count, (int)blend, filter == TextureFilter.Linear ? 1 : 0,
                (int)wrap, clip.X, clip.Y, clip.Width, clip.Height) == 0)
                throw new InvalidOperationException("Falha ao enviar sprites ao dispositivo wgpu.");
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
        foreach (var texture in _textures.Values) Native.TextureClose(texture.Native);
        _textures.Clear();
        _targets.Clear();
        Native.TextureClose(_white);
        Native.TextureClose(_screen);
        Native.SpritesClose(_renderer);
        Native.SurfaceClose(_surface);
        _renderer = 0;
    }

    private static class Native
    {
        private const string Library = "lunet_wgpu_runtime";
        [DllImport(Library, EntryPoint = "lunet_surface_open")] public static extern nint SurfaceOpen(nint window);
        [DllImport(Library, EntryPoint = "lunet_surface_close")] public static extern void SurfaceClose(nint surface);
        [DllImport(Library, EntryPoint = "lunet_surface_begin")] public static extern int SurfaceBegin(nint surface, int width, int height);
        [DllImport(Library, EntryPoint = "lunet_surface_end")] public static extern int SurfaceEnd(nint surface, int present);
        [DllImport(Library, EntryPoint = "lunet_sprites_open")] public static extern nint SpritesOpen(nint surface, int maxQuads);
        [DllImport(Library, EntryPoint = "lunet_sprites_close")] public static extern void SpritesClose(nint renderer);
        [DllImport(Library, EntryPoint = "lunet_texture_open")] public static extern nint TextureOpen(nint renderer, int width, int height, byte* bytes);
        [DllImport(Library, EntryPoint = "lunet_texture_close")] public static extern void TextureClose(nint texture);
        [DllImport(Library, EntryPoint = "lunet_texture_read")] public static extern int TextureRead(nint renderer, nint texture, byte* destination, nuint size);
        [DllImport(Library, EntryPoint = "lunet_sprites_draw")]
        public static extern int SpritesDraw(nint renderer, nint target, nint source, SpriteVertex* vertices, int count, int mode, int filter, int wrap, int x, int y, int width, int height);
    }
}
