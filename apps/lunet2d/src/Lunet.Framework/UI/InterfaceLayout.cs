using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Lunet.Content;
using Lunet.Graphics;
using Lunet.Input;

namespace Lunet.UI;

/// <summary>Interface desenhada pelo Framework a partir de um layout declarativo, com handlers escolhidos pelo jogo.</summary>
/// <example>
/// <code>
/// using var layout = content.LoadInterface("Interface/hud.interface.json");
/// layout.Arrange(device.SafeArea);
/// layout.Update(input.Pointer, (name, value) => log.Info(name));
/// layout.Draw(batch);
/// </code>
/// </example>
public sealed class InterfaceLayout : IDisposable
{
    private readonly List<Node> _order = [];
    private readonly Dictionary<string, Node> _byId = new(StringComparer.Ordinal);
    private readonly Node _root;
    private readonly SpriteFont _fallback;
    private Node? _pressed;
    private RectangleF? _area;
    private bool _disposed;

    private sealed class Node
    {
        internal required LayoutSource NodeSource;
        internal required LayoutRect Layout;
        internal required SpriteFont Font;
        internal Node[] Children = [];
        internal UiStackItem[] StackItems = [];
        internal RectangleF[] StackResult = [];
        internal Color Background, Foreground;
        internal Texture2D? Texture;
        internal NineSlice? Slice;
        internal RectangleF Bounds, Clip;
        internal float Value, Scroll;
    }

    internal InterfaceLayout(InterfaceSource source, GraphicsDevice device, ContentManager content)
    {
        if (source.Version != 1 || source.Root is null) throw new InvalidDataException("Versão ou raiz de interface inválida.");
        _fallback = SpriteFont.CreateDefault(device);
        try { _root = Build(source.Root, 0); }
        catch { _fallback.Dispose(); throw; }

        Node Build(LayoutSource model, int depth)
        {
            if (depth > 32 || _order.Count >= 4096 || string.IsNullOrWhiteSpace(model.Id) ||
                !Enum.IsDefined(model.Kind) || !Enum.IsDefined(model.Alignment) || model.Children is null ||
                !(model.Extent >= 0 && float.IsFinite(model.Extent)) || !(model.Spacing >= 0 && float.IsFinite(model.Spacing)) ||
                !(model.Padding >= 0 && float.IsFinite(model.Padding)) || !(model.Value >= 0 && model.Value <= 1) ||
                !(model.TextScale > 0 && model.TextScale <= 24))
                throw new InvalidDataException("Nó de interface inválido ou fora dos limites.");
            if (model.Children.Length != 0 && model.Kind is not (LayoutKind.Panel or LayoutKind.Stack or LayoutKind.List))
                throw new InvalidDataException("Somente painéis, pilhas e listas recebem filhos.");
            var node = new Node
            {
                NodeSource = model,
                Layout = new LayoutRect(Vector(model.AnchorMin), Vector(model.AnchorMax), Vector(model.OffsetMin), Vector(model.OffsetMax)),
                Font = model.Font is { Length: > 0 } font ? content.LoadTrueTypeFont(PathValue(font), model.FontHeight).Font : _fallback,
                Background = Paint(model.Background, model.Kind is LayoutKind.Button or LayoutKind.Slider ? new Color(60, 64, 95) : Color.Transparent),
                Foreground = Paint(model.Foreground, Color.White), Value = model.Value
            };
            if (!_byId.TryAdd(model.Id, node)) throw new InvalidDataException($"ID repetido: {model.Id}.");
            _order.Add(node);
            if (model.Texture is { Length: > 0 } texture)
            {
                node.Texture = content.LoadTexture(PathValue(texture));
                if (model.Borders is [var a, var b, var c, var d])
                    node.Slice = new NineSlice(node.Texture, new RectangleF(0, 0, node.Texture.Width, node.Texture.Height), a, b, c, d);
                else if (model.Borders is not null) throw new InvalidDataException("As bordas nine-slice exigem quatro valores.");
            }
            else if (model.Kind == LayoutKind.Image) throw new InvalidDataException($"Imagem sem textura: {model.Id}.");
            node.Children = model.Children.Select(child => Build(child ?? throw new InvalidDataException("Filho ausente."), depth + 1)).ToArray();
            node.StackItems = node.Children.Select(child => child.NodeSource.Flex
                ? UiStackItem.Flex() : UiStackItem.Fixed(child.NodeSource.Extent)).ToArray();
            node.StackResult = new RectangleF[node.Children.Length];
            return node;
        }
    }

    internal static InterfaceSource Parse(string json)
    {
        try { return JsonSerializer.Deserialize(json, InterfaceJsonContext.Default.InterfaceSource) ?? throw new JsonException(); }
        catch (JsonException ex) { throw new InvalidDataException("JSON de interface inválido.", ex); }
    }

    /// <summary>Calcula posições dentro de uma área, por exemplo a área segura do dispositivo.</summary>
    /// <param name="area">Retângulo em coordenadas de jogo, compartilhado com a entrada.</param>
    public void Arrange(RectangleF area)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_area == area) return;
        ArrangeNode(_root, area, area);
        _area = area;
    }

    private static void ArrangeNode(Node node, RectangleF parent, RectangleF inheritedClip, RectangleF? assigned = null)
    {
        node.Bounds = assigned ?? node.Layout.GetBounds(parent);
        node.Clip = Geometry.Intersection(inheritedClip, node.Bounds, out var visible) ? visible : default;
        var item = node.NodeSource;
        bool stacked = item.Kind is LayoutKind.Stack or LayoutKind.List;
        RectangleF childClip = item.Clip || item.Kind == LayoutKind.List ? node.Clip : inheritedClip;
        if (stacked)
        {
            var layout = item.Horizontal ? UiStackLayout.Horizontal(item.Spacing, item.Padding, item.Alignment) :
                UiStackLayout.Vertical(item.Spacing, item.Padding, item.Alignment);
            var bounds = node.Bounds;
            if (item.Kind == LayoutKind.List)
            {
                float fixedSize = 2 * item.Padding + Math.Max(0, node.Children.Length - 1) * item.Spacing;
                foreach (var child in node.Children)
                    if (!child.NodeSource.Flex) fixedSize += child.NodeSource.Extent;
                float axis = item.Horizontal ? bounds.Width : bounds.Height;
                float offset = Math.Min(node.Scroll, Math.Max(0, fixedSize - axis));
                bounds = item.Horizontal ? new(bounds.X - offset, bounds.Y, Math.Max(axis, fixedSize), bounds.Height) :
                    new(bounds.X, bounds.Y - offset, bounds.Width, Math.Max(axis, fixedSize));
            }
            layout.Arrange(bounds, node.StackItems, node.StackResult);
        }
        for (int i = 0; i < node.Children.Length; i++)
            ArrangeNode(node.Children[i], node.Bounds, childClip, stacked ? node.StackResult[i] : null);
    }

    /// <summary>Consulta os limites de um elemento após Arrange.</summary>
    /// <param name="id">ID do elemento.</param>
    /// <returns>Retângulo no espaço de entrada e desenho.</returns>
    public RectangleF Bounds(string id) => _byId[id].Bounds;

    /// <summary>Rola uma lista em unidades de layout.</summary>
    /// <param name="id">ID da lista.</param>
    /// <param name="offset">Distância não negativa a partir do começo.</param>
    public void SetScroll(string id, float offset)
    {
        var node = _byId[id];
        if (node.NodeSource.Kind != LayoutKind.List || !float.IsFinite(offset) || offset < 0)
            throw new ArgumentException("Lista ou deslocamento inválido.");
        node.Scroll = offset;
        if (_area is not { } current) return;
        _area = null;
        Arrange(current);
    }

    /// <summary>Processa ponteiro e entrega eventos pelo ID ou nome explícito do arquivo.</summary>
    /// <param name="pointer">Ponteiro em coordenadas da área definida em Arrange.</param>
    /// <param name="handler">Botões entregam nulo. Sliders entregam um valor entre zero e um.</param>
    public void Update(Pointer pointer, Action<string, float?> handler)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(handler);
        if (!pointer.IsDown && !pointer.WasPressed && !pointer.WasReleased)
        {
            _pressed = null;
            return;
        }
        if (pointer.WasPressed)
        {
            _pressed = null;
            for (int i = _order.Count - 1; i >= 0; i--)
            {
                Node node = _order[i];
                if (node.NodeSource.Kind is not (LayoutKind.Button or LayoutKind.Slider) || !Hit(node, pointer.Position)) continue;
                _pressed = node;
                break;
            }
        }
        if (_pressed is not { } selected) return;
        string name = selected.NodeSource.Event ?? selected.NodeSource.Id;
        if (selected.NodeSource.Kind == LayoutKind.Slider && (pointer.IsDown || pointer.WasReleased))
        {
            float value = Math.Clamp((pointer.Position.X - selected.Bounds.X) / selected.Bounds.Width, 0, 1);
            if (float.IsFinite(value) && value != selected.Value) { selected.Value = value; handler(name, value); }
        }
        if (!pointer.WasReleased) return;
        _pressed = null;
        if (selected.NodeSource.Kind == LayoutKind.Button && Hit(selected, pointer.Position)) handler(name, null);
    }

    private static bool Hit(Node node, Vector2 p) =>
        node.Clip.Width > 0 && node.Clip.Height > 0 && node.Clip.Contains(p);

    /// <summary>Desenha a interface usando batches e recorte do Framework.</summary>
    /// <param name="batch">Batch fechado do dispositivo ativo.</param>
    public void Draw(SpriteBatch batch)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(batch);
        foreach (var node in _order)
        {
            var s = node.NodeSource;
            if (node.Clip.Width <= 0 || node.Clip.Height <= 0 ||
                (node.Background.A == 0 && node.Texture is null && string.IsNullOrEmpty(s.Text) && s.Kind != LayoutKind.Slider)) continue;
            batch.Begin(clip: node.Clip);
            try
            {
                if (node.Background.A > 0) batch.Draw(node.Bounds, node.Background);
                if (node.Slice is { } slice) batch.Draw(slice, node.Bounds, Color.White);
                else if (node.Texture is { } texture) batch.Draw(texture, node.Bounds, Color.White);
                if (s.Kind == LayoutKind.Slider)
                {
                    float padding = Math.Min(5, node.Bounds.Width / 2);
                    float extent = Math.Max(0, node.Bounds.Width - 2 * padding);
                    batch.Draw(new RectangleF(node.Bounds.X + padding, node.Bounds.Y + node.Bounds.Height / 2 - 2,
                        extent * node.Value, 4), node.Foreground);
                }
                if (s.Text is { Length: > 0 } text)
                {
                    Vector2 size = node.Font.Measure(text, s.TextScale);
                    batch.DrawString(node.Font, text, new Vector2(node.Bounds.X + (node.Bounds.Width - size.X) / 2,
                        node.Bounds.Y + (node.Bounds.Height - size.Y) / 2), node.Foreground, s.TextScale);
                }
            }
            finally { batch.End(); }
        }
    }

    /// <summary>Libera a fonte de fallback criada para a interface.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _fallback.Dispose();
    }

    private static Vector2 Vector(float[] values) => values is [var a, var b] ? new Vector2(a, b) :
        throw new InvalidDataException("Esperado vetor de duas coordenadas.");

    private static string PathValue(string path) =>
        path.IndexOfAny(['\\', ':', '\0']) < 0 && !path.Split('/').Any(part => part is "" or "." or "..") ? path :
            throw new InvalidDataException("Caminho de recurso da interface inválido.");

    private static Color Paint(string? value, Color fallback)
    {
        if (value is null) return fallback;
        string hex = value.TrimStart('#');
        if (hex.Length is not (6 or 8) || !uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgba))
            throw new InvalidDataException("Use cor #RRGGBB ou #RRGGBBAA.");
        return hex.Length == 6 ? Color.FromHex(rgba) : Color.FromHex(rgba >> 8).WithAlpha((byte)rgba);
    }
}

internal enum LayoutKind { Panel, Stack, List, Label, Image, Button, Slider }

internal sealed class LayoutSource
{
    public string Id { get; set; } = "";
    public LayoutKind Kind { get; set; }
    public float[] AnchorMin { get; set; } = [0, 0];
    public float[] AnchorMax { get; set; } = [1, 1];
    public float[] OffsetMin { get; set; } = [0, 0];
    public float[] OffsetMax { get; set; } = [0, 0];
    public bool Clip { get; set; }
    public bool Horizontal { get; set; }
    public UiStackAlignment Alignment { get; set; }
    public float Extent { get; set; } = 48;
    public float Padding { get; set; }
    public float Spacing { get; set; }
    public bool Flex { get; set; }
    public string? Background { get; set; }
    public string? Foreground { get; set; }
    public string? Font { get; set; }
    public float FontHeight { get; set; } = 16;
    public float TextScale { get; set; } = 1;
    public string? Texture { get; set; }
    public float[]? Borders { get; set; }
    public string? Text { get; set; }
    public string? Event { get; set; }
    public float Value { get; set; } = 0.5f;
    public LayoutSource[] Children { get; set; } = [];
}

internal sealed class InterfaceSource
{
    public int Version { get; set; }
    public LayoutSource? Root { get; set; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true)]
[JsonSerializable(typeof(InterfaceSource))]
internal partial class InterfaceJsonContext : JsonSerializerContext;
