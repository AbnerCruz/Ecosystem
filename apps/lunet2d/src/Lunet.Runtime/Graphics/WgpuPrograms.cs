using System.Runtime.InteropServices;
using Lunet.Graphics;

namespace Lunet.Runtime.Graphics;

public unsafe partial class WgpuGraphicsBackend
{
    private readonly Dictionary<int, nint> _programBuffers = [];
    private readonly Dictionary<int, nint> _programs = [];
    private readonly Dictionary<int, nint> _programBindings = [];

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct NativeLayout(int Stride, int Step, int FirstAttribute, int AttributeCount);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct NativeAttribute(VertexFormat Format, int Offset, int Location);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct NativeRaster(PrimitiveTopology Topology, BlendMode Blend, MeshCullMode Cull, DepthCompare Depth,
        int DepthWrite, int Stencil, NativeStencilFace Front, NativeStencilFace Back, uint ReadMask, uint WriteMask, uint ColorMask, int ClockwiseFront);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct NativeStencilFace(DepthCompare Compare, StencilOperation Pass, StencilOperation Fail, StencilOperation DepthFail)
    {
        public NativeStencilFace(StencilFace face) : this(face.Comparison, face.Pass, face.Fail, face.DepthFail) { }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct NativeResource(nint Resource, RenderBindingKind Kind, int Filter, int Repeat);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct NativeVertexBuffer(nint Buffer, int Offset, int Size);

    private GraphicsPipelineLimits? RenderLimits() =>
        Native.ProgramLimits(_surface, out ulong buffer, out ulong uniform, out int slots, out int attributes,
            out int stride, out int groups, out int attachments) == 0 ? null :
            new GraphicsPipelineLimits(checked((long)buffer), checked((long)uniform), slots, attributes, stride, groups, attachments);

    void IProgrammableGraphicsBackend.BeginPass(Color? color, float? depth, byte? stencil)
    {
        EnsureFrame();
        float clear = depth.GetValueOrDefault();
        uint mask = stencil.GetValueOrDefault();
        if (Native.ProgramBeginPass(_surface, CurrentTarget(), depth.HasValue || stencil.HasValue ? DepthBuffer() : 0,
            color.HasValue ? 1 : 0, color.GetValueOrDefault().PackedRgba, depth.HasValue ? &clear : null,
            stencil.HasValue ? &mask : null) == 0)
            throw new InvalidOperationException("O dispositivo não abriu a passagem gráfica.");
    }

    void IProgrammableGraphicsBackend.EndPass()
    {
        EnsureFrame();
        Native.ProgramEndPass(_surface);
    }

    int IProgrammableGraphicsBackend.CreateBuffer(int bytes, GraphicsBufferKind kind)
    {
        Guard();
        nint buffer = Native.ProgramBufferOpen(_surface, bytes, kind);
        if (buffer == 0) throw new GraphicsFeatureException("O dispositivo não conseguiu alocar um buffer com este tamanho e uso.");
        return Register(_programBuffers, buffer);
    }

    void IProgrammableGraphicsBackend.WriteBuffer(int handle, int offset, ReadOnlySpan<byte> data)
    {
        Guard();
        fixed (byte* bytes = data)
            if (Native.ProgramBufferWrite(_surface, _programBuffers[handle], offset, bytes, data.Length) == 0)
                throw new InvalidOperationException("Não foi possível escrever no buffer gráfico.");
    }

    void IProgrammableGraphicsBackend.DeleteBuffer(int handle)
    {
        Guard();
        if (_programBuffers.Remove(handle, out nint buffer)) Native.StorageClose(buffer);
    }

    int IProgrammableGraphicsBackend.CreatePipeline(string source, string vertex, string fragment,
        VertexLayout[] slots, RenderBindingKind[] kinds, RasterState state)
    {
        Guard();
        var layouts = new NativeLayout[slots.Length];
        var attributes = new NativeAttribute[slots.Sum(slot => slot.Attributes.Count)];
        int next = 0;
        for (int i = 0; i < slots.Length; i++)
        {
            VertexLayout slot = slots[i];
            layouts[i] = new NativeLayout(slot.Stride, slot.PerInstance ? 1 : 0, next, slot.Attributes.Count);
            foreach (var attribute in slot.Attributes)
                attributes[next++] = new NativeAttribute(attribute.Format, attribute.Offset, attribute.Location);
        }
        var stencil = state.Stencil;
        var raster = new NativeRaster(state.Topology, state.Blend, state.Cull, state.Depth, state.DepthWrite ? 1 : 0,
            stencil is null ? 0 : 1, new NativeStencilFace(stencil?.Front ?? default), new NativeStencilFace(stencil?.Back ?? default),
            stencil?.ReadMask ?? 0, stencil?.WriteMask ?? 0,
            (uint)(state.ColorMask ?? ColorWriteChannels.All), state.ClockwiseFront ? 1 : 0);
        Span<byte> diagnostic = stackalloc byte[4096];
        diagnostic.Clear();
        fixed (NativeLayout* layout = layouts)
        fixed (NativeAttribute* attribute = attributes)
        fixed (RenderBindingKind* kindsPtr = kinds)
        fixed (byte* error = diagnostic)
        {
            nint pipeline = Native.ProgramOpen(_surface, source, vertex, fragment, layout, layouts.Length,
                attribute, attributes.Length, kindsPtr, kinds.Length, &raster, error, (nuint)diagnostic.Length);
            if (pipeline == 0) throw InvalidShader(diagnostic);
            return Register(_programs, pipeline);
        }
    }

    void IProgrammableGraphicsBackend.DeletePipeline(int handle)
    {
        Guard();
        if (_programs.Remove(handle, out nint program)) Native.ProgramClose(program);
    }

    int IProgrammableGraphicsBackend.CreateBindings(int program, ReadOnlySpan<RenderBinding> entries)
    {
        Guard();
        var resources = new NativeResource[entries.Length];
        for (int i = 0; i < resources.Length; i++)
        {
            var entry = entries[i];
            nint handle = entry.Kind switch
            {
                RenderBindingKind.Uniform => _programBuffers[entry.Buffer!.Handle],
                RenderBindingKind.Storage => _storage[entry.SharedStorage!.Handle],
                RenderBindingKind.Texture => _textures[entry.Texture!.Handle].Native,
                _ => 0
            };
            resources[i] = new NativeResource(handle, entry.Kind, entry.Filter == TextureFilter.Linear ? 1 : 0, (int)entry.Wrap);
        }
        Span<byte> diagnostic = stackalloc byte[4096];
        diagnostic.Clear();
        fixed (NativeResource* bindings = resources)
        fixed (byte* error = diagnostic)
        {
            nint group = Native.ProgramBindingsOpen(_surface, _programs[program], bindings, error, (nuint)diagnostic.Length);
            if (group == 0) throw new InvalidOperationException(InvalidShader(diagnostic).Message);
            return Register(_programBindings, group);
        }
    }

    void IProgrammableGraphicsBackend.DeleteBindings(int handle)
    {
        Guard();
        if (_programBindings.Remove(handle, out nint group)) Native.ProgramBindingsClose(group);
    }

    void IProgrammableGraphicsBackend.DrawProgram(RenderBindings bindings, ReadOnlySpan<GraphicsBuffer> vertices,
        GraphicsBuffer? indices, bool index32, int first, int count, int instances, int baseVertex, int firstInstance, RectI? area, byte stencilReference)
    {
        EnsureFrame();
        var clip = Clip(area ?? _viewport);
        if (clip.Width == 0 || clip.Height == 0) return;
        Span<NativeVertexBuffer> buffers = stackalloc NativeVertexBuffer[vertices.Length];
        for (int i = 0; i < vertices.Length; i++)
            buffers[i] = new NativeVertexBuffer(_programBuffers[vertices[i].Handle], 0, vertices[i].Size);
        nint depth = bindings.Pipeline.State is { Depth: DepthCompare.Disabled, Stencil: null } ? 0 : DepthBuffer();
        fixed (NativeVertexBuffer* slots = buffers)
            if (Native.ProgramDraw(_surface, _programs[bindings.Pipeline.Handle], _programBindings[bindings.Handle],
                CurrentTarget(), depth, slots, indices is null ? 0 : _programBuffers[indices.Handle],
                index32 ? 1 : 0, first, count, instances, baseVertex, firstInstance, clip.X, clip.Y, clip.Width, clip.Height, stencilReference) == 0)
                throw new InvalidOperationException("Falha no desenho programável wgpu.");
        FrameDrawCalls++;
    }

    private int Register(Dictionary<int, nint> resources, nint resource)
    {
        int handle = checked(_nextHandle++);
        resources.Add(handle, resource);
        return handle;
    }

    private void ReleasePrograms()
    {
        foreach (nint group in _programBindings.Values) Native.ProgramBindingsClose(group);
        foreach (nint program in _programs.Values) Native.ProgramClose(program);
        foreach (nint buffer in _programBuffers.Values) Native.StorageClose(buffer);
        _programBindings.Clear();
        _programs.Clear();
        _programBuffers.Clear();
    }

    private static partial class Native
    {
        [DllImport(Library, EntryPoint = "lunet_program_limits")]
        public static extern int ProgramLimits(nint surface, out ulong buffer, out ulong uniform,
            out int slots, out int attributes, out int stride, out int groups, out int attachments);
        [DllImport(Library, EntryPoint = "lunet_graphics_buffer_open")]
        public static extern nint ProgramBufferOpen(nint surface, int bytes, GraphicsBufferKind kind);
        [DllImport(Library, EntryPoint = "lunet_graphics_buffer_write")]
        public static extern int ProgramBufferWrite(nint surface, nint buffer, int offset, byte* bytes, int length);
        [DllImport(Library, EntryPoint = "lunet_program_open")]
        public static extern nint ProgramOpen(nint surface, [MarshalAs(UnmanagedType.LPUTF8Str)] string source,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string vertex, [MarshalAs(UnmanagedType.LPUTF8Str)] string fragment,
            NativeLayout* layouts, int layoutCount, NativeAttribute* attributes, int attributeCount,
            RenderBindingKind* kinds, int count, NativeRaster* state, byte* diagnostic, nuint capacity);
        [DllImport(Library, EntryPoint = "lunet_program_close")] public static extern void ProgramClose(nint program);
        [DllImport(Library, EntryPoint = "lunet_program_bindings_open")]
        public static extern nint ProgramBindingsOpen(nint surface, nint program, NativeResource* resources, byte* diagnostic, nuint capacity);
        [DllImport(Library, EntryPoint = "lunet_program_bindings_close")]
        public static extern void ProgramBindingsClose(nint bindings);
        [DllImport(Library, EntryPoint = "lunet_program_begin_pass")]
        public static extern int ProgramBeginPass(nint surface, nint target, nint depth, int clearColor, uint color, float* depthValue, uint* stencilValue);
        [DllImport(Library, EntryPoint = "lunet_program_end_pass")] public static extern void ProgramEndPass(nint surface);
        [DllImport(Library, EntryPoint = "lunet_program_draw")]
        public static extern int ProgramDraw(nint surface, nint program, nint bindings, nint target, nint depth,
            NativeVertexBuffer* slots, nint indices, int index32, int first, int count, int instances, int baseVertex, int firstInstance, int x, int y, int width, int height, uint stencilReference);
    }
}
