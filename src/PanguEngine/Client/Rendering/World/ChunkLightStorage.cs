using System.Buffers;
using PanguEngine.World.Chunking;

namespace PanguEngine.Client.Rendering.World;

[Flags]
internal enum LightBoundaryFlags : byte
{
    None = 0,
    West = 1 << 0,
    East = 1 << 1,
    Down = 1 << 2,
    Up = 1 << 3,
    North = 1 << 4,
    South = 1 << 5,
    SkyTop = 1 << 6
}

/// <summary>Stores derived client light for one chunk.</summary>
internal sealed class ChunkLightStorage
{
    private readonly ushort[] _values = new ushort[Chunk.Volume];

    internal long Version { get; private set; }

    internal LightBoundaryFlags IncompleteBoundaries { get; private set; } = LightBoundaryFlags.SkyTop;

    internal ushort Get(BlockPos localPosition) => _values[GetIndex(localPosition)];

    internal void Set(BlockPos localPosition, ushort value) => _values[GetIndex(localPosition)] = value;

    internal void Replace(ReadOnlySpan<ushort> values, LightBoundaryFlags incompleteBoundaries)
    {
        values.CopyTo(_values);
        Version++;
        IncompleteBoundaries = incompleteBoundaries;
    }

    internal bool ReplaceRegion(
        LightWorkRegion region,
        ReadOnlySpan<ushort> values,
        ChunkPos position,
        LightBoundaryFlags regionFlags)
    {
        var offset = region.GetChunkOffset(position);
        var incompleteBoundaries = region.GetIncompleteBoundaries(position, regionFlags);
        var changed = IncompleteBoundaries != incompleteBoundaries;
        var targetIndex = 0;
        for (var y = 0; y < Chunk.SizeY; y++)
        for (var z = 0; z < Chunk.SizeZ; z++)
        {
            var row = region.GetIndex(offset.X, offset.Y + y, offset.Z + z);
            for (var x = 0; x < Chunk.SizeX; x++)
            {
                var value = values[row + x];
                if (_values[targetIndex] != value)
                    changed = true;
                _values[targetIndex++] = value;
            }
        }

        if (!changed)
            return false;

        Version++;
        IncompleteBoundaries = incompleteBoundaries;
        return true;
    }

    internal ChunkLightSnapshot Capture()
    {
        var values = ArrayPool<ushort>.Shared.Rent(Chunk.Volume);
        _values.AsSpan().CopyTo(values);
        return new ChunkLightSnapshot(values, Version, IncompleteBoundaries);
    }

    internal static bool IsSkyWhenMissing(int chunkY) => chunkY > 0;

    internal static ushort Pack(byte sky, byte red, byte green, byte blue) =>
        (ushort)(blue | (green << 4) | (red << 8) | (sky << 12));

    internal static byte Sky(ushort value) => (byte)(value >> 12 & 0xF);

    internal static byte Red(ushort value) => (byte)(value >> 8 & 0xF);

    internal static byte Green(ushort value) => (byte)(value >> 4 & 0xF);

    internal static byte Blue(ushort value) => (byte)(value & 0xF);

    private static int GetIndex(BlockPos position) =>
        position.X | (position.Z << Chunk.BitsX) | (position.Y << (Chunk.BitsX + Chunk.BitsZ));
}