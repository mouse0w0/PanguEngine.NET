using PanguEngine.Serialization;
using PanguEngine.World.Blocks;

namespace PanguEngine.World.Chunking;

/// <summary>
/// Stores block states for a fixed-size chunk.
/// </summary>
public sealed class Chunk
{
    /// <summary>The bit shift used to convert X block coordinates to chunk coordinates.</summary>
    public const int BitsX = 4;

    /// <summary>The bit shift used to convert Y block coordinates to chunk coordinates.</summary>
    public const int BitsY = 4;

    /// <summary>The bit shift used to convert Z block coordinates to chunk coordinates.</summary>
    public const int BitsZ = 4;

    /// <summary>The number of blocks along the chunk X axis.</summary>
    public const int SizeX = 1 << BitsX;

    /// <summary>The number of blocks along the chunk Y axis.</summary>
    public const int SizeY = 1 << BitsY;

    /// <summary>The number of blocks along the chunk Z axis.</summary>
    public const int SizeZ = 1 << BitsZ;

    /// <summary>The mask used to convert X block coordinates to local chunk coordinates.</summary>
    public const int MaskX = SizeX - 1;

    /// <summary>The mask used to convert Y block coordinates to local chunk coordinates.</summary>
    public const int MaskY = SizeY - 1;

    /// <summary>The mask used to convert Z block coordinates to local chunk coordinates.</summary>
    public const int MaskZ = SizeZ - 1;

    /// <summary>The number of block states stored in one chunk.</summary>
    public const int Volume = SizeX * SizeY * SizeZ;

    /// <summary>The codec that reads and writes standalone chunks.</summary>
    public static Codec<Chunk> Codec => ChunkCodec.Instance;

    /// <summary>The codec that reads and writes chunks with a data version.</summary>
    public static VersionedCodec<Chunk> VersionedCodec => ChunkCodec.Versioned;

    private BlockStateStorage _blocks;

    /// <summary>
    /// Creates a chunk at the specified chunk position.
    /// </summary>
    /// <param name="position">The chunk position.</param>
    public Chunk(ChunkPos position)
    {
        Position = position;
        _blocks = new BlockStateStorage(BuiltinBlocks.Air.DefaultState);
    }

    /// <summary>The position of this chunk in chunk space.</summary>
    public ChunkPos Position { get; }

    /// <summary>
    /// Gets a block state by world block position.
    /// </summary>
    /// <param name="position">The world block position.</param>
    /// <returns>The block state stored at the local slot mapped from the position.</returns>
    public BlockState GetBlock(BlockPos position)
    {
        return _blocks.Get(GetIndex(position));
    }

    /// <summary>
    /// Sets a block state by world block position.
    /// </summary>
    /// <param name="position">The world block position.</param>
    /// <param name="state">The block state to store.</param>
    public void SetBlock(BlockPos position, BlockState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        _blocks.Set(GetIndex(position), state);
    }

    /// <summary>
    /// Enumerates all block states with chunk-local positions in storage order.
    /// </summary>
    /// <returns>The chunk-local positions and stored block states.</returns>
    public IEnumerable<(BlockPos LocalPosition, BlockState State)> EnumerateBlocks()
    {
        var index = 0;
        for (var y = 0; y < SizeY; y++)
        {
            for (var z = 0; z < SizeZ; z++)
            {
                for (var x = 0; x < SizeX; x++)
                {
                    yield return (new BlockPos(x, y, z), _blocks.Get(index++));
                }
            }
        }
    }

    internal BlockStateSnapshot CaptureBlocks(bool pooled = false) => _blocks.Capture(pooled);

    internal void ReplaceBlocks(BlockStateSnapshot blocks) => _blocks = new BlockStateStorage(blocks);

    private static int GetIndex(BlockPos position)
    {
        var local = position.ToChunkLocalPos();

        return local.X | (local.Z << BitsX) | (local.Y << (BitsX + BitsZ));
    }
}
