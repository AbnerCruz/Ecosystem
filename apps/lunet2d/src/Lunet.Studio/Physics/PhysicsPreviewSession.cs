using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Lunet.Physics;

namespace Lunet.Studio.Physics;

public enum AuthoredShape { Box, Circle, Capsule, Segment, Polygon }

public sealed record PhysicsOverlay(string Body, string Fixture, bool Sensor, Vector2[] Outline);
public sealed record JointOverlay(string Id, Vector2 A, Vector2 B);

public sealed class PhysicsPreviewSession : IDisposable
{
    public const string Initial = """
        {
          "version": 1,
          "gravity": [0, -9.81],
          "bodies": [
            {"id": "chão", "type": "static", "position": [0, -2],
             "fixtures": [{"id": "base", "kind": "box", "width": 8, "height": 0.4}]},
            {"id": "corpo", "type": "dynamic", "position": [0, 2],
             "fixtures": [{"id": "forma", "kind": "circle", "radius": 0.45}]}
          ],
          "joints": []
        }
        """;

    private readonly PhysicsSource _source;
    private readonly PhysicsWorld _world;
    private readonly PhysicsAssembly _instance;
    private readonly (string Body, string Fixture, bool Sensor, Vector2[] Points)[] _outline;

    public PhysicsPreviewSession(string json)
    {
        _source = PhysicsBlueprint.Read(json);
        var blueprint = new PhysicsBlueprint(_source);
        _outline = _source.Bodies.SelectMany(body => body.Fixtures.Select(fixture =>
            (body.Id, fixture.Id, fixture.Sensor, Outline(fixture)))).ToArray();
        _world = new PhysicsWorld(blueprint.Gravity);
        try { _instance = blueprint.Instantiate(_world, Vector2.Zero); }
        catch { _world.Dispose(); throw; }
        SpatialShapes = blueprint.Spatial;
    }

    public static void Validate(string source) => _ = new PhysicsBlueprint(PhysicsBlueprint.Read(source));

    public string? Reference => _source.Reference;
    public IReadOnlyList<SpatialColliderData> SpatialShapes { get; }
    public IReadOnlyList<string> Bodies => _source.Bodies.Select(body => body.Id).ToArray();
    public int Steps { get; private set; }
    public int SensorEntries { get; private set; }
    public int Contacts { get; private set; }

    public void Step()
    {
        _world.Step(1f / 60f);
        Steps++;
        SensorEntries += _world.SensorBeginCount;
        Contacts += _world.ContactBeginCount;
    }

    public IEnumerable<PhysicsOverlay> Overlays()
    {
        foreach (var shape in _outline)
        {
            var body = _instance.Bodies[shape.Body];
            var transform = Matrix3x2.CreateRotation(body.Rotation) * Matrix3x2.CreateTranslation(body.Position);
            var points = shape.Points.Select(point => Vector2.Transform(point, transform)).ToArray();
            yield return new PhysicsOverlay(shape.Body, shape.Fixture, shape.Sensor, points);
        }
    }

    public IEnumerable<JointOverlay> Joints()
    {
        foreach (var joint in _source.Joints)
            yield return new JointOverlay(joint.Id, _instance.Bodies[joint.A].Position, _instance.Bodies[joint.B].Position);
    }

    public static string PlaceBody(string json, string bodyId, Vector2 position) => Edit(json, root =>
    {
        var body = FindBody(root, bodyId);
        body["position"] = new JsonArray(position.X, position.Y);
    });

    public static string AddBody(string json, string id, PhysicsBodyType type) => Edit(json, root =>
    {
        if (root["bodies"] is null) root["bodies"] = new JsonArray();
        root["bodies"]!.AsArray().Add(new JsonObject { ["id"] = id, ["type"] = type.ToString(), ["position"] = new JsonArray(0, 0) });
    });

    public static string AddShape(string json, string bodyId, string id, AuthoredShape shape, bool sensor) => Edit(json, root =>
    {
        var body = FindBody(root, bodyId);
        if (body["fixtures"] is null) body["fixtures"] = new JsonArray();
        var fixture = new JsonObject { ["id"] = id, ["kind"] = shape.ToString(), ["sensor"] = sensor };
        if (shape == AuthoredShape.Polygon)
            fixture["points"] = new JsonArray(new JsonArray(-0.5, -0.5), new JsonArray(0.5, -0.5), new JsonArray(0, 0.5));
        body["fixtures"]!.AsArray().Add(fixture);
    });

    /// <summary>A body as the Studio shows it: type, position and its shapes (read from the source, not the running world).</summary>
    public sealed record BodyInfo(string Id, string Type, Vector2 Position, IReadOnlyList<(string Id, string Kind, bool Sensor)> Fixtures);

    public static IReadOnlyList<BodyInfo> Describe(string json)
    {
        var root = JsonNode.Parse(json)?.AsObject();
        if (root?["bodies"] is not JsonArray bodies) return [];
        return bodies.OfType<JsonObject>().Select(body =>
        {
            var position = body["position"] is JsonArray p && p.Count == 2 ? new Vector2(p[0]!.GetValue<float>(), p[1]!.GetValue<float>()) : Vector2.Zero;
            var fixtures = body["fixtures"] is JsonArray f
                ? f.OfType<JsonObject>().Select(x => (x["id"]?.GetValue<string>() ?? "", x["kind"]?.GetValue<string>() ?? "", x["sensor"]?.GetValue<bool>() ?? false)).ToArray()
                : [];
            return new BodyInfo(body["id"]?.GetValue<string>() ?? "", body["type"]?.GetValue<string>() ?? "dynamic", position, fixtures);
        }).ToArray();
    }

    /// <summary>A free id like "corpo-3" (the Studio names new things; the person may rename them in the source).</summary>
    public static string FreeId(IEnumerable<string> taken, string stem)
    {
        var used = taken.ToHashSet(StringComparer.Ordinal);
        for (int n = 1; ; n++) if (!used.Contains($"{stem}-{n}")) return $"{stem}-{n}";
    }

    public static string SetBodyType(string json, string bodyId, PhysicsBodyType type) => Edit(json, root => FindBody(root, bodyId)["type"] = type.ToString());

    public static string RemoveBody(string json, string bodyId) => Edit(json, root =>
    {
        var bodies = root["bodies"]!.AsArray();
        bodies.Remove(FindBody(root, bodyId));
        // Joints that pointed at it go with it: a joint without its bodies is not a valid document.
        if (root["joints"] is JsonArray joints)
            foreach (var joint in joints.OfType<JsonObject>().Where(j => j["a"]?.GetValue<string>() == bodyId || j["b"]?.GetValue<string>() == bodyId).ToArray())
                joints.Remove(joint);
    });

    public static string RemoveShape(string json, string bodyId, string fixtureId) => Edit(json, root =>
    {
        var fixtures = FindBody(root, bodyId)["fixtures"]?.AsArray() ?? throw new ArgumentException("O corpo não tem formas.");
        var fixture = fixtures.OfType<JsonObject>().FirstOrDefault(f => f["id"]?.GetValue<string>() == fixtureId) ?? throw new ArgumentException("Forma inexistente.");
        fixtures.Remove(fixture);
    });

    public static string SetSensor(string json, string bodyId, string fixtureId, bool sensor) => Edit(json, root =>
    {
        var fixture = FindBody(root, bodyId)["fixtures"]?.AsArray().OfType<JsonObject>().FirstOrDefault(f => f["id"]?.GetValue<string>() == fixtureId)
            ?? throw new ArgumentException("Forma inexistente.");
        fixture["sensor"] = sensor;
    });

    private static JsonNode FindBody(JsonObject root, string id) =>
        root["bodies"]?.AsArray().FirstOrDefault(node => node?["id"]?.GetValue<string>() == id) ??
        throw new ArgumentException("Selecione um corpo existente.", nameof(id));

    private static string Edit(string json, Action<JsonObject> change)
    {
        var root = JsonNode.Parse(json)?.AsObject() ?? throw new InvalidDataException("Documento vazio.");
        change(root);
        string next = root.ToJsonString(new JsonSerializerOptions(JsonSerializerOptions.Default) { WriteIndented = true });
        _ = new PhysicsBlueprint(PhysicsBlueprint.Read(next));
        return next;
    }

    private static Vector2[] Outline(FixtureSource fixture)
    {
        Vector2[] points;
        switch (fixture.Kind)
        {
            case BlueprintShape.Box:
                float x = fixture.Width / 2, y = fixture.Height / 2;
                points = [new(-x, -y), new(x, -y), new(x, y), new(-x, y)];
                break;
            case BlueprintShape.Circle:
            case BlueprintShape.Capsule:
                points = new Vector2[32];
                for (int i = 0; i < points.Length; i++)
                {
                    float angle = MathF.Tau * i / points.Length;
                    float ny = MathF.Sin(angle);
                    float endpoint = fixture.Kind == BlueprintShape.Capsule ? MathF.CopySign(fixture.Height / 2, ny) : 0f;
                    points[i] = new Vector2(MathF.Cos(angle) * fixture.Radius, ny * fixture.Radius + endpoint);
                }
                break;
            case BlueprintShape.Segment:
                points = [PhysicsBlueprint.Vector(fixture.A), PhysicsBlueprint.Vector(fixture.B)];
                break;
            default:
                points = fixture.Points!.Select(PhysicsBlueprint.Vector).ToArray();
                break;
        }
        var offset = PhysicsBlueprint.Vector(fixture.Offset);
        for (int i = 0; i < points.Length; i++) points[i] += offset;
        return points;
    }

    public void Dispose()
    {
        _instance.Dispose();
        _world.Dispose();
    }
}
