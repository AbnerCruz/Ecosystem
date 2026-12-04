using System.Numerics;
using Lunet.Physics;
using Lunet.Studio.Physics;

namespace Lunet.Tests;

public sealed class PhysicsStudioTests
{
    [Fact]
    public void PreviewStepsRealBox2DAndAuthoredFixturesSurviveReopening()
    {
        string edited = PhysicsPreviewSession.AddShape(PhysicsPreviewSession.Initial, "chão", "sensor", AuthoredShape.Box, true);
        edited = PhysicsPreviewSession.AddBody(edited, "apoio", PhysicsBodyType.Static);
        edited = PhysicsPreviewSession.PlaceBody(edited, "apoio", new Vector2(6, 2));
        edited = PhysicsPreviewSession.AddShape(edited, "apoio", "triângulo", AuthoredShape.Polygon, false);
        using var preview = new PhysicsPreviewSession(edited);
        Assert.Contains(preview.Overlays(), shape => shape.Body == "apoio" && shape.Outline.Length == 3);
        Assert.Contains(preview.Overlays(), shape => shape.Fixture == "sensor" && shape.Sensor);
        for (int i = 0; i < 120; i++) preview.Step();
        Assert.True(preview.Contacts > 0);
        Assert.True(preview.SensorEntries > 0);
        var falling = preview.Overlays().Single(shape => shape.Body == "corpo");
        Assert.InRange(falling.Outline.Min(p => p.Y), -1.86f, -1.73f);
    }

    [Fact]
    public void ConvexPolygonSupportsOffsetAndRejectsConcaveOrCrossedInput()
    {
        using var world = new PhysicsWorld(Vector2.Zero);
        var body = world.CreateBody(PhysicsBodyType.Static, Vector2.Zero);
        body.AddFixture(Collider2D.ConvexPolygon([new(0, 0), new(1, 0), new(0, 1)]).Translated(new(2, 0)));
        Assert.True(world.Raycast(new Vector2(2.25f, 3), -Vector2.UnitY, 5, out var hit));
        Assert.InRange(hit.Point.Y, 0.74f, 0.76f);
        Assert.False(world.Raycast(new Vector2(0.25f, 3), -Vector2.UnitY, 5, out _));
        Assert.Throws<ArgumentException>(() => Collider2D.ConvexPolygon([new(0, 0), new(2, 0), new(1, 0.5f), new(2, 2), new(0, 2)]));
        Assert.Throws<ArgumentException>(() => Collider2D.ConvexPolygon([new(0, 0), new(1, 1), new(1, 0), new(0, 1)]));
    }

    [Fact]
    public void BlueprintInstantiatesJointsAndKeepsSpatialShapesIndependent()
    {
        const string source = """
            {
              "version": 1, "gravity": [0,-5],
              "bodies": [{"id":"A"}, {"id":"B", "type":"dynamic", "position":[0,1]}],
              "joints": [{"id":"hinge", "kind":"revolute", "a":"A", "b":"B", "anchor":[0,0]}],
              "spatial": [{"id":"plane", "kind":"plane", "normal":[0,8,0]}]
            }
            """;
        var blueprint = new PhysicsBlueprint(PhysicsBlueprint.Read(source));
        using var world = new PhysicsWorld(blueprint.Gravity);
        using var first = blueprint.Instantiate(world, Vector2.Zero);
        using var second = blueprint.Instantiate(world, new Vector2(5, 0));
        Assert.Equal(new Vector2(5, 1), second.Bodies["B"].Position);
        Assert.True(first.Joints["hinge"].IsValid);
        Assert.Equal(Vector3.UnitY, Assert.Single(blueprint.Spatial).Normal);
        first.Dispose();
        Assert.Equal(2, world.BodyCount);
        Assert.False(first.Joints["hinge"].IsValid);
        Assert.True(second.Joints["hinge"].IsValid);
    }
}
