using System.Numerics;
using System.Text.Json;
using Lunet.Content;
using Lunet.Graphics;
using Lunet.Runtime.Graphics;
using Lunet.Studio.Geometry;

namespace Lunet.Studio.Composition;

public enum CompositionResource { Group, Mesh, Sprite, TileMap }

public sealed record CompositionItem(string Id, string Name, string? Parent, CompositionResource Kind, string? Resource,
    Vector3 Position, Vector3 Scale, Quaternion Rotation, Vector3 Pivot, Vector2 Size, bool Hidden, BillboardMode? Billboard, float? AlphaCutoff)
{
    public override string ToString() => string.IsNullOrWhiteSpace(Name) ? Id : Name;
}

public sealed record CameraItem(string Id, Vector3 Eye, Vector3 Target, float? OrthographicHeight)
{
    public override string ToString() => Id;
}
public sealed record CompositionFrame(GeometryFrame Image, Camera3D Camera);

public sealed class CompositionEditor
{
    public const string Initial = """
        {
          "version": 1,
          "background": [22, 25, 35, 255],
          "objects": [],
          "cameras": [{ "id": "principal", "eye": [0, 2, 6], "target": [0, 0, 0] }]
        }
        """;

    private readonly List<string> _undo = [], _redo = [];
    private CompositionDocument _document;

    public CompositionEditor(string json)
    {
        _document = CompositionDocument.Parse(json);
        Source = json;
    }

    public string Source { get; private set; }

    public IReadOnlyList<CompositionItem> Items => _document.Objects.Select(node =>
    {
        var rotation = node.Rotation is { } q ? new Quaternion(q[0], q[1], q[2], q[3]) : Quaternion.Identity;
        return new CompositionItem(node.Id, node.Name, node.Parent, (CompositionResource)node.Kind, node.Source,
            CompositionDocument.Vector3(node.Position, Vector3.Zero), CompositionDocument.Vector3(node.Scale, Vector3.One), rotation,
            CompositionDocument.Vector3(node.Pivot, Vector3.Zero), CompositionDocument.Vector2(node.Size, Vector2.One),
            node.Hidden, node.Billboard, node.AlphaCutoff);
    }).ToArray();

    public IReadOnlyList<CameraItem> Cameras => _document.Cameras.Select(camera => new CameraItem(camera.Id,
        CompositionDocument.Vector3(camera.Eye, Vector3.Zero), CompositionDocument.Vector3(camera.Target, Vector3.Zero),
        camera.OrthographicHeight)).ToArray();

    public string Add(CompositionResource kind, string? resource, string? parent = null)
    {
        var id = Guid.NewGuid().ToString("N");
        Edit(document => document.Objects = [.. document.Objects, new CompositionObject
        {
            Id = id, Name = kind == CompositionResource.Group ? "Grupo" : Path.GetFileNameWithoutExtension(resource) ?? "Recurso",
            Parent = parent, Kind = (CompositionKind)kind, Source = resource
        }]);
        return id;
    }

    public string Duplicate(string id)
    {
        var next = Guid.NewGuid().ToString("N");
        Edit(document =>
        {
            var clone = Find(document, id);
            var copy = JsonSerializer.Deserialize(JsonSerializer.Serialize(clone, CompositionJsonContext.Default.CompositionObject),
                CompositionJsonContext.Default.CompositionObject)!;
            copy.Id = next;
            if (!string.IsNullOrEmpty(copy.Name)) copy.Name += " (cópia)";
            document.Objects = [.. document.Objects, copy];
        });
        return next;
    }

    public void Remove(string id) => Edit(document =>
    {
        if (document.Objects.Any(node => node.Parent == id))
            throw new InvalidOperationException("Mova os itens do grupo antes de removê-lo.");
        document.Objects = document.Objects.Where(node => node.Id != id).ToArray();
    });

    public void Change(CompositionItem item) => Edit(document =>
    {
        var node = Find(document, item.Id);
        node.Name = item.Name;
        node.Parent = item.Parent;
        node.Source = item.Resource;
        node.Position = Components(item.Position);
        node.Scale = Components(item.Scale);
        node.Rotation = [item.Rotation.X, item.Rotation.Y, item.Rotation.Z, item.Rotation.W];
        node.Pivot = Components(item.Pivot);
        node.Size = [item.Size.X, item.Size.Y];
        node.Hidden = item.Hidden;
        node.Billboard = item.Billboard;
        node.AlphaCutoff = item.AlphaCutoff;
    });

    public void Move(string id, int step) => Edit(document =>
    {
        int a = Array.FindIndex(document.Objects, item => item.Id == id);
        if (a < 0) throw new KeyNotFoundException(id);
        int b = Math.Clamp(a + step, 0, document.Objects.Length - 1);
        (document.Objects[a], document.Objects[b]) = (document.Objects[b], document.Objects[a]);
    });

    public void SetCamera(CameraItem item) => Edit(document =>
    {
        var camera = document.Cameras.SingleOrDefault(camera => camera.Id == item.Id);
        if (camera is null) document.Cameras = [.. document.Cameras, camera = new CompositionCamera { Id = item.Id }];
        camera.Eye = Components(item.Eye);
        camera.Target = Components(item.Target);
        camera.OrthographicHeight = item.OrthographicHeight;
    });

    public void SetBackground(int red, int green, int blue, int alpha) => Edit(document => document.Background = [red, green, blue, alpha]);

    public Matrix4x4 World(string id)
    {
        int index = Array.FindIndex(_document.Objects, node => node.Id == id);
        if (index < 0) throw new KeyNotFoundException(id);
        return _document.Worlds(out _)[index];
    }

    /// <summary>
    /// The camera as the game will build it (same formula as SpatialComposition.CreateCamera), with no GPU: the
    /// Studio projects and picks on it whether or not the Vulkan preview is available.
    /// </summary>
    public Camera3D CameraFor(string id, float aspect)
    {
        if (!(aspect > 0 && float.IsFinite(aspect))) throw new ArgumentOutOfRangeException(nameof(aspect));
        var camera = _document.Cameras.FirstOrDefault(item => item.Id == id) ?? throw new KeyNotFoundException($"Câmera ausente: {id}");
        var eye = CompositionDocument.Vector3(camera.Eye, default);
        var target = CompositionDocument.Vector3(camera.Target, default);
        var up = CompositionDocument.Vector3(camera.Up, Vector3.UnitY);
        Matrix4x4 projection = camera.OrthographicHeight is float height
            ? Matrix4x4.CreateOrthographic(height * aspect, height, camera.Near, camera.Far)
            : Matrix4x4.CreatePerspectiveFieldOfView(camera.VerticalFov, aspect, camera.Near, camera.Far);
        return new Camera3D(Matrix4x4.CreateLookAt(eye, target, up), projection);
    }

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    public bool Undo() => Restore(_undo, _redo);
    public bool Redo() => Restore(_redo, _undo);

    private void Edit(Action<CompositionDocument> change)
    {
        var document = CompositionDocument.Parse(Source);
        change(document);
        _ = document.Worlds(out _);
        string json = JsonSerializer.Serialize(document, CompositionJsonContext.Default.CompositionDocument);
        if (json == Source) return;
        _undo.Add(Source);
        if (_undo.Count > 48) _undo.RemoveAt(0);
        _redo.Clear();
        (_document, Source) = (document, json);
    }

    private bool Restore(List<string> from, List<string> to)
    {
        if (from.Count == 0) return false;
        string source = from[^1];
        from.RemoveAt(from.Count - 1);
        to.Add(Source);
        (_document, Source) = (CompositionDocument.Parse(source), source);
        return true;
    }

    private static CompositionObject Find(CompositionDocument document, string id) =>
        document.Objects.FirstOrDefault(node => node.Id == id) ?? throw new KeyNotFoundException(id);

    private static float[] Components(Vector3 v) => [v.X, v.Y, v.Z];

    public static CompositionFrame Render(string source, string cameraId, Func<string, bool> exists, Func<string, byte[]> read,
        int width, int height, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var backend = new WgpuGraphicsBackend();
        backend.Resize(width, height);
        var device = new GraphicsDevice(backend, width, height);
        device.Resize(width, height);
        using var content = new ContentManager(new WorkspaceContent(exists, read), device) { StaticModelReader = StaticGltfReader.Instance };
        using var composition = new SpatialComposition(CompositionDocument.Parse(source), device, content);
        var camera = composition.CreateCamera(cameraId, (float)width / height);
        token.ThrowIfCancellationRequested();
        if (!backend.BeginFrame()) throw new InvalidOperationException("O dispositivo não abriu o quadro.");
        try
        {
            using (device.BeginRenderPass(null, composition.Background, 1f))
                composition.Draw(camera, Matrix4x4.Identity);
        }
        finally { backend.EndFrame(true); }
        var rgba = new byte[checked(width * height * 4)];
        backend.CopyScreenRgba(rgba);
        token.ThrowIfCancellationRequested();
        return new CompositionFrame(new GeometryFrame(width, height, rgba), camera);
    }

    private sealed class WorkspaceContent(Func<string, bool> exists, Func<string, byte[]> read) : IContentSource
    {
        public bool Exists(string path) => exists("Content/" + path);
        public Stream Open(string path) => new MemoryStream(read("Content/" + path), writable: false);
    }
}
