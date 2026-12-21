using PanguEngine.World.Blocks;
using PanguEngine.World.Chunking;

namespace PanguEngine.Tests.World.Chunking;

public sealed class ChunkManagerTests
{
    [Fact]
    public void GetBlockReturnsAirForMissingChunkWithoutCreatingChunk()
    {
        var manager = new ChunkManager();

        Assert.Same(BuiltinBlocks.Air.DefaultState, manager.GetBlock(new BlockPos(64, 0, 0)));
        Assert.Empty(manager.EnumerateChunks());
    }

    [Fact]
    public void SetBlockCreatesTargetChunk()
    {
        var manager = new ChunkManager();

        manager.SetBlock(new BlockPos(16, 0, 0), BuiltinBlocks.Stone.DefaultState);

        var chunk = Assert.Single(manager.EnumerateChunks());
        Assert.Equal(new ChunkPos(1, 0, 0), chunk.Position);
        Assert.Equal(1, manager.Count);
    }

    [Fact]
    public void SetBlockByChangeRaisesChunkAddedOnceAfterTheNewBlockIsStored()
    {
        var manager = new ChunkManager();
        var position = new BlockPos(-1, 16, 40);
        var added = new List<ChunkPos>();
        manager.ChunkAddedByBlockChange += chunk =>
        {
            Assert.Same(BuiltinBlocks.Stone.DefaultState, manager.GetBlock(position));
            added.Add(chunk);
        };

        manager.SetBlockByChange(position, BuiltinBlocks.Stone.DefaultState);
        manager.SetBlockByChange(position, BuiltinBlocks.Dirt.DefaultState);

        Assert.Equal(position.ToChunkPos(), Assert.Single(added));
    }

    [Fact]
    public void OrdinaryChunkCreationAndSnapshotApplicationDoNotRaiseBlockChangeEvent()
    {
        var manager = new ChunkManager();
        var position = new BlockPos(8, 16, 40);
        var source = new Chunk(position.ToChunkPos());
        var added = new List<ChunkPos>();
        manager.ChunkAddedByBlockChange += added.Add;

        manager.SetBlock(new BlockPos(8, 16, 56), BuiltinBlocks.Dirt.DefaultState);
        source.SetBlock(position, BuiltinBlocks.Stone.DefaultState);
        manager.ApplyChunk(source.Position, source.CaptureBlocks());

        Assert.Empty(added);
        Assert.Same(BuiltinBlocks.Stone.DefaultState, manager.GetBlock(position));
    }

    [Fact]
    public void RemoveChunkRemovesOnlyTheSelectedChunk()
    {
        var manager = new ChunkManager();
        var removed = new ChunkPos(1, 0, 0);
        var retained = new ChunkPos(2, 0, 0);
        manager.SetBlock(new BlockPos(removed.X * Chunk.SizeX, 0, removed.Z * Chunk.SizeZ),
            BuiltinBlocks.Stone.DefaultState);
        manager.SetBlock(new BlockPos(retained.X * Chunk.SizeX, 0, retained.Z * Chunk.SizeZ),
            BuiltinBlocks.Dirt.DefaultState);

        Assert.True(manager.RemoveChunk(removed));

        Assert.Equal(1, manager.Count);
        Assert.Same(BuiltinBlocks.Air.DefaultState,
            manager.GetBlock(new BlockPos(removed.X * Chunk.SizeX, 0, removed.Z * Chunk.SizeZ)));
        Assert.Same(BuiltinBlocks.Dirt.DefaultState,
            manager.GetBlock(new BlockPos(retained.X * Chunk.SizeX, 0, retained.Z * Chunk.SizeZ)));
    }

    [Fact]
    public void ReadsAndWritesAcrossChunks()
    {
        var manager = new ChunkManager();

        manager.SetBlock(new BlockPos(0, 0, 0), BuiltinBlocks.Stone.DefaultState);
        manager.SetBlock(new BlockPos(16, 0, 0), BuiltinBlocks.Dirt.DefaultState);
        manager.SetBlock(new BlockPos(-1, 0, 0), BuiltinBlocks.Grass.DefaultState);

        Assert.Same(BuiltinBlocks.Stone.DefaultState, manager.GetBlock(new BlockPos(0, 0, 0)));
        Assert.Same(BuiltinBlocks.Dirt.DefaultState, manager.GetBlock(new BlockPos(16, 0, 0)));
        Assert.Same(BuiltinBlocks.Grass.DefaultState, manager.GetBlock(new BlockPos(-1, 0, 0)));
        Assert.Equal(
            [new ChunkPos(-1, 0, 0), new ChunkPos(0, 0, 0), new ChunkPos(1, 0, 0)],
            manager.EnumerateChunks().Select(chunk => chunk.Position).OrderBy(pos => pos.X).ToArray());
        Assert.Equal(3, manager.Count);
        manager.SetBlock(new BlockPos(16, 1, 0), BuiltinBlocks.Stone.DefaultState);
        Assert.Equal(3, manager.Count);
    }
}