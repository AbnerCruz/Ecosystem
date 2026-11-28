using System.Numerics;
using Lunet.Graphics;
using Xunit;

namespace Lunet.Tests;

public sealed class Camera3DTests
{
    private static readonly Viewport Viewport = new(47, 19, 800, 400);
    private static readonly Matrix4x4 View = Matrix4x4.CreateLookAt(new(3, 5, 10), Vector3.Zero, Vector3.UnitY);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RoundTripUsesTheOffsetViewportAndWebGpuDepth(bool perspective)
    {
        Matrix4x4 projection = perspective
            ? Matrix4x4.CreatePerspectiveFieldOfView(1, 2, 0.25f, 100)
            : Matrix4x4.CreateOrthographic(12, 6, 0.25f, 100);
        var camera = new Camera3D(View, projection);
        Vector3 point = new(-1.3f, 0.5f, 1.2f);

        Vector3 screen = camera.Project(point, Viewport);
        Assert.InRange(screen.X, Viewport.X, Viewport.X + Viewport.Width);
        Assert.InRange(screen.Y, Viewport.Y, Viewport.Y + Viewport.Height);
        Assert.InRange(screen.Z, 0, 1);
        Assert.InRange(Vector3.Distance(camera.Unproject(screen, Viewport), point), 0, 0.001f);

        Vector3 center = camera.Project(Vector3.Zero, Viewport);
        Assert.InRange(MathF.Abs(center.X - 447), 0, 0.001f);
        Assert.InRange(MathF.Abs(center.Y - 219), 0, 0.001f);
    }

    [Fact]
    public void PerspectivePickingStartsOnTheNearPlaneAndPointsThroughTheCameraTarget()
    {
        var camera = new Camera3D(View, Matrix4x4.CreatePerspectiveFieldOfView(1, 2, 0.25f, 100));
        Ray3D ray = camera.PickingRay(new(447, 219), Viewport);
        Assert.InRange(Vector3.Distance(ray.Direction, Vector3.Normalize(new Vector3(-3, -5, -10))), 0, 0.001f);
        Assert.InRange(MathF.Abs(camera.Project(ray.Origin, Viewport).Z), 0, 0.001f);
    }

    [Fact]
    public void OrthographicPickingRaysAreParallelAndRespectScreenY()
    {
        var camera = new Camera3D(Matrix4x4.Identity, Matrix4x4.CreateOrthographic(12, 6, 1, 101));
        Ray3D top = camera.PickingRay(new(447, 19), Viewport);
        Ray3D bottom = camera.PickingRay(new(447, 419), Viewport);
        Assert.Equal(-Vector3.UnitZ, top.Direction);
        Assert.Equal(top.Direction, bottom.Direction);
        Assert.Equal(3, top.Origin.Y);
        Assert.Equal(-3, bottom.Origin.Y);
        Assert.InRange(MathF.Abs(camera.Project(new(0, 0, -101), Viewport).Z - 1), 0, 0.001f);
    }

    [Fact]
    public void SingularMatricesAndEmptyViewportsFailExplicitly()
    {
        Assert.Throws<ArgumentException>(() => new Camera3D(default, Matrix4x4.Identity));
        var camera = new Camera3D(View, Matrix4x4.Identity);
        Assert.Throws<ArgumentOutOfRangeException>(() => camera.Project(Vector3.Zero, default));
    }
}
