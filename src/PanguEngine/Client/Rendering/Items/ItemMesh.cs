using PanguEngine.Client.Rendering.World;
using PanguEngine.Client.Resources.Models;
using Silk.NET.Maths;

namespace PanguEngine.Client.Rendering.Items;

internal sealed class ItemMesh : IBlockMeshWriter
{
    internal List<ChunkVertex> Vertices { get; } = [];
    internal List<uint> Indices { get; } = [];
    public uint VertexCount => (uint)Vertices.Count;

    internal static ItemMesh Create(BakedBlockModel model)
    {
        var mesh = new ItemMesh();
        model.Emit(default, default, mesh);
        if (mesh.Vertices.Count == 0)
            return mesh;

        var minX = float.PositiveInfinity;
        var minY = float.PositiveInfinity;
        var minZ = float.PositiveInfinity;
        var maxX = float.NegativeInfinity;
        var maxY = float.NegativeInfinity;
        var maxZ = float.NegativeInfinity;
        foreach (var vertex in mesh.Vertices)
        {
            minX = MathF.Min(minX, vertex.X);
            minY = MathF.Min(minY, vertex.Y);
            minZ = MathF.Min(minZ, vertex.Z);
            maxX = MathF.Max(maxX, vertex.X);
            maxY = MathF.Max(maxY, vertex.Y);
            maxZ = MathF.Max(maxZ, vertex.Z);
        }

        var span = MathF.Max(maxX - minX, maxY - minY);
        var depth = MathF.Max(maxZ - minZ, 1);
        for (var index = 0; index < mesh.Vertices.Count; index++)
        {
            var vertex = mesh.Vertices[index];
            mesh.Vertices[index] = new ChunkVertex(
                (vertex.X - (minX + maxX) / 2) * 1.8f / span,
                (vertex.Y - (minY + maxY) / 2) * 1.8f / span,
                0.05f + (maxZ - vertex.Z) * 0.9f / depth,
                vertex.U, vertex.V, vertex.NX, vertex.NY, vertex.NZ);
        }

        return mesh;
    }

    public void WriteVertex(Vector3D<float> position, Vector2D<float> texCoord, Vector3D<float> normal)
    {
        const float diagonal = 0.70710678f;
        const float elevation = 0.8660254f;
        Vertices.Add(new ChunkVertex(
            (position.X - position.Z) * diagonal,
            (position.X + position.Z) * diagonal * 0.5f - position.Y * elevation,
            (position.X + position.Z) * diagonal * elevation + position.Y * 0.5f,
            texCoord.X, texCoord.Y, normal.X, normal.Y, normal.Z));
    }

    public void WriteIndex(uint index) => Indices.Add(index);
}