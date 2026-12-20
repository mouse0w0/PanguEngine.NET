using System.Buffers;
using PanguEngine.World.Blocks;
using PanguEngine.World.Chunking;

namespace PanguEngine.Client.Rendering.World;

/// <summary>Contains immutable block input for a CPU light recomputation.</summary>
internal sealed class LightWorkRegion(
    BlockPos origin,
    int sizeX,
    int sizeY,
    int sizeZ,
    BlockLightProperties[] properties,
    bool[] loaded)
    : IDisposable
{
    private static readonly BlockLightProperties MissingSky = new(true, false, 0, 0, 0);
    private ChunkInput[]? _chunks;
    private int _chunkCount;

    internal BlockPos Origin { get; } = origin;
    internal int SizeX { get; } = sizeX;
    internal int SizeY { get; } = sizeY;
    internal int SizeZ { get; } = sizeZ;

    internal int Volume => checked(SizeX * SizeY * SizeZ);

    internal BlockLightProperties GetProperties(int x, int y, int z) => GetProperties(x, y, z, out _);

    internal BlockLightProperties GetProperties(int x, int y, int z, out bool isLoaded)
    {
        if (_chunks is { } chunks)
        {
            ref readonly var input = ref chunks[GetChunkIndex(x, y, z)];
            isLoaded = input.Blocks is not null;
            return input.GetProperties(x, y, z);
        }

        var index = GetIndex(x, y, z);
        isLoaded = loaded[index];
        if (isLoaded)
            return properties[index];
        return ChunkLightStorage.IsSkyWhenMissing((Origin.Y + y) >> Chunk.BitsY)
            ? MissingSky
            : BlockLightProperties.Opaque;
    }

    private bool IsLoaded(int x, int y, int z) => _chunks is { } chunks
        ? chunks[GetChunkIndex(x, y, z)].Blocks is not null
        : loaded[GetIndex(x, y, z)];

    private int GetChunkIndex(int x, int y, int z) => (x >> Chunk.BitsX) + (SizeX >> Chunk.BitsX)
        * ((z >> Chunk.BitsZ) + (SizeZ >> Chunk.BitsZ) * (y >> Chunk.BitsY));

    internal int GetIndex(int x, int y, int z) => x + SizeX * (z + SizeZ * y);

    internal BlockPos GetChunkOffset(ChunkPos position) => new(
        position.X * Chunk.SizeX - Origin.X,
        position.Y * Chunk.SizeY - Origin.Y,
        position.Z * Chunk.SizeZ - Origin.Z);

    internal LightBoundaryFlags GetIncompleteBoundaries(ChunkPos position, LightBoundaryFlags regionFlags)
    {
        var offset = GetChunkOffset(position);
        var flags = LightBoundaryFlags.None;
        if (!ChunkLightStorage.IsSkyWhenMissing(position.Y))
        {
            if (!IsLoaded(offset.X - 1, offset.Y, offset.Z))
                flags |= LightBoundaryFlags.West;
            if (!IsLoaded(offset.X + Chunk.SizeX, offset.Y, offset.Z))
                flags |= LightBoundaryFlags.East;
            if (!IsLoaded(offset.X, offset.Y, offset.Z - 1))
                flags |= LightBoundaryFlags.North;
            if (!IsLoaded(offset.X, offset.Y, offset.Z + Chunk.SizeZ))
                flags |= LightBoundaryFlags.South;
        }

        if (!ChunkLightStorage.IsSkyWhenMissing(position.Y - 1)
            && (offset.Y == 0 || !IsLoaded(offset.X, offset.Y - 1, offset.Z)))
            flags |= LightBoundaryFlags.Down;

        if ((regionFlags & LightBoundaryFlags.SkyTop) != 0)
        {
            for (var y = offset.Y + Chunk.SizeY; y < SizeY; y += Chunk.SizeY)
            {
                if (ChunkLightStorage.IsSkyWhenMissing((Origin.Y + y) >> Chunk.BitsY))
                    break;
                if (IsLoaded(offset.X, y, offset.Z))
                    continue;
                flags |= LightBoundaryFlags.SkyTop;
                if (y == offset.Y + Chunk.SizeY)
                    flags |= LightBoundaryFlags.Up;
                break;
            }
        }

        return flags;
    }

    internal static LightWorkRegion Capture(ChunkManager chunks, ReadOnlySpan<LightBuildTarget> targets)
    {
        var min = targets[0].Position;
        var max = min;
        for (var i = 1; i < targets.Length; i++)
        {
            var p = targets[i].Position;
            min = new ChunkPos(Math.Min(min.X, p.X), Math.Min(min.Y, p.Y), Math.Min(min.Z, p.Z));
            max = new ChunkPos(Math.Max(max.X, p.X), Math.Max(max.Y, p.Y), Math.Max(max.Z, p.Z));
        }

        // A level-15 source still contributes 14 steps away, so even the outer outputs need a full neighbor ring.
        var minX = min.X - 1;
        var maxX = max.X + 1;
        var minZ = min.Z - 1;
        var maxZ = max.Z + 1;
        var minY = min.Y;
        if (ChunkLightStorage.IsSkyWhenMissing(minY - 1) || HasLayer(minY - 1))
            minY--;

        // Downward sky light has no distance limit. Stop at the first gap above the loaded layers.
        var maxY = max.Y;
        while (HasLayer(maxY + 1))
            maxY++;
        // Keep an unknown upper layer explicit: the top of the computation otherwise seeds full sunlight.
        if (!ChunkLightStorage.IsSkyWhenMissing(maxY + 1))
            maxY++;

        var region = new LightWorkRegion(new BlockPos(minX * Chunk.SizeX, minY * Chunk.SizeY, minZ * Chunk.SizeZ),
            (maxX - minX + 1) * Chunk.SizeX,
            (maxY - minY + 1) * Chunk.SizeY,
            (maxZ - minZ + 1) * Chunk.SizeZ, [], []);
        region._chunks = ArrayPool<ChunkInput>.Shared.Rent(region.Volume / Chunk.Volume);
        try
        {
            for (var y = minY; y <= maxY; y++)
            for (var z = minZ; z <= maxZ; z++)
            for (var x = minX; x <= maxX; x++)
                region.CaptureChunk(chunks, new ChunkPos(x, y, z));
            return region;
        }
        catch
        {
            region.Dispose();
            throw;
        }

        bool HasLayer(int y)
        {
            for (var z = minZ; z <= maxZ; z++)
            for (var x = minX; x <= maxX; x++)
            {
                if (chunks.TryGetChunk(new ChunkPos(x, y, z), out _))
                    return true;
            }

            return false;
        }
    }

    private void CaptureChunk(ChunkManager chunks, ChunkPos position)
    {
        ref var input = ref _chunks![_chunkCount++];
        input = default;
        if (!chunks.TryGetChunk(position, out var chunk))
        {
            input.Uniform = ChunkLightStorage.IsSkyWhenMissing(position.Y) ? MissingSky : BlockLightProperties.Opaque;
            return;
        }

        var blocks = chunk.CaptureBlocks(pooled: true);
        input.Blocks = blocks;
        if (blocks.SingleState is { } single)
            input.Uniform = single.GetLightProperties();
        else if (blocks.EntryCount > 0)
        {
            var palette = ArrayPool<BlockLightProperties>.Shared.Rent(blocks.EntryCount);
            input.Palette = palette;
            for (var i = 0; i < blocks.EntryCount; i++)
                palette[i] = blocks.Entries[i].GetLightProperties();
        }
    }

    public void Dispose()
    {
        var chunks = Interlocked.Exchange(ref _chunks, null);
        if (chunks is null)
            return;
        for (var i = 0; i < _chunkCount; i++)
        {
            chunks[i].Blocks?.ReturnPooledArrays();
            if (chunks[i].Palette is { } palette)
                ArrayPool<BlockLightProperties>.Shared.Return(palette);
        }

        ArrayPool<ChunkInput>.Shared.Return(chunks, clearArray: true);
    }

    private struct ChunkInput
    {
        internal BlockStateSnapshot? Blocks;
        internal BlockLightProperties[]? Palette;
        internal BlockLightProperties Uniform;

        internal readonly BlockLightProperties GetProperties(int x, int y, int z)
        {
            if (Blocks is not { Bits: > 0 } blocks)
                return Uniform;
            var local = (x & Chunk.MaskX) | ((z & Chunk.MaskZ) << Chunk.BitsX)
                                          | ((y & Chunk.MaskY) << (Chunk.BitsX + Chunk.BitsZ));
            return Palette is { } palette
                ? palette[PackedBlockStates.Get(blocks.Words, blocks.Bits, local)]
                : blocks.Get(local).GetLightProperties();
        }
    }
}