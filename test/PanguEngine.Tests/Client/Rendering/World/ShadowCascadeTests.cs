using PanguEngine.Client.Game;
using PanguEngine.Client.Rendering.World;
using PanguEngine.World.Entities;
using Silk.NET.Maths;

namespace PanguEngine.Tests.Client.Rendering.World;

public sealed class ShadowCascadeTests
{
    private static readonly Vector3D<double> Sun = Vector3D.Normalize(new Vector3D<double>(1, 2, 1));

    [Fact]
    public void SlicesCoverViewCornersIncludingBothSidesOfEachTransition()
    {
        var camera = new Camera(new Vector3D<double>(-45, 20, 32), 33, -25)
        {
            AspectRatio = 2.4, NearPlane = 0.5, FarPlane = 500
        };
        var cascades = new ShadowCascade[ShadowCascade.Count];
        ShadowCascade.Calculate(camera, Sun, 70, cascades);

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

    [Fact]
    public void UpstreamCasterSharesTheReceiversTexelAndWinsTheDepthTest()
    {
        var camera = new Camera(default, -90, 0);
        var cascades = new ShadowCascade[ShadowCascade.Count];
        ShadowCascade.Calculate(camera, Sun, 100, cascades);
        var receiver = new Vector3D<float>(0, -2, -8);
        var caster = receiver + new Vector3D<float>(32, 64, 32);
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
        ShadowCascade.Calculate(camera, Sun, 80, cascades);
        var initial = Project(point);
        var scale = cascades[0].TexelSize;

        camera.Position += new Vector3D<double>(0.003, 0.002, 0);
        ShadowCascade.Calculate(camera, Sun, 80, cascades);
        AssertWholeTexelShift(Project(point) - initial);

        camera.Yaw += 25;
        camera.Pitch -= 12;
        ShadowCascade.Calculate(camera, Sun, 80, cascades);
        Assert.Equal(scale, cascades[0].TexelSize);
        AssertWholeTexelShift(Project(point) - initial);

        Vector4D<float> Project(Vector3D<double> position) =>
            new Vector4D<float>((Vector3D<float>)(position - camera.Position), 1) * cascades[0].ViewProjection;

        static void AssertWholeTexelShift(Vector4D<float> delta)
        {
            var texels = delta * (ShadowCascade.Resolution(0) * 0.5f);
            Assert.InRange(MathF.Abs(texels.X - MathF.Round(texels.X)), 0, 0.001f);
            Assert.InRange(MathF.Abs(texels.Y - MathF.Round(texels.Y)), 0, 0.001f);
        }
    }
}