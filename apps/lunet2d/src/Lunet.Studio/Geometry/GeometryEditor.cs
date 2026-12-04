using System.Numerics;
using Lunet.Graphics;

namespace Lunet.Studio.Geometry;

public enum GeometryShape { Plane, Box, Disk, Cylinder, Sphere }

/// <summary>Model operations produce reversible snapshots. A rejected operation leaves the current source untouched.</summary>
public sealed class GeometryEditor(GeometryDocument initial)
{
    private const int HistoryLimit = 32;
    private readonly List<GeometryDocument> _undo = [];
    private readonly Stack<GeometryDocument> _redo = new();
    public GeometryDocument Document { get; private set; } = initial;

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    public bool Undo()
    {
        if (!CanUndo) return false;
        _redo.Push(Document);
        Document = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        return true;
    }

    public bool Redo()
    {
        if (!_redo.TryPop(out var next)) return false;
        _undo.Add(Document);
        Document = next;
        return true;
    }

    public void Replace(GeometryDocument next)
    {
        next.Validate();
        _undo.Add(Document);
        if (_undo.Count > HistoryLimit) _undo.RemoveAt(0);
        _redo.Clear();
        Document = next;
    }

    public Guid AddShape(GeometryShape shape, string name, Vector3 size, int segments = 24)
    {
        if (size.X <= 0 || size.Y <= 0 || size.Z <= 0 || segments is < 3 or > 128)
            throw new ArgumentOutOfRangeException(nameof(size), "As dimensões devem ser positivas e os segmentos devem estar entre 3 e 128.");
        var mesh = GeometryShapes.Make(shape, size, segments);
        var obj = new GeometryObject(Guid.NewGuid(), name, null, mesh.Id, Matrix4x4.Identity);
        Replace(Document with { Objects = [.. Document.Objects, obj], Meshes = [.. Document.Meshes, mesh] });
        return obj.Id;
    }

    public Guid AddEmptyMesh(string name)
    {
        var mesh = new GeometryMesh(Guid.NewGuid(), [], []);
        var obj = new GeometryObject(Guid.NewGuid(), name, null, mesh.Id, Matrix4x4.Identity);
        Replace(Document with { Objects = [.. Document.Objects, obj], Meshes = [.. Document.Meshes, mesh] });
        return obj.Id;
    }

    public Guid AddGroup(string name)
    {
        var obj = new GeometryObject(Guid.NewGuid(), name, null, null, Matrix4x4.Identity);
        Replace(Document with { Objects = [.. Document.Objects, obj] });
        return obj.Id;
    }

    public Guid Duplicate(Guid objectId, bool instance)
    {
        var source = Object(objectId);
        var meshes = Document.Meshes;
        Guid? meshId = source.Mesh;
        if (!instance && meshId is Guid)
        {
            var mesh = Mesh(objectId);
            var ids = mesh.Vertices.ToDictionary(v => v.Id, _ => Guid.NewGuid());
            var copy = new GeometryMesh(Guid.NewGuid(),
                mesh.Vertices.Select(v => v with { Id = ids[v.Id] }).ToArray(),
                mesh.Faces.Select(f => f with { Id = Guid.NewGuid(), A = ids[f.A], B = ids[f.B], C = ids[f.C] }).ToArray());
            meshId = copy.Id;
            meshes = [.. meshes, copy];
        }
        var obj = source with { Id = Guid.NewGuid(), Mesh = meshId, Name = source.Name + " cópia" };
        Replace(Document with { Objects = [.. Document.Objects, obj], Meshes = meshes });
        return obj.Id;
    }

    public void SetLocal(Guid objectId, Matrix4x4 local) =>
        Replace(Document with { Objects = Document.Objects.Select(o => o.Id == objectId ? o with { Local = local } : o).ToArray() });

    public void SetParent(Guid objectId, Guid? parent)
    {
        var source = Object(objectId);
        if (parent == source.Parent) return;
        var world = World(objectId);
        var parentWorld = parent.HasValue ? World(parent.Value) : Matrix4x4.Identity;
        if (!Matrix4x4.Invert(parentWorld, out var inverse))
            throw new InvalidDataException("A transformação do grupo não permite preservar a posição do objeto.");
        var pending = Document.Objects.Where(o => o.Id != objectId).Append(source with { Parent = parent, Local = world * inverse }).ToList();
        var sorted = new List<GeometryObject>(pending.Count);
        var seen = new HashSet<Guid>();
        while (pending.Count != 0)
        {
            int next = pending.FindIndex(o => o.Parent is null || seen.Contains(o.Parent.Value));
            if (next < 0) throw new InvalidDataException("O agrupamento formaria um ciclo.");
            var obj = pending[next];
            pending.RemoveAt(next);
            sorted.Add(obj);
            seen.Add(obj.Id);
        }
        Replace(Document with { Objects = sorted.ToArray() });
    }

    public void RemoveObject(Guid objectId)
    {
        _ = Object(objectId);
        var remove = new HashSet<Guid> { objectId };
        foreach (var obj in Document.Objects)
            if (obj.Parent is Guid parent && remove.Contains(parent)) remove.Add(obj.Id);
        var objects = Document.Objects.Where(obj => !remove.Contains(obj.Id)).ToArray();
        var used = objects.Where(o => o.Mesh.HasValue).Select(o => o.Mesh.GetValueOrDefault()).ToHashSet();
        Replace(Document with { Objects = objects, Meshes = Document.Meshes.Where(m => used.Contains(m.Id)).ToArray() });
    }

    public Guid AddVertex(Guid objectId, Vector3 position, Vector2 uv)
    {
        var mesh = Mesh(objectId);
        var vertex = new GeometryVertex(Guid.NewGuid(), position, uv, Color.White.PackedRgba);
        ReplaceMesh(mesh with { Vertices = [.. mesh.Vertices, vertex] });
        return vertex.Id;
    }

    public Guid AddFace(Guid objectId, Guid a, Guid b, Guid c, Guid? material = null)
    {
        var mesh = Mesh(objectId);
        var face = new GeometryFace(Guid.NewGuid(), a, b, c, material);
        ReplaceMesh(mesh with { Faces = [.. mesh.Faces, face] }, recalculate: true);
        return face.Id;
    }

    public void RemoveFaces(Guid objectId, IReadOnlySet<Guid> selected)
    {
        var mesh = Mesh(objectId);
        ReplaceMesh(mesh with { Faces = mesh.Faces.Where(f => !selected.Contains(f.Id)).ToArray() }, recalculate: true);
    }

    public void RemoveVertices(Guid objectId, IReadOnlySet<Guid> selected)
    {
        var mesh = Mesh(objectId);
        ReplaceMesh(mesh with
        {
            Vertices = mesh.Vertices.Where(v => !selected.Contains(v.Id)).ToArray(),
            Faces = mesh.Faces.Where(f => !f.Vertices.Any(selected.Contains)).ToArray(),
        }, recalculate: true);
    }

    public void TransformVertices(Guid objectId, IReadOnlySet<Guid> selected, Matrix4x4 transform, bool worldSpace = false)
    {
        var mesh = Mesh(objectId);
        if (worldSpace)
        {
            var world = World(objectId);
            if (!Matrix4x4.Invert(world, out var inverse)) throw new InvalidDataException("Transformação de mundo singular.");
            transform = world * transform * inverse;
        }
        ReplaceMesh(mesh with { Vertices = mesh.Vertices.Select(v => selected.Contains(v.Id)
            ? v with { Position = Vector3.Transform(v.Position, transform) } : v).ToArray() }, recalculate: true);
    }

    public void TransformUv(Guid objectId, IReadOnlySet<Guid> selected, Matrix3x2 transform)
    {
        var mesh = Mesh(objectId);
        ReplaceMesh(mesh with { Vertices = mesh.Vertices.Select(v => selected.Contains(v.Id)
            ? v with { Uv = Vector2.Transform(v.Uv, transform) } : v).ToArray() });
    }

    public void ProjectUv(Guid objectId, IReadOnlySet<Guid> selected, bool cubic)
    {
        var mesh = Mesh(objectId);
        Vector2 Project(Vector3 p, Vector3 normal) => !cubic ? new(p.X, -p.Y) :
            MathF.Abs(normal.X) >= MathF.Max(MathF.Abs(normal.Y), MathF.Abs(normal.Z)) ? new(p.Z, -p.Y) :
            MathF.Abs(normal.Y) >= MathF.Abs(normal.Z) ? new(p.X, p.Z) : new(p.X, -p.Y);
        ReplaceMesh(mesh with { Vertices = mesh.Vertices.Select(v => selected.Contains(v.Id)
            ? v with { Uv = Project(v.Position, v.Normal ?? Vector3.UnitZ) } : v).ToArray() });
    }

    public void AssignMaterial(Guid objectId, IReadOnlySet<Guid> selected, Guid? material)
    {
        var mesh = Mesh(objectId);
        ReplaceMesh(mesh with { Faces = mesh.Faces.Select(f => selected.Contains(f.Id) ? f with { Material = material } : f).ToArray() });
    }

    public void SaveMaterial(GeometryMaterial material)
    {
        var materials = Document.Materials.Where(m => m.Id != material.Id).Append(material).ToArray();
        Replace(Document with { Materials = materials });
    }

    public void Weld(Guid objectId, IReadOnlySet<Guid> selected, float tolerance)
    {
        if (!(tolerance > 0) || !float.IsFinite(tolerance)) throw new ArgumentOutOfRangeException(nameof(tolerance));
        var mesh = Mesh(objectId);
        var keep = new List<GeometryVertex>();
        var representatives = new List<GeometryVertex>();
        var map = new Dictionary<Guid, Guid>();
        float distance = tolerance * tolerance;
        foreach (var vertex in mesh.Vertices)
        {
            if (selected.Contains(vertex.Id))
            {
                var prior = representatives.Find(v => Vector3.DistanceSquared(v.Position, vertex.Position) <= distance);
                if (prior is not null) { map.Add(vertex.Id, prior.Id); continue; }
                representatives.Add(vertex);
            }
            map.Add(vertex.Id, vertex.Id);
            keep.Add(vertex);
        }
        var points = keep.ToDictionary(v => v.Id, v => v.Position);
        var faces = mesh.Faces.Select(f => f with { A = map[f.A], B = map[f.B], C = map[f.C] })
            .Where(f => !GeometryDocument.Degenerate(points[f.A], points[f.B], points[f.C])).ToArray();
        ReplaceMesh(mesh with { Vertices = keep.ToArray(), Faces = faces }, recalculate: true);
    }

    public void Subdivide(Guid objectId, IReadOnlySet<Guid> selected)
    {
        var mesh = Mesh(objectId);
        var vertices = mesh.Vertices.ToDictionary(v => v.Id);
        var edges = new Dictionary<(Guid, Guid), Guid>();
        Guid Midpoint(Guid a, Guid b)
        {
            var edge = a.CompareTo(b) < 0 ? (a, b) : (b, a);
            if (edges.TryGetValue(edge, out Guid id)) return id;
            var left = vertices[a];
            var right = vertices[b];
            var middle = new GeometryVertex(Guid.NewGuid(), (left.Position + right.Position) * 0.5f,
                (left.Uv + right.Uv) * 0.5f, left.Rgba);
            vertices.Add(middle.Id, middle);
            edges.Add(edge, middle.Id);
            return middle.Id;
        }
        var faces = new List<GeometryFace>();
        foreach (var face in mesh.Faces)
        {
            if (!selected.Contains(face.Id)) { faces.Add(face); continue; }
            var ab = Midpoint(face.A, face.B);
            var bc = Midpoint(face.B, face.C);
            var ca = Midpoint(face.C, face.A);
            faces.Add(face with { B = ab, C = ca });
            faces.Add(new(Guid.NewGuid(), ab, face.B, bc, face.Material));
            faces.Add(new(Guid.NewGuid(), ca, bc, face.C, face.Material));
            faces.Add(new(Guid.NewGuid(), ab, bc, ca, face.Material));
        }
        ReplaceMesh(mesh with { Vertices = vertices.Values.ToArray(), Faces = faces.ToArray() }, recalculate: true);
    }

    public void Extrude(Guid objectId, Guid faceId, float distance)
    {
        if (distance == 0 || !float.IsFinite(distance)) throw new ArgumentOutOfRangeException(nameof(distance));
        var mesh = Mesh(objectId);
        var face = mesh.Faces.Single(f => f.Id == faceId);
        var points = mesh.Vertices.ToDictionary(v => v.Id);
        var a = points[face.A];
        var b = points[face.B];
        var c = points[face.C];
        var offset = Vector3.Normalize(Vector3.Cross(b.Position - a.Position, c.Position - a.Position)) * distance;
        var original = new[] { a, b, c };
        var cap = original.Select(v => v with { Id = Guid.NewGuid(), Position = v.Position + offset }).ToArray();
        var faces = mesh.Faces.Select(f => f.Id == faceId ? face with { A = cap[0].Id, B = cap[1].Id, C = cap[2].Id } : f).ToList();
        for (int i = 0; i < 3; i++)
        {
            int j = (i + 1) % 3;
            var edgeA = original[i].Id;
            var edgeB = original[j].Id;
            if (mesh.Faces.Count(f => f.Vertices.Contains(edgeA) && f.Vertices.Contains(edgeB)) > 2)
                throw new InvalidDataException("Uma aresta da face tem mais de duas faces adjacentes.");
            faces.Add(new(Guid.NewGuid(), edgeA, edgeB, cap[j].Id, face.Material));
            faces.Add(new(Guid.NewGuid(), edgeA, cap[j].Id, cap[i].Id, face.Material));
        }
        ReplaceMesh(mesh with { Vertices = [.. mesh.Vertices, .. cap], Faces = faces.ToArray() }, recalculate: true);
    }

    public GeometryObject Object(Guid id) => Document.Objects.Single(o => o.Id == id);
    public GeometryMesh Mesh(Guid objectId) => Document.Meshes.Single(m => m.Id == Object(objectId).Mesh);

    public Matrix4x4 World(Guid objectId)
    {
        var obj = Object(objectId);
        Matrix4x4 world = obj.Local;
        while (obj.Parent is Guid parent)
        {
            obj = Object(parent);
            world *= obj.Local;
        }
        return world;
    }

    private void ReplaceMesh(GeometryMesh mesh, bool recalculate = false)
    {
        if (recalculate) mesh = GeometryShapes.Recalculate(mesh);
        Replace(Document with { Meshes = Document.Meshes.Select(m => m.Id == mesh.Id ? mesh : m).ToArray() });
    }
}
