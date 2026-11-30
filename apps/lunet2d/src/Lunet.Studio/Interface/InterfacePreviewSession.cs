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

    private static IEnumerable<string> ReadIds(LayoutSource node)
    {
        yield return node.Id;
        foreach (var child in node.Children)
        foreach (var name in ReadIds(child)) yield return name;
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
