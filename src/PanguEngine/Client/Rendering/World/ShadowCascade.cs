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

    /// <summary>Writes the current cascades and advances the projection history shared by all frame slots.</summary>
    internal static void Calculate(Camera camera, Vector3D<double> lightDirection, double casterMax,
        ref Vector3D<double>? previousPosition, Span<Vector2D<double>> offsets, Span<ShadowCascade> cascades)
    {
        ReadOnlySpan<double> splits = [0.016, 0.08, 0.256, 1];
        var view = Matrix4X4.CreateLookAt(Vector3D<double>.Zero, -lightDirection, Daylight.OrbitNormal);
        var displacement = camera.Position - (previousPosition ?? camera.Position);
        previousPosition = camera.Position;
        var movement = new Vector4D<double>(displacement, 0) * view;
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
            ref var offset = ref offsets[index];
            offset = new((offset.X + movement.X) % texelSize, (offset.Y + movement.Y) % texelSize);
            view.M41 = offset.X - Math.Round((offset.X + center.X) / texelSize) * texelSize;
            view.M42 = offset.Y - Math.Round((offset.Y + center.Y) / texelSize) * texelSize;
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