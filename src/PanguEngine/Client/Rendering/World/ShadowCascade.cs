using System.Runtime.InteropServices;
using PanguEngine.Client.Game;
using Silk.NET.Maths;

namespace PanguEngine.Client.Rendering.World;

[StructLayout(LayoutKind.Sequential)]
internal readonly struct ShadowCascade(
    Matrix4X4<float> viewProjection,
    float endDepth,
    float blendStart,
    float texelSize,
    float depthPerTexel)
{
    internal const int Count = 4;
    private const uint BorderTexels = 3;

    internal readonly Matrix4X4<float> ViewProjection = viewProjection;
    internal readonly float EndDepth = endDepth;
    internal readonly float BlendStart = blendStart;
    internal readonly float TexelSize = texelSize;
    internal readonly float DepthPerTexel = depthPerTexel;

    internal static uint Resolution(int index) => index < 2 ? 2048u : 1024u;

    internal static void Calculate(Camera camera, Vector3D<double> lightDirection, double casterMax,
        Span<ShadowCascade> cascades)
    {
        ReadOnlySpan<double> splits = [0.016, 0.08, 0.256, 1];
        var view = Matrix4X4.CreateLookAt(Vector3D<double>.Zero, -lightDirection, Vector3D<double>.UnitY);
        var origin = new Vector4D<double>(camera.Position, 1) * view;
        var forward = new Vector4D<double>(camera.Forward, 0) * view;
        var slope = Math.Tan(double.DegreesToRadians(camera.FieldOfView) * 0.5);
        var start = camera.NearPlane;
        var previousEnd = start;
        for (var index = 0; index < Count; index++)
        {
            var end = camera.NearPlane + (camera.FarPlane - camera.NearPlane) * splits[index];
            var blendStart = end - (end - previousEnd) * 0.1;
            var halfDepth = (end - start) * 0.5;
            var center = forward * (start + halfDepth);
            var halfHeight = end * slope;
            var halfWidth = halfHeight * camera.AspectRatio;
            var radius = Math.Sqrt(halfWidth * halfWidth + halfHeight * halfHeight + halfDepth * halfDepth);

            var resolution = Resolution(index);
            var texelSize = 2 * radius / (resolution - 2 * BorderTexels);
            var size = texelSize * resolution;
            view.M41 = origin.X - Math.Round((origin.X + center.X) / texelSize) * texelSize;
            view.M42 = origin.Y - Math.Round((origin.Y + center.Y) / texelSize) * texelSize;
            view.M43 = -Math.Max(casterMax, center.Z + radius) - texelSize;
            var depth = -view.M43 - center.Z + radius + texelSize;
            var projection = Matrix4X4.CreateOrthographic(size, size, 0d, depth);
            projection.M22 = -projection.M22;
            cascades[index] = new ShadowCascade((Matrix4X4<float>)(view * projection),
                (float)end, (float)blendStart, (float)texelSize, (float)(texelSize / depth));
            start = blendStart;
            previousEnd = end;
        }
    }
}