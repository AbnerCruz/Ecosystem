using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Serialization;
using Lunet.Graphics;

namespace Lunet.Content;

/// <summary>Pipeline e bindings carregados de uma definição de material.</summary>
/// <example>
/// <code>
/// using var material = content.LoadGraphicsMaterial("Materials/agua.material.json");
/// void DrawWithGeometry(GraphicsBuffer meshVertices, int vertices)
/// {
///     device.DrawPrimitives(material.Bindings, [meshVertices], vertices);
/// }
/// </code>
/// </example>
public sealed class GraphicsMaterial : IDisposable
{
    private readonly GraphicsBuffer?[] _uniforms;
    private bool _disposed;

    private GraphicsMaterial(RenderPipeline pipeline, RenderBindings bindings, GraphicsBuffer?[] uniforms)
        => (Pipeline, Bindings, _uniforms) = (pipeline, bindings, uniforms);

    /// <summary>Pipeline usado pelo material.</summary>
    public RenderPipeline Pipeline { get; }

    /// <summary>Grupo de parâmetros, texturas e samplers do material.</summary>
    public RenderBindings Bindings { get; }

    /// <summary>Atualiza parte de um parâmetro uniforme após o carregamento.</summary>
    /// <param name="binding">Número do binding do buffer uniforme.</param>
    /// <param name="offset">Deslocamento em bytes.</param>
    /// <param name="bytes">Conteúdo no layout WGSL.</param>
    public void WriteUniform(int binding, int offset, ReadOnlySpan<byte> bytes)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if ((uint)binding >= (uint)_uniforms.Length || _uniforms[binding] is not { } buffer)
            throw new ArgumentOutOfRangeException(nameof(binding));
        buffer.Write(offset, bytes);
    }

    /// <summary>Libera o pipeline e os buffers privados. As texturas pertencem ao gerenciador de conteúdo.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Bindings.Dispose();
        Pipeline.Dispose();
        foreach (var uniform in _uniforms) uniform?.Dispose();
    }

    internal static GraphicsMaterial Create(GraphicsDevice device, MaterialDefinition definition,
        Func<string, string> source, Func<string, TextureFilter, Texture2D> texture)
    {
        VertexLayout[] layouts = definition.Slots.Select(slot => new VertexLayout(slot.Stride, slot.PerInstance,
            slot.Attributes.Select(a => new VertexAttribute(a.Location, a.Format, a.Offset)).ToArray())).ToArray();
        var state = new RasterState(definition.Topology, definition.Blend, definition.Cull, definition.Depth, definition.DepthWrite)
        {
            ColorMask = definition.ColorMask,
            ClockwiseFront = definition.ClockwiseFront,
            Stencil = definition.Stencil?.Build()
        };
        RenderPipeline pipeline = device.CreateRenderPipeline(source(definition.Shader), definition.Vertex, definition.Fragment,
            layouts, definition.Bindings.Select(binding => binding.Kind).ToArray(), state);
        var uniforms = new GraphicsBuffer?[definition.Bindings.Length];
        try
        {
            var entries = new RenderBinding[uniforms.Length];
            for (int i = 0; i < entries.Length; i++)
            {
                var binding = definition.Bindings[i];
                switch (binding.Kind)
                {
                    case RenderBindingKind.Uniform:
                        byte[] data = binding.Bytes ?? new byte[checked(binding.Values!.Length * sizeof(float))];
                        if (binding.Values is { } values)
                            for (int j = 0; j < values.Length; j++)
                                BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(j * sizeof(float)), values[j]);
                        var buffer = device.CreateGraphicsBuffer(GraphicsBufferKind.Uniform, data.Length);
                        uniforms[i] = buffer;
                        buffer.Write(0, data);
                        entries[i] = RenderBinding.Uniform(buffer);
                        break;
                    case RenderBindingKind.Texture:
                        entries[i] = RenderBinding.Sampled(texture(binding.Path!, binding.Filter));
                        break;
                    case RenderBindingKind.Sampler:
                        entries[i] = RenderBinding.Sampler(binding.Filter, binding.Wrap);
                        break;
                }
            }
            return new GraphicsMaterial(pipeline, pipeline.Bind(entries), uniforms);
        }
        catch
        {
            pipeline.Dispose();
            foreach (var uniform in uniforms) uniform?.Dispose();
            throw;
        }
    }
}

internal sealed class MaterialStencilFace
{
    public DepthCompare Compare { get; set; } = DepthCompare.Always;
    public StencilOperation Pass { get; set; }
    public StencilOperation Fail { get; set; }
    public StencilOperation DepthFail { get; set; }
    internal StencilFace Build() => new(Compare, Pass, Fail, DepthFail);
}

internal sealed class MaterialStencil
{
    public MaterialStencilFace Front { get; set; } = new();
    public MaterialStencilFace Back { get; set; } = new();
    public byte ReadMask { get; set; } = 255;
    public byte WriteMask { get; set; } = 255;
    internal StencilState Build() => new(Front?.Build() ?? default, Back?.Build() ?? default, ReadMask, WriteMask);
}

internal sealed record MaterialAttribute(int Location, VertexFormat Format, int Offset);
internal sealed record MaterialSlot(int Stride, bool PerInstance, MaterialAttribute[] Attributes);
internal sealed record MaterialBinding(RenderBindingKind Kind, string? Path = null, float[]? Values = null,
    byte[]? Bytes = null, TextureFilter Filter = TextureFilter.Linear, TextureWrap Wrap = TextureWrap.Clamp);

internal sealed record MaterialDefinition
{
    public int Version { get; set; }
    public string Shader { get; set; } = "";
    public string Vertex { get; set; } = "vs";
    public string Fragment { get; set; } = "fs";
    public PrimitiveTopology Topology { get; set; }
    public BlendMode Blend { get; set; } = BlendMode.Opaque;
    public MeshCullMode Cull { get; set; }
    public DepthCompare Depth { get; set; }
    public bool DepthWrite { get; set; }
    public ColorWriteChannels? ColorMask { get; set; }
    public bool ClockwiseFront { get; set; }
    public MaterialStencil? Stencil { get; set; }
    public MaterialSlot[] Slots { get; set; } = [];
    public MaterialBinding[] Bindings { get; set; } = [];

    public static MaterialDefinition Parse(string json)
    {
        MaterialDefinition definition;
        try { definition = JsonSerializer.Deserialize(json, MaterialJsonContext.Default.MaterialDefinition) ?? throw new JsonException(); }
        catch (JsonException error) { throw new InvalidDataException("JSON de material inválido.", error); }
        if (definition.Version != 1) throw new InvalidDataException("Versão de material não suportada.");
        ValidatePath(definition.Shader, ".wgsl");
        if (string.IsNullOrWhiteSpace(definition.Vertex) || string.IsNullOrWhiteSpace(definition.Fragment) ||
            definition.Slots is null || definition.Slots.Any(slot => slot?.Attributes is not { Length: > 0 } ||
                slot.Attributes.Any(a => a is null)) || definition.Bindings is null)
            throw new InvalidDataException("Pontos de entrada, slots ou bindings de material inválidos.");
        for (int i = 0; i < definition.Bindings.Length; i++)
        {
            var binding = definition.Bindings[i];
            if (binding is null) throw new InvalidDataException($"Binding {i} ausente.");
            if (binding.Kind == RenderBindingKind.Storage)
                throw new InvalidDataException("Associe buffers de storage por código após criá-los no dispositivo.");
            if (binding.Kind == RenderBindingKind.Texture) ValidatePath(binding.Path, ".png");
            if (binding.Kind == RenderBindingKind.Uniform)
            {
                bool values = binding.Values is { Length: > 0 } && binding.Values.All(float.IsFinite);
                bool bytes = binding.Bytes is { Length: > 0 } && binding.Bytes.Length % 4 == 0;
                if ((values && binding.Bytes is null) || (bytes && binding.Values is null)) continue;
                throw new InvalidDataException($"Binding {i} exige values (f32) ou bytes (Base64 alinhada em 4 bytes).");
            }
        }
        return definition;
    }

    private static void ValidatePath(string? value, string extension)
    {
        if (string.IsNullOrWhiteSpace(value) || !value.EndsWith(extension, StringComparison.OrdinalIgnoreCase) ||
            value.IndexOfAny(['\\', ':', '\0']) >= 0 || value.Split('/').Any(part => part is "" or "." or ".."))
            throw new InvalidDataException($"Caminho de recurso inválido: {value}");
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true)]
[JsonSerializable(typeof(MaterialDefinition))]
internal partial class MaterialJsonContext : JsonSerializerContext;
