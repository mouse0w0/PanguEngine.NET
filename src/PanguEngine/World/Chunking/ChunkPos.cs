using PanguEngine.Serialization;
using Silk.NET.Maths;

namespace PanguEngine.World.Chunking;

/// <summary>
/// Identifies a chunk position in chunk space.
/// </summary>
/// <param name="X">The chunk X coordinate.</param>
/// <param name="Y">The chunk Y coordinate.</param>
/// <param name="Z">The chunk Z coordinate.</param>
public readonly record struct ChunkPos(int X, int Y, int Z)
{
    /// <summary>Encodes a chunk position in chunk space.</summary>
    public static Codec<ChunkPos> Codec { get; } = Codecs.Record<ChunkPos>()
        .RequiredField("x", Codecs.Int32, static position => position.X)
        .RequiredField("y", Codecs.Int32, static position => position.Y)
        .RequiredField("z", Codecs.Int32, static position => position.Z)
        .Build(static (x, y, z) => new ChunkPos(x, y, z));

    internal double CenterDistanceSquared(Vector3D<double> point)
    {
        var x = (X + 0.5) * Chunk.SizeX - point.X;
        var y = (Y + 0.5) * Chunk.SizeY - point.Y;
        var z = (Z + 0.5) * Chunk.SizeZ - point.Z;
        return x * x + y * y + z * z;
    }

    internal static int CompareDistance(ChunkPos left, ChunkPos right, Vector3D<double> point)
    {
        var order = left.CenterDistanceSquared(point).CompareTo(right.CenterDistanceSquared(point));
        return order != 0 ? order : right.Contains(point).CompareTo(left.Contains(point));
    }

    private bool Contains(Vector3D<double> point) =>
        X == Math.Floor(point.X / Chunk.SizeX) && Y == Math.Floor(point.Y / Chunk.SizeY) &&
        Z == Math.Floor(point.Z / Chunk.SizeZ);

    /// <summary>
    /// Offsets this chunk position by the specified component values.
    /// </summary>
    /// <param name="x">The X offset.</param>
    /// <param name="y">The Y offset.</param>
    /// <param name="z">The Z offset.</param>
    /// <returns>The offset chunk position.</returns>
    public ChunkPos Offset(int x, int y, int z)
    {
        return new ChunkPos(X + x, Y + y, Z + z);
    }

    /// <summary>
    /// Offsets this chunk position by another chunk position.
    /// </summary>
    /// <param name="offset">The offset to add.</param>
    /// <returns>The offset chunk position.</returns>
    public ChunkPos Offset(ChunkPos offset)
    {
        return Offset(offset.X, offset.Y, offset.Z);
    }

    /// <summary>
    /// Adds two chunk positions component-wise.
    /// </summary>
    /// <param name="left">The left chunk position.</param>
    /// <param name="right">The right chunk position.</param>
    /// <returns>The component-wise sum.</returns>
    public static ChunkPos operator +(ChunkPos left, ChunkPos right)
    {
        return new ChunkPos(left.X + right.X, left.Y + right.Y, left.Z + right.Z);
    }

    /// <summary>
    /// Subtracts two chunk positions component-wise.
    /// </summary>
    /// <param name="left">The left chunk position.</param>
    /// <param name="right">The right chunk position.</param>
    /// <returns>The component-wise difference.</returns>
    public static ChunkPos operator -(ChunkPos left, ChunkPos right)
    {
        return new ChunkPos(left.X - right.X, left.Y - right.Y, left.Z - right.Z);
    }
}