using PanguEngine.World.Blocks;
using PanguEngine.World.Chunking;
using PanguEngine.World.Entities;

namespace PanguEngine.World;

/// <summary>Owns the chunks and entities of one simulation or display world.</summary>
public abstract class World : IReadOnlyBlockAccessor
{
    private protected World(int id)
    {
        Id = id;
        Entities = new EntityManager(this);
    }

    /// <summary>The world's identifier, shared by the server and its client replicas.</summary>
    public int Id { get; }

    internal ChunkManager Chunks { get; } = new();

    /// <summary>The entities belonging to this world, accessed on its owner thread.</summary>
    public EntityManager Entities { get; }

    /// <inheritdoc/>
    public BlockState GetBlock(BlockPos position) => Chunks.GetBlock(position);

    /// <summary>Gets whether the block at the specified position is air.</summary>
    /// <param name="position">The world block position.</param>
    /// <returns>Whether the position contains air.</returns>
    public bool IsAir(BlockPos position) => GetBlock(position).IsAir;
}