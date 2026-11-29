using System.Collections.ObjectModel;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Lunet.Physics;

/// <summary>Conjunto declarativo de corpos, fixtures e juntas, reutilizável em qualquer mundo 2D.</summary>
/// <example>
/// <code>
/// var blueprint = content.LoadPhysicsBlueprint("Physics/porta.physics.json");
/// using var world = new Lunet.Physics.PhysicsWorld(blueprint.Gravity);
/// using var assembly = blueprint.Instantiate(world, Vector2.Zero);
/// world.Step(1f / 60f);
/// </code>
/// </example>
public sealed class PhysicsBlueprint
{
    private readonly BodySource[] _bodies;
    private readonly JointSource[] _joints;

    internal PhysicsBlueprint(PhysicsSource source)
    {
        if (source.Version != 1 || source.Bodies is null || source.Joints is null || source.Spatial is null)
            throw new InvalidDataException("Versão, corpos ou juntas de física inválidos.");
        Gravity = Vector(source.Gravity);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var body in source.Bodies)
        {
            if (body is null || string.IsNullOrWhiteSpace(body.Id) || !ids.Add(body.Id) || !Enum.IsDefined(body.Type) ||
                !float.IsFinite(body.Angle) || body.Fixtures is null)
                throw new InvalidDataException("Corpo inválido ou repetido.");
            _ = Vector(body.Position);
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var fixture in body.Fixtures)
            {
                if (fixture is null || string.IsNullOrWhiteSpace(fixture.Id) || !names.Add(fixture.Id) ||
                    !(fixture.Density >= 0 && float.IsFinite(fixture.Density)) || !(fixture.Friction >= 0 && float.IsFinite(fixture.Friction)) ||
                    !(fixture.Restitution >= 0 && fixture.Restitution <= 1))
                    throw new InvalidDataException($"Fixture inválida no corpo {body.Id}.");
                try { _ = Shape(fixture); }
                catch (ArgumentException ex) { throw new InvalidDataException($"Forma inválida: {body.Id}/{fixture.Id}", ex); }
            }
        }
        var joints = new HashSet<string>(StringComparer.Ordinal);
        foreach (var joint in source.Joints)
        {
            if (joint is null || string.IsNullOrWhiteSpace(joint.Id) || !joints.Add(joint.Id) ||
                !Enum.IsDefined(joint.Kind) || !ids.Contains(joint.A) || !ids.Contains(joint.B) || joint.A == joint.B)
                throw new InvalidDataException("Junta inválida ou com corpos ausentes.");
            _ = Vector(joint.Anchor);
            if (joint.Kind == BlueprintJoint.Distance && !(joint.Length > 0 && float.IsFinite(joint.Length)))
                throw new InvalidDataException("Junta de distância exige comprimento positivo.");
            if (joint.Kind == BlueprintJoint.Prismatic && Vector(joint.Axis).LengthSquared() < 1e-12f)
                throw new InvalidDataException("Junta prismática exige um eixo não nulo.");
        }
        var shapeIds = new HashSet<string>(StringComparer.Ordinal);
        Spatial = Array.AsReadOnly(source.Spatial.Select(shape =>
        {
            if (shape is null || string.IsNullOrWhiteSpace(shape.Id) || !shapeIds.Add(shape.Id) || !Enum.IsDefined(shape.Kind))
                throw new InvalidDataException("Forma espacial inválida ou repetida.");
            Vector3 position = Vector3From(shape.Position), size = Vector3From(shape.Size), normal = Vector3From(shape.Normal);
            float normalLength = normal.LengthSquared();
            if ((shape.Kind == SpatialColliderKind.Box && !(size.X > 0 && size.Y > 0 && size.Z > 0)) ||
                (shape.Kind == SpatialColliderKind.Sphere && !(shape.Radius > 0 && float.IsFinite(shape.Radius))) ||
                (shape.Kind == SpatialColliderKind.Plane && !(normalLength > 0 && float.IsFinite(normalLength))))
                throw new InvalidDataException($"Dimensões inválidas da forma espacial {shape.Id}.");
            return new SpatialColliderData(shape.Id, shape.Kind, position, size, shape.Radius,
                shape.Kind == SpatialColliderKind.Plane ? Vector3.Normalize(normal) : normal);
        }).ToArray());
        _bodies = source.Bodies;
        _joints = source.Joints;
    }

    /// <summary>Gravidade sugerida para testar o conjunto. O mundo do jogo escolhe o valor.</summary>
    public Vector2 Gravity { get; }

    /// <summary>Formas espaciais declarativas para algoritmos do jogo. O mundo 2D não as simula.</summary>
    public IReadOnlyList<SpatialColliderData> Spatial { get; }

    /// <summary>Cria corpos e juntas no mundo escolhido, em ordem determinística.</summary>
    /// <param name="world">Mundo 2D fornecido pelo jogo.</param>
    /// <param name="origin">Deslocamento das posições e âncoras globais.</param>
    /// <returns>Instância com IDs de corpos, fixtures e juntas.</returns>
    public PhysicsAssembly Instantiate(PhysicsWorld world, Vector2 origin)
    {
        ArgumentNullException.ThrowIfNull(world);
        Collider2D.CheckFinite(origin, nameof(origin));
        var bodies = new Dictionary<string, RigidBody2D>(StringComparer.Ordinal);
        var fixtures = new Dictionary<(string, string), Fixture2D>();
        var joints = new Dictionary<string, Joint2D>(StringComparer.Ordinal);
        try
        {
            foreach (var body in _bodies)
            {
                Vector2 position = origin + Vector(body.Position);
                var instance = world.CreateBody(body.Type, position);
                bodies.Add(body.Id, instance);
                instance.SetTransform(position, body.Angle);
                foreach (var author in body.Fixtures)
                {
                    var part = instance.AddFixture(Shape(author), author.Density, author.Friction, author.Restitution, author.Sensor);
                    part.SetCollisionFilter(author.Category, author.Mask, author.Group);
                    fixtures.Add((body.Id, author.Id), part);
                }
            }
            foreach (var joint in _joints)
            {
                var a = bodies[joint.A];
                var b = bodies[joint.B];
                joints.Add(joint.Id, joint.Kind switch
                {
                    BlueprintJoint.Distance => world.CreateDistanceJoint(a, b, joint.Length),
                    BlueprintJoint.Revolute => world.CreateRevoluteJoint(a, b, origin + Vector(joint.Anchor)),
                    BlueprintJoint.Prismatic => world.CreatePrismaticJoint(a, b, origin + Vector(joint.Anchor), Vector(joint.Axis)),
                    _ => throw new InvalidOperationException("Junta desconhecida.")
                });
            }
            return new PhysicsAssembly(bodies, fixtures, joints);
        }
        catch
        {
            foreach (var body in bodies.Values.Reverse()) body.Destroy();
            throw;
        }
    }

    internal static Vector2 Vector(float[]? values) =>
        values is [var x, var y] && float.IsFinite(x) && float.IsFinite(y) ? new Vector2(x, y)
            : throw new InvalidDataException("Esperado vetor 2D de valores finitos.");

    private static Vector3 Vector3From(float[]? values) =>
        values is [var x, var y, var z] && float.IsFinite(x) && float.IsFinite(y) && float.IsFinite(z)
            ? new Vector3(x, y, z) : throw new InvalidDataException("Esperado vetor 3D de valores finitos.");

    internal static Collider2D Shape(FixtureSource fixture)
    {
        Collider2D collider = fixture.Kind switch
        {
            BlueprintShape.Box => Collider2D.Box(fixture.Width, fixture.Height),
            BlueprintShape.Circle => Collider2D.Circle(fixture.Radius),
            BlueprintShape.Capsule => Collider2D.Capsule(fixture.Radius, fixture.Height),
            BlueprintShape.Segment => Collider2D.Segment(Vector(fixture.A), Vector(fixture.B)),
            BlueprintShape.Polygon => Collider2D.ConvexPolygon((fixture.Points ?? []).Select(Vector).ToArray()),
            _ => throw new InvalidDataException("Forma desconhecida.")
        };
        return collider.Translated(Vector(fixture.Offset));
    }

    internal static PhysicsSource Read(string json)
    {
        try
        {
            return JsonSerializer.Deserialize(json, PhysicsJsonContext.Default.PhysicsSource) ?? throw new JsonException("Documento vazio.");
        }
        catch (JsonException ex) { throw new InvalidDataException("JSON de física inválido.", ex); }
    }
}

/// <summary>Corpos, fixtures e juntas instanciados por um recurso de física.</summary>
/// <example>
/// <code>
/// using var world = new Lunet.Physics.PhysicsWorld(Vector2.Zero);
/// using var loaded = content.LoadPhysicsBlueprint("Physics/porta.physics.json").Instantiate(world, Vector2.Zero);
/// loaded.Bodies["porta"].ApplyImpulse(new Vector2(1, 0));
/// </code>
/// </example>
public sealed class PhysicsAssembly : IDisposable
{
    private readonly RigidBody2D[] _owned;

    internal PhysicsAssembly(Dictionary<string, RigidBody2D> bodies, Dictionary<(string, string), Fixture2D> fixtures,
        Dictionary<string, Joint2D> joints)
    {
        Bodies = new ReadOnlyDictionary<string, RigidBody2D>(bodies);
        Fixtures = new ReadOnlyDictionary<(string, string), Fixture2D>(fixtures);
        Joints = new ReadOnlyDictionary<string, Joint2D>(joints);
        _owned = bodies.Values.ToArray();
    }

    /// <summary>Corpos pelo ID declarado no documento.</summary>
    public IReadOnlyDictionary<string, RigidBody2D> Bodies { get; }
    /// <summary>Fixtures pelo par (ID do corpo, ID da fixture).</summary>
    public IReadOnlyDictionary<(string Body, string Fixture), Fixture2D> Fixtures { get; }
    /// <summary>Juntas pelo ID declarado no documento.</summary>
    public IReadOnlyDictionary<string, Joint2D> Joints { get; }

    /// <summary>Remove os corpos ainda pertencentes ao mundo, liberando também suas juntas e fixtures.</summary>
    public void Dispose()
    {
        for (int i = _owned.Length - 1; i >= 0; i--)
        {
            var body = _owned[i];
            if (body.IsValid) body.Destroy();
        }
    }
}

/// <summary>Forma espacial descritiva para código que realiza suas próprias consultas.</summary>
public enum SpatialColliderKind
{
    /// <summary>Caixa alinhada aos eixos locais.</summary>
    Box,
    /// <summary>Esfera centrada na posição.</summary>
    Sphere,
    /// <summary>Plano que passa pela posição e usa uma normal unitária.</summary>
    Plane
}

/// <summary>Definição de uma forma espacial sem estado de simulação.</summary>
/// <example>
/// <code>
/// var blueprint = content.LoadPhysicsBlueprint("Physics/volumes.physics.json");
/// foreach (var shape in blueprint.Spatial) log.Info($"{shape.Id}: {shape.Kind}");
/// </code>
/// </example>
public sealed class SpatialColliderData
{
    internal SpatialColliderData(string id, SpatialColliderKind kind, Vector3 position, Vector3 size, float radius, Vector3 normal)
        => (Id, Kind, Position, Size, Radius, Normal) = (id, kind, position, size, radius, normal);
    /// <summary>ID da forma.</summary>
    public string Id { get; }
    /// <summary>Geometria descrita pelo recurso.</summary>
    public SpatialColliderKind Kind { get; }
    /// <summary>Centro da caixa ou esfera, ou ponto no plano.</summary>
    public Vector3 Position { get; }
    /// <summary>Dimensões completas da caixa.</summary>
    public Vector3 Size { get; }
    /// <summary>Raio para esferas.</summary>
    public float Radius { get; }
    /// <summary>Vetor normal para planos.</summary>
    public Vector3 Normal { get; }
}

internal enum BlueprintShape { Box, Circle, Capsule, Segment, Polygon }
internal enum BlueprintJoint { Distance, Revolute, Prismatic }
internal sealed class PhysicsSource
{
    public int Version { get; set; }
    public float[] Gravity { get; set; } = [0, -9.81f];
    public string? Reference { get; set; }
    public BodySource[] Bodies { get; set; } = [];
    public JointSource[] Joints { get; set; } = [];
    public SpatialSource[] Spatial { get; set; } = [];
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}
internal sealed class SpatialSource
{
    public string Id { get; set; } = "";
    public SpatialColliderKind Kind { get; set; }
    public float[] Position { get; set; } = [0, 0, 0];
    public float[] Size { get; set; } = [1, 1, 1];
    public float Radius { get; set; } = 0.5f;
    public float[] Normal { get; set; } = [0, 1, 0];
}
internal sealed class BodySource
{
    public string Id { get; set; } = "";
    public PhysicsBodyType Type { get; set; }
    public float[] Position { get; set; } = [0, 0];
    public float Angle { get; set; }
    public FixtureSource[] Fixtures { get; set; } = [];
}
internal sealed class FixtureSource
{
    public string Id { get; set; } = "";
    public BlueprintShape Kind { get; set; }
    public float[] Offset { get; set; } = [0, 0];
    public float Width { get; set; } = 1;
    public float Height { get; set; } = 1;
    public float Radius { get; set; } = 0.5f;
    public float[] A { get; set; } = [-0.5f, 0];
    public float[] B { get; set; } = [0.5f, 0];
    public float[][]? Points { get; set; }
    public float Density { get; set; } = 1;
    public float Friction { get; set; } = 0.4f;
    public float Restitution { get; set; }
    public bool Sensor { get; set; }
    public ulong Category { get; set; } = 1;
    public ulong Mask { get; set; } = ulong.MaxValue;
    public int Group { get; set; }
}
internal sealed class JointSource
{
    public string Id { get; set; } = "";
    public BlueprintJoint Kind { get; set; }
    public string A { get; set; } = "";
    public string B { get; set; } = "";
    public float Length { get; set; } = 1;
    public float[] Anchor { get; set; } = [0, 0];
    public float[] Axis { get; set; } = [1, 0];
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true)]
[JsonSerializable(typeof(PhysicsSource))]
internal partial class PhysicsJsonContext : JsonSerializerContext;
