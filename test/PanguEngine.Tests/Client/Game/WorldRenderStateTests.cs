using PanguEngine.Client.Game;
using PanguEngine.World.Entities;
using Silk.NET.Maths;

namespace PanguEngine.Tests.Client.Game;

public sealed class WorldRenderStateTests
{
    [Theory]
    [InlineData(1920u, 1080u, 70d, 4d)]
    [InlineData(801u, 1201u, 45d, 17d)]
    public void ScreenProjectionRecoversViewPositionAndUnitRadius(
        uint width, uint height, double fieldOfView, double distance)
    {
        var camera = new Camera(default, 35, -18)
        {
            AspectRatio = (double)width / height,
            FieldOfView = fieldOfView,
            NearPlane = 0.25,
            FarPlane = 256
        };
        var state = camera.CreateWorldRenderState();
        var screen = state.GetScreenProjection(width, height);
        var forward = camera.Forward;
        var right = EntityPoseMath.GetRight(forward);
        var up = Vector3D.Cross(right, forward);
        var position = forward * distance + right * 0.4 - up * 0.25;
        var point = new Vector4D<float>((Vector3D<float>)position, 1);
        var view = point * state.View;
        var clip = point * state.ViewProjection;
        var neighbor = new Vector4D<float>((Vector3D<float>)(position + right), 1) * state.ViewProjection;

        var depth = screen.W / (clip.Z / clip.W + screen.Z);
        var radius = (neighbor.X / neighbor.W - clip.X / clip.W) * width * 0.5f;

        Assert.InRange(MathF.Abs(view.Z + depth), 0, 0.002f);
        Assert.InRange(MathF.Abs(view.X - clip.X / clip.W * width * 0.5f * depth / screen.X), 0, 0.0001f);
        Assert.InRange(MathF.Abs(view.Y - clip.Y / clip.W * height * 0.5f * depth / screen.Y), 0, 0.0001f);
        Assert.InRange(MathF.Abs(radius - screen.X / depth), 0, 0.01f);
    }

    [Fact]
    public void ConvertsToTranslatedWorldPositionBeforeConvertingToFloat()
    {
        var worldOrigin = new Vector3D<double>(
            1_000_000_000_000.25,
            -1_000_000_000_000.5,
            1_000_000_000_001.75);
        var camera = new Camera(new Vector3D<double>(
            1_000_000_000_000,
            -1_000_000_000_000,
            1_000_000_000_000), -90, 0);
        var renderState = camera.CreateWorldRenderState();

        var translatedWorldPosition = renderState.ToTranslatedWorldPosition(worldOrigin);

        Assert.Equal(0.25f, translatedWorldPosition.X);
        Assert.Equal(-0.5f, translatedWorldPosition.Y);
        Assert.Equal(1.75f, translatedWorldPosition.Z);
        Assert.Equal(0f, translatedWorldPosition.W);
    }
}
