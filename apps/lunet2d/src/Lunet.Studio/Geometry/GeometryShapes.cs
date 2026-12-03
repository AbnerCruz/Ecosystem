using System.Numerics;
using Lunet.Graphics;

namespace Lunet.Studio.Geometry;

internal static class GeometryShapes
{
    public static GeometryMesh Make(GeometryShape shape, Vector3 size, int segments)
    {
        var vertices = new List<GeometryVertex>();
        var faces = new List<GeometryFace>();
        Vector3 half = size * 0.5f;

        int Vertex(Vector3 position, Vector2 uv)
        {
            vertices.Add(new GeometryVertex(Guid.NewGuid(), position * half, uv, Color.White.PackedRgba));
            return vertices.Count - 1;
        }
        void Triangle(int a, int b, int c) => faces.Add(new GeometryFace(Guid.NewGuid(), vertices[a].Id, vertices[b].Id, vertices[c].Id));
        void Outward(int a, int b, int c)
        {
            var p = vertices[a].Position;
            var q = vertices[b].Position;
            var r = vertices[c].Position;
            if (Vector3.Dot(Vector3.Cross(q - p, r - p), p + q + r) < 0) (b, c) = (c, b);
            Triangle(a, b, c);
        }
        void Quad(Vector3 origin, Vector3 right, Vector3 up)
        {
            int a = Vertex(origin - right - up, new Vector2(0, 1));
            int b = Vertex(origin + right - up, new Vector2(1, 1));
            int c = Vertex(origin + right + up, new Vector2(1, 0));
            int d = Vertex(origin - right + up, Vector2.Zero);
            Triangle(a, b, c);
            Triangle(a, c, d);
        }
        void Cap(float z, bool reverse)
        {
            int center = Vertex(new Vector3(0, 0, z), new Vector2(0.5f));
            int ring = vertices.Count;
            for (int i = 0; i < segments; i++)
            {
                float angle = MathF.Tau * i / segments;
                var p = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
                Vertex(new Vector3(p, z), new Vector2(p.X + 1, 1 - p.Y) * 0.5f);
            }
            for (int i = 0; i < segments; i++)
            {
                int a = ring + i, b = ring + (i + 1) % segments;
                Triangle(center, reverse ? b : a, reverse ? a : b);
            }
        }

        switch (shape)
        {
            case GeometryShape.Plane:
                Quad(Vector3.Zero, Vector3.UnitX, Vector3.UnitY);
                break;
            case GeometryShape.Box:
                Quad(Vector3.UnitZ, Vector3.UnitX, Vector3.UnitY);
                Quad(-Vector3.UnitZ, -Vector3.UnitX, Vector3.UnitY);
                Quad(Vector3.UnitX, -Vector3.UnitZ, Vector3.UnitY);
                Quad(-Vector3.UnitX, Vector3.UnitZ, Vector3.UnitY);
                Quad(Vector3.UnitY, Vector3.UnitX, -Vector3.UnitZ);
                Quad(-Vector3.UnitY, Vector3.UnitX, Vector3.UnitZ);
                break;
            case GeometryShape.Disk:
                Cap(0, false);
                break;
            case GeometryShape.Cylinder:
                Cap(1, false);
                Cap(-1, true);
                int start = vertices.Count;
                for (int i = 0; i <= segments; i++)
                {
                    float u = i / (float)segments;
                    float angle = i == segments ? 0 : MathF.Tau * u;
                    var p = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
                    Vertex(new Vector3(p, -1), new Vector2(u, 1));
                    Vertex(new Vector3(p, 1), new Vector2(u, 0));
                }
                for (int i = 0; i < segments; i++)
                {
                    int a = start + i * 2, b = a + 1, c = a + 2, d = a + 3;
                    Outward(a, c, b);
                    Outward(b, c, d);
                }
                break;
            case GeometryShape.Sphere:
                int rows = Math.Max(2, segments / 2);
                int top = Vertex(Vector3.UnitZ, new Vector2(0.5f, 0));
                for (int row = 1; row < rows; row++)
                {
                    float pitch = MathF.PI * row / rows;
                    for (int i = 0; i <= segments; i++)
                    {
                        float yaw = i == segments ? 0 : MathF.Tau * i / segments;
                        float radius = MathF.Sin(pitch);
                        Vertex(new Vector3(MathF.Cos(yaw) * radius, MathF.Sin(yaw) * radius, MathF.Cos(pitch)),
                            new Vector2(i / (float)segments, row / (float)rows));
                    }
                }
                int bottom = Vertex(-Vector3.UnitZ, new Vector2(0.5f, 1));
                for (int i = 0; i < segments; i++)
                {
                    Outward(top, 1 + i, 2 + i);
                    int last = 1 + (rows - 2) * (segments + 1) + i;
                    Outward(last, last + 1, bottom);
                    for (int row = 0; row < rows - 2; row++)
                    {
                        int a = 1 + row * (segments + 1) + i, b = a + segments + 1;
                        Outward(a, b, a + 1);
                        Outward(b, b + 1, a + 1);
                    }
                }
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(shape));
        }

        return Recalculate(new GeometryMesh(Guid.NewGuid(), vertices.ToArray(), faces.ToArray()));
    }

    public static GeometryMesh Recalculate(GeometryMesh mesh)
    {
        var positions = mesh.Vertices.ToDictionary(v => v.Id, v => v.Position);
        var normals = new Dictionary<Guid, Vector3>();
        foreach (var face in mesh.Faces)
        {
            if (!positions.TryGetValue(face.A, out var a) || !positions.TryGetValue(face.B, out var b) ||
                !positions.TryGetValue(face.C, out var c)) continue;
            var normal = Vector3.Cross(b - a, c - a);
            foreach (var corner in face.Vertices)
                normals[corner] = normals.GetValueOrDefault(corner) + normal;
        }
        return mesh with { Vertices = mesh.Vertices.Select(v =>
        {
            var normal = normals.GetValueOrDefault(v.Id);
            return v with { Normal = normal == Vector3.Zero ? null : Vector3.Normalize(normal) };
        }).ToArray() };
    }
}
