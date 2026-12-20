using System.Runtime.InteropServices;
using PanguEngine.Graphics;

namespace PanguEngine.Client.Rendering.World;

[StructLayout(LayoutKind.Sequential)]
internal readonly struct WorldVertex(
    float x,
    float y,
    float z,
    float u,
    float v,
    float nx,
    float ny,
    float nz,
    uint light)
{
    public const uint SizeInBytes = 36;

    public static readonly VertexInputDescription VertexInput = new(
        [new VertexBufferLayoutDescription(0, SizeInBytes)],
        [
            new VertexAttributeDescription(0, 0, VertexAttributeFormat.Float32x3, 0),
            new VertexAttributeDescription(1, 0, VertexAttributeFormat.Float32x2, 12),
            new VertexAttributeDescription(2, 0, VertexAttributeFormat.Float32x3, 20),
            new VertexAttributeDescription(3, 0, VertexAttributeFormat.UInt32, 32)
        ]);

    public readonly float X = x;
    public readonly float Y = y;
    public readonly float Z = z;
    public readonly float U = u;
    public readonly float V = v;
    public readonly float NX = nx;
    public readonly float NY = ny;
    public readonly float NZ = nz;
    public readonly uint Light = light;
}