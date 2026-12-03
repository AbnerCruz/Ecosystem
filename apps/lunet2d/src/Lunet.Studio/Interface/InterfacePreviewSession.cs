using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Lunet.Content;
using Lunet.Graphics;
using Lunet.Input;
using Lunet.Runtime;
using Lunet.UI;

namespace Lunet.Studio.Interface;

public enum InterfaceElement { Panel, Stack, List, Label, Image, Button, Slider }

public sealed class InterfacePreviewSession : IDisposable
{
    public const string Initial = """
        {
          "version": 1,
          "root": {
            "id": "hud",
            "kind": "stack",
            "offsetMin": [12, 12],
            "offsetMax": [-12, -12],
            "padding": 12,
            "spacing": 12,
            "background": "#232540",
            "children": [
              {"id": "title", "kind": "label", "extent": 34, "textScale": 2, "text": "Menu"},
              {"id": "play", "kind": "button", "extent": 48, "text": "Jogar", "event": "start"},
              {"id": "volume", "kind": "slider", "extent": 42, "value": 0.65, "event": "volume"}
            ]
          }
        }
        """;

    private readonly SoftwareGraphicsBackend _backend;
    private readonly GraphicsDevice _graphics;
    private readonly ContentManager _content;
    private readonly InterfaceLayout _layout;
    private readonly SpriteBatch _batch;

    public InterfacePreviewSession(string source, int width, int height, bool safeInset,
        Func<string, bool> exists, Func<string, byte[]> read)
    {
        _backend = new SoftwareGraphicsBackend(width, height);
        _graphics = new GraphicsDevice(_backend, width, height);
        _graphics.Resize(width, height);
        if (safeInset) _graphics.SetDisplay(1, 0, 26, 0, 20);
        _content = new ContentManager(new WorkspaceResources(exists, read), _graphics);
        var definition = InterfaceLayout.Parse(source);
        try
        {
            _layout = new InterfaceLayout(definition, _graphics, _content);
            _layout.Arrange(_graphics.SafeArea);
        }
        catch { _content.Dispose(); _graphics.ReleaseResources(); throw; }
        _batch = new SpriteBatch(_graphics);
        Ids = ReadIds(definition.Root!).ToArray();
        Depths = ReadDepths(definition.Root!, 0).ToArray();
    }

    public int Width => _backend.Width;
    public int Height => _backend.Height;
    public IReadOnlyList<string> Ids { get; }
    public string? LastEvent { get; private set; }

    public void PointerAt(Vector2 position, bool down, bool pressed, bool released)
        => _layout.Update(new Pointer(down, pressed, released, _graphics.SurfaceToVirtual(position)),
            (name, value) => LastEvent = value is float number ? $"{name} · {number:0.00}" : name);

    public void Scroll(string id, float amount) => _layout.SetScroll(id, amount);

    public byte[] Frame(string? bounds = null)
    {
        _graphics.Clear(new Color(16, 18, 29));
        _layout.Draw(_batch);
        if (bounds is not null)
        {
            var r = _layout.Bounds(bounds);
            _batch.Begin();
            var accent = new Color(253, 190, 67);
            _batch.Draw(new RectangleF(r.X, r.Y, r.Width, 1), accent);
            _batch.Draw(new RectangleF(r.X, r.Bottom - 1, r.Width, 1), accent);
            _batch.Draw(new RectangleF(r.X, r.Y, 1, r.Height), accent);
            _batch.Draw(new RectangleF(r.Right - 1, r.Y, 1, r.Height), accent);
            _batch.End();
        }
        var rgba = new byte[checked(Width * Height * 4)];
        _backend.CopyScreenRgba(rgba);
        return rgba;
    }

    /// <summary>An element's rectangle on the preview surface (pixels of <see cref="Frame"/>).</summary>
    public RectangleF SurfaceBounds(string id)
    {
        var r = _layout.Bounds(id);
        var a = _graphics.VirtualToSurface(new Vector2(r.X, r.Y));
        var b = _graphics.VirtualToSurface(new Vector2(r.Right, r.Bottom));
        return new RectangleF(a.X, a.Y, b.X - a.X, b.Y - a.Y);
    }

    /// <summary>The deepest element under a surface point (the one a tap means), or null outside the layout.</summary>
    public string? Hit(Vector2 surface)
    {
        string? found = null;
        foreach (string id in Ids) // pre-order: a later match is a descendant or a sibling drawn above
            if (SurfaceBounds(id) is var r && surface.X >= r.X && surface.X < r.Right && surface.Y >= r.Y && surface.Y < r.Bottom) found = id;
        return found;
    }

    /// <summary>Depth of each element in the tree, in the order of <see cref="Ids"/> (for the hierarchy).</summary>
    public IReadOnlyList<int> Depths { get; private set; } = [];

    private static IEnumerable<string> ReadIds(LayoutSource node)
    {
        yield return node.Id;
        foreach (var child in node.Children)
        foreach (var name in ReadIds(child)) yield return name;
    }

    private static IEnumerable<int> ReadDepths(LayoutSource node, int depth)
    {
        yield return depth;
        foreach (var child in node.Children)
        foreach (int d in ReadDepths(child, depth + 1)) yield return d;
    }

    private static readonly JsonSerializerOptions Indented = new(JsonSerializerOptions.Default) { WriteIndented = true };

    private static (JsonObject Document, JsonObject Root) Open(string json)
    {
        var document = JsonNode.Parse(json)?.AsObject() ?? throw new InvalidDataException("Layout sem raiz.");
        return (document, document["root"]?.AsObject() ?? throw new InvalidDataException("Layout sem raiz."));
    }

    /// <summary>A copy of an element's own properties (without its children), for the inspector.</summary>
    public static JsonObject Properties(string json, string id)
    {
        var node = Find(Open(json).Root, id) ?? throw new InvalidDataException("Elemento inexistente.");
        var copy = node.DeepClone().AsObject();
        copy.Remove("children");
        return copy;
    }

    /// <summary>The kind of an element's parent ("panel", "stack", "list"), or null for the root.</summary>
    public static string? ParentKind(string json, string id)
    {
        var parent = Parent(Open(json).Root, id);
        return parent?["kind"]?.GetValue<string>().ToLowerInvariant() ?? (parent is null ? null : "panel");
    }

    /// <summary>Sets (or with null removes) one property of an element. Renaming the ID keeps it unique.</summary>
    public static string Set(string json, string id, string property, JsonNode? value)
    {
        var (document, root) = Open(json);
        var node = Find(root, id) ?? throw new InvalidDataException("Elemento inexistente.");
        if (property == "id")
        {
            string next = value?.GetValue<string>()?.Trim() ?? "";
            if (next.Length == 0) throw new ArgumentException("Informe o ID.");
            if (next != id && Find(root, next) is not null) throw new InvalidDataException("Já existe um elemento com esse ID.");
        }
        if (property == "children") throw new ArgumentException("Use a hierarquia para mudar os filhos.");
        if (value is null) node.Remove(property); else node[property] = value.DeepClone();
        return document.ToJsonString(Indented);
    }

    /// <summary>Removes an element and its children (never the root).</summary>
    public static string Remove(string json, string id)
    {
        var (document, root) = Open(json);
        var parent = Parent(root, id) ?? throw new InvalidDataException("A raiz não pode ser apagada.");
        var children = parent["children"]!.AsArray();
        children.Remove(children.First(c => c?["id"]?.GetValue<string>() == id));
        return document.ToJsonString(Indented);
    }

    /// <summary>Moves an element among its siblings (the order of a stack or list).</summary>
    public static string Reorder(string json, string id, int index)
    {
        var (document, root) = Open(json);
        var parent = Parent(root, id) ?? throw new InvalidDataException("A raiz não tem irmãos.");
        var children = parent["children"]!.AsArray();
        var node = children.First(c => c?["id"]?.GetValue<string>() == id)!;
        children.Remove(node);
        children.Insert(Math.Clamp(index, 0, children.Count), node);
        return document.ToJsonString(Indented);
    }

    /// <summary>Index of an element among its siblings.</summary>
    public static int IndexOf(string json, string id)
    {
        var parent = Parent(Open(json).Root, id);
        return parent is null ? 0 : parent["children"]!.AsArray().Select(c => c?["id"]?.GetValue<string>()).ToList().IndexOf(id);
    }

    /// <summary>Shifts an anchored element (a child of a panel) by moving both offsets: a drag on the canvas.</summary>
    public static string Offset(string json, string id, float dx, float dy)
    {
        var (document, root) = Open(json);
        var node = Find(root, id) ?? throw new InvalidDataException("Elemento inexistente.");
        foreach (string key in new[] { "offsetMin", "offsetMax" })
        {
            float x = node[key]?[0]?.GetValue<float>() ?? 0, y = node[key]?[1]?.GetValue<float>() ?? 0;
            node[key] = new JsonArray(MathF.Round(x + dx), MathF.Round(y + dy));
        }
        return document.ToJsonString(Indented);
    }

    /// <summary>A free ID from a base name (botao, botao-2, …).</summary>
    public static string FreeId(string json, string name)
    {
        var root = Open(json).Root;
        if (Find(root, name) is null) return name;
        int n = 2;
        while (Find(root, $"{name}-{n}") is not null) n++;
        return $"{name}-{n}";
    }

    private static JsonObject? Parent(JsonObject node, string id)
    {
        if (node["children"] is not JsonArray children) return null;
        foreach (var child in children)
        {
            if (child is not JsonObject item) continue;
            if (item["id"]?.GetValue<string>() == id) return node;
            if (Parent(item, id) is { } found) return found;
        }
        return null;
    }

    public static string Add(string json, string parent, string id, InterfaceElement kind, string? content)
    {
        if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("Informe o ID.");
        var document = JsonNode.Parse(json)?.AsObject() ?? throw new InvalidDataException("Layout sem raiz.");
        var root = document["root"]?.AsObject() ?? throw new InvalidDataException("Layout sem raiz.");
        if (Find(root, id) is not null) throw new InvalidDataException("Já existe um elemento com esse ID.");
        var container = Find(root, parent) ?? throw new InvalidDataException("O elemento pai não existe.");
        string containerKind = container["kind"]?.GetValue<string>() ?? "panel";
        if (containerKind.ToLowerInvariant() is not ("list" or "stack" or "panel")) throw new InvalidDataException("O pai precisa ser um contêiner.");
        if (container["children"] is null) container["children"] = new JsonArray();
        var inserted = new JsonObject { ["id"] = id, ["kind"] = kind.ToString() };
        if (kind is InterfaceElement.Label or InterfaceElement.Button) inserted["text"] = content;
        if (kind == InterfaceElement.Image)
        {
            if (string.IsNullOrWhiteSpace(content)) throw new InvalidDataException("Informe o PNG relativo a Content.");
            inserted["texture"] = content;
        }
        container["children"]!.AsArray().Add(inserted);
        return document.ToJsonString(new JsonSerializerOptions(JsonSerializerOptions.Default) { WriteIndented = true });
    }

    private static JsonObject? Find(JsonObject node, string id)
    {
        if (node["id"]?.GetValue<string>() == id) return node;
        if (node["children"] is not JsonArray children) return null;
        foreach (var child in children)
            if (child is JsonObject item && Find(item, id) is { } found) return found;
        return null;
    }

    public void Dispose()
    {
        _layout.Dispose();
        _content.Dispose();
        _graphics.ReleaseResources();
    }

    private sealed class WorkspaceResources(Func<string, bool> exists, Func<string, byte[]> read) : IContentSource
    {
        public bool Exists(string path) => exists("Content/" + path);
        public Stream Open(string path) => new MemoryStream(read("Content/" + path), writable: false);
    }
}
