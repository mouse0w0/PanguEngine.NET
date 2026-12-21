using System.Diagnostics.CodeAnalysis;
using PanguEngine.World.Blocks;

namespace PanguEngine.World.Chunking;

/// <summary>
/// Manages the chunks that make up a local world.
/// </summary>
public sealed class ChunkManager
{
    private readonly Dictionary<ChunkPos, Chunk> _chunks = [];

    internal event Action<ChunkPos>? ChunkAddedByBlockChange;

    internal bool TryGetChunk(ChunkPos position, [NotNullWhen(true)] out Chunk? chunk) =>
        _chunks.TryGetValue(position, out chunk);

    internal void ApplyChunk(ChunkPos position, BlockStateSnapshot blocks)
    {
        if (!_chunks.TryGetValue(position, out var chunk))
        {
            chunk = new Chunk(position);
            _chunks.Add(position, chunk);
        }

        chunk.ReplaceBlocks(blocks);
    }

    internal bool RemoveChunk(ChunkPos position) => _chunks.Remove(position);

    /// <summary>
    /// Gets the number of chunks that have been created.
    /// </summary>
    public int Count => _chunks.Count;

    /// <summary>
    /// Gets a block state by world block position.
    /// </summary>
    /// <param name="position">The world block position.</param>
    /// <returns>The stored block state, or air if the chunk has not been created.</returns>
    public BlockState GetBlock(BlockPos position)
    {
        var chunkPos = position.ToChunkPos();
        return _chunks.TryGetValue(chunkPos, out var chunk)
            ? chunk.GetBlock(position)
            : BuiltinBlocks.Air.DefaultState;
    }

    /// <summary>
    /// Sets a block state by world block position, creating the target chunk when needed.
    /// </summary>
    /// <param name="position">The world block position.</param>
    /// <param name="state">The block state to store.</param>
    public void SetBlock(BlockPos position, BlockState state) => SetBlock(position, state, null);

    internal void SetBlockByChange(BlockPos position, BlockState state) =>
        SetBlock(position, state, ChunkAddedByBlockChange);

    private void SetBlock(BlockPos position, BlockState state, Action<ChunkPos>? onChunkAdded)
    {
        ArgumentNullException.ThrowIfNull(state);

        var chunkPos = position.ToChunkPos();
        if (_chunks.TryGetValue(chunkPos, out var chunk))
        {
            chunk.SetBlock(position, state);
            return;
        }

        chunk = new Chunk(chunkPos);
        chunk.SetBlock(position, state);
        _chunks.Add(chunkPos, chunk);
        onChunkAdded?.Invoke(chunkPos);
    }

    /// <summary>
    /// Enumerates the chunks that have been created.
    /// </summary>
    /// <returns>The created chunks.</returns>
    public IEnumerable<Chunk> EnumerateChunks()
    {
        return _chunks.Values;
    }
}