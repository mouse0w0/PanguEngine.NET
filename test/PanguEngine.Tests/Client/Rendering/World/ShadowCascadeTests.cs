using PanguEngine.Client.Game;
using PanguEngine.Client.Rendering.World;
using PanguEngine.World.Entities;
using Silk.NET.Maths;

namespace PanguEngine.Tests.Client.Rendering.World;

public sealed class ShadowCascadeTests
{
    private static readonly Vector3D<double> Sun = Vector3D.Normalize(new Vector3D<double>(1, 2, 1));

    private readonly Vector2D<double>[] _offsets = new Vector2D<double>[ShadowCascade.Count];
    private Vector3D<double>? _previousPosition;

    [Fact]
    public void SlicesCoverViewCornersIncludingBothSidesOfEachTransition()
    {
        var camera = new Camera(new Vector3D<double>(-45, 20, 32), 33, -25)
        {
            AspectRatio = 2.4, NearPlane = 0.5, FarPlane = 500
        };
        var cascades = new ShadowCascade[ShadowCascade.Count];
        ShadowCascade.Calculate(camera, Sun, 70, ref _previousPosition, _offsets, cascades);

        var forward = camera.Forward;
        var right = EntityPoseMath.GetRight(forward);
        var up = Vector3D.Cross(right, forward);
        var projection = camera.CreateProjectionMatrix();
        var start = camera.NearPlane;
        foreach (var cascade in cascades)
        {
            Assert.True(start < cascade.BlendStart && cascade.BlendStart < cascade.EndDepth);
            foreach (var depth in new[] { start, cascade.EndDepth })
                for (var x = -1; x <= 1; x += 2)
                for (var y = -1; y <= 1; y += 2)
                {
                    var corner = (forward + right * (x / projection.M11) + up * (y / projection.M22)) * depth;
                    var clip = new Vector4D<float>((Vector3D<float>)corner, 1) * cascade.ViewProjection;
                    Assert.InRange(clip.X, -1f, 1f);
                    Assert.InRange(clip.Y, -1f, 1f);
                    Assert.InRange(clip.Z, 0f, 1f);
                }

            start = cascade.BlendStart;
        }

        Assert.Equal((float)camera.FarPlane, cascades[^1].EndDepth);
    }

    [Theory]
    [InlineData(10, 0)]
    [InlineData(18, 10)]
    public void UpstreamCasterSharesTheReceiversTexelAndWinsTheDepthTest(int hour, int minute)
    {
        var camera = new Camera(default, -90, 0);
        var cascades = new ShadowCascade[ShadowCascade.Count];
        var light = Daylight.Calculate(new TimeOnly(hour, minute)).LightDirection;
        ShadowCascade.Calculate(camera, light, 100, ref _previousPosition, _offsets, cascades);
        var receiver = new Vector3D<float>(0, -2, -8);
        var caster = receiver + (Vector3D<float>)(light * 64);
        var receiverClip = new Vector4D<float>(receiver, 1) * cascades[0].ViewProjection;
        var casterClip = new Vector4D<float>(caster, 1) * cascades[0].ViewProjection;

        Assert.InRange(MathF.Abs(casterClip.X - receiverClip.X), 0f, 0.00001f);
        Assert.InRange(MathF.Abs(casterClip.Y - receiverClip.Y), 0f, 0.00001f);
        Assert.True(0 <= casterClip.Z && casterClip.Z < receiverClip.Z && receiverClip.Z <= 1);
    }

    [Fact]
    public void DistantWorldPointKeepsItsTexelPhaseThroughMovementAndRotation()
    {
        var camera = new Camera(new Vector3D<double>(1_000_000_000, 12, -1_000_000_000), -90, -10);
        var point = camera.Position + camera.Forward * 6;
        var cascades = new ShadowCascade[ShadowCascade.Count];
        ShadowCascade.Calculate(camera, Sun, 80, ref _previousPosition, _offsets, cascades);
        var initial = Project(point);
        var scale = cascades[0].TexelSize;

        camera.Position += new Vector3D<double>(0.003, 0.002, 0);
        ShadowCascade.Calculate(camera, Sun, 80, ref _previousPosition, _offsets, cascades);
        AssertWholeTexelShift(Project(point) - initial, 0);

        camera.Yaw += 25;
        camera.Pitch -= 12;
        ShadowCascade.Calculate(camera, Sun, 80, ref _previousPosition, _offsets, cascades);
        Assert.Equal(scale, cascades[0].TexelSize);
        AssertWholeTexelShift(Project(point) - initial, 0);

        Vector4D<float> Project(Vector3D<double> position) =>
            new Vector4D<float>((Vector3D<float>)(position - camera.Position), 1) * cascades[0].ViewProjection;
    }

    [Theory]
    [InlineData(0d)]
    [InlineData(1_000_000_000d)]
    public void MovingSunKeepsTheGridAnchoredAtTheStationaryCamera(double origin)
    {
        var camera = new Camera(new(origin, 18, 11 - origin), -90, -10) { AspectRatio = 16d / 9 };
        var before = new ShadowCascade[ShadowCascade.Count];
        var after = new ShadowCascade[ShadowCascade.Count];
        var noon = Daylight.Calculate(new TimeOnly(12, 0));
        var next = Daylight.Calculate(new TimeOnly(12, 0, 1));
        ShadowCascade.Calculate(camera, noon.LightDirection, 80, ref _previousPosition, _offsets, after);
        camera.Position += new Vector3D<double>(128.25, 0, -64.125);
        ShadowCascade.Calculate(camera, noon.LightDirection, 80, ref _previousPosition, _offsets, before);
        ShadowCascade.Calculate(camera, next.LightDirection, 80, ref _previousPosition, _offsets, after);

        var eye = new Vector4D<float>(0, 0, 0, 1);
        for (var index = 0; index < ShadowCascade.Count; index++)
            AssertWholeTexelShift(eye * after[index].ViewProjection - eye * before[index].ViewProjection, index);

        var local = new Vector4D<float>(3, -2, -3, 0);
        var shift = (local * after[0].ViewProjection - local * before[0].ViewProjection)
                    * (ShadowCascade.Resolution(0) * 0.5f);
        Assert.InRange(MathF.Abs(shift.X), 0.001f, 0.025f);
        Assert.InRange(MathF.Abs(shift.Y), 0f, 0.001f);
    }

    private static void AssertWholeTexelShift(Vector4D<float> delta, int index)
    {
        var texels = delta * (ShadowCascade.Resolution(index) * 0.5f);
        Assert.InRange(MathF.Abs(texels.X - MathF.Round(texels.X)), 0, 0.001f);
        Assert.InRange(MathF.Abs(texels.Y - MathF.Round(texels.Y)), 0, 0.001f);
    }
}