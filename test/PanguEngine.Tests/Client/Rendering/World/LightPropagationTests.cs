using System.Buffers;
using PanguEngine.Client.Rendering.World;
using PanguEngine.World.Blocks;
using PanguEngine.World.Chunking;

namespace PanguEngine.Tests.Client.Rendering.World;

public sealed class LightPropagationTests
{
    [Fact]
    public void BlockLightUsesIndependentChannelsAndSixDirectionDecay()
    {
        var properties = new BlockLightProperties[16 * 16 * 16];
        var known = new bool[properties.Length];
        Array.Fill(properties, BlockLightProperties.Transparent);
        Array.Fill(known, true);
        properties[Index(0, 0, 0)] = new BlockLightProperties(true, true, 15, 8, 2);
        var region = new LightWorkRegion(new BlockPos(0, 0, 0), 16, 16, 16, properties, known);
        using var queue = new LightPropagationQueue();

        var values = LightPropagation.Recompute(region, queue, out _);

        try
        {
            var threeSteps = values[Index(3, 0, 0)];
            Assert.Equal(12, ChunkLightStorage.Red(threeSteps));
            Assert.Equal(5, ChunkLightStorage.Green(threeSteps));
            Assert.Equal(0, ChunkLightStorage.Blue(threeSteps));
            Assert.Equal(0, ChunkLightStorage.Red(values[Index(16 - 1, 0, 0)]));
        }
        finally
        {
            ArrayPool<ushort>.Shared.Return(values);
        }
    }

    [Fact]
    public void EdgeChunkReceivesTheSameLightWithTheSourceInsideOrOutsideTheOutputBatch()
    {
        var chunks = new ChunkManager();
        var source = new BlockPos(48, 16, -21);
        var receiver = source.West();
        var target = receiver.ToChunkPos();
        chunks.SetBlock(source, BuiltinBlocks.CyanLight.DefaultState);
        chunks.SetBlock(receiver, BuiltinBlocks.Air.DefaultState);
        chunks.SetBlock(receiver.Down(), BuiltinBlocks.Grass.DefaultState);
        chunks.SetBlock(receiver.West(Chunk.SizeX), BuiltinBlocks.Air.DefaultState);
        using var queue = new LightPropagationQueue();
        var storage = new ChunkLightStorage();

        Rebuild(chunks, queue, storage, target, target.Offset(-1, 0, 0));

        var edge = storage.Get(receiver.ToChunkLocalPos());
        Assert.Equal(ChunkLightStorage.Pack(15, 0, 14, 14), edge);
        Assert.Equal(1, ChunkLightStorage.Blue(storage.Get(source.West(14).ToChunkLocalPos())));
        Assert.Equal(0, ChunkLightStorage.Blue(storage.Get(source.West(15).ToChunkLocalPos())));

        Rebuild(chunks, queue, storage, target, source.ToChunkPos());
        Assert.Equal(edge, storage.Get(receiver.ToChunkLocalPos()));

        chunks.SetBlock(source, BuiltinBlocks.Air.DefaultState);
        Rebuild(chunks, queue, storage, target, target.Offset(-1, 0, 0));
        Assert.Equal(0, ChunkLightStorage.Blue(storage.Get(receiver.ToChunkLocalPos())));
    }

    [Fact]
    public void LightReachesTheBatchAcrossANegativeZBoundaryFromDeepInsideTheNeighbor()
    {
        var chunks = new ChunkManager();
        var receiver = new BlockPos(8, 20, -16);
        var source = receiver.North(14);
        var target = receiver.ToChunkPos();
        chunks.SetBlock(source, BuiltinBlocks.RedLight.DefaultState);
        chunks.SetBlock(receiver, BuiltinBlocks.Air.DefaultState);
        chunks.SetBlock(receiver.South(Chunk.SizeZ), BuiltinBlocks.Air.DefaultState);
        using var queue = new LightPropagationQueue();
        var storage = new ChunkLightStorage();

        Rebuild(chunks, queue, storage, target, target.Offset(0, 0, 1));
        Assert.Equal(1, ChunkLightStorage.Red(storage.Get(receiver.ToChunkLocalPos())));

        chunks.SetBlock(receiver.North(), BuiltinBlocks.Stone.DefaultState);
        Rebuild(chunks, queue, storage, target, target.Offset(0, 0, 1));
        Assert.Equal(0, ChunkLightStorage.Red(storage.Get(receiver.ToChunkLocalPos())));
    }

    [Fact]
    public void SkyLightFallsWithoutDecayAndDecaysHorizontally()
    {
        var properties = new BlockLightProperties[4 * 4 * 4];
        var known = new bool[properties.Length];
        Array.Fill(properties, BlockLightProperties.Transparent);
        Array.Fill(known, true);
        properties[Index(1, 3, 0, 4)] = BlockLightProperties.Opaque;
        var region = new LightWorkRegion(new BlockPos(0, 0, 0), 4, 4, 4, properties, known);
        using var queue = new LightPropagationQueue();

        var values = LightPropagation.Recompute(region, queue, out _);

        try
        {
            Assert.Equal(15, ChunkLightStorage.Sky(values[Index(0, 0, 0, 4)]));
            Assert.Equal(14, ChunkLightStorage.Sky(values[Index(1, 2, 0, 4)]));
        }
        finally
        {
            ArrayPool<ushort>.Shared.Return(values);
        }
    }

    [Fact]
    public void SkyLightAccountsForTheRoofAboveTheOutputBatch()
    {
        var chunks = new ChunkManager();
        var receiver = new BlockPos(-8, 16, -8);
        var roof = receiver.Up(2 * Chunk.SizeY);
        chunks.SetBlock(receiver.Down(), BuiltinBlocks.Stone.DefaultState);
        chunks.SetBlock(receiver, BuiltinBlocks.Air.DefaultState);
        chunks.SetBlock(receiver.Up(Chunk.SizeY), BuiltinBlocks.Air.DefaultState);
        chunks.SetBlock(roof, BuiltinBlocks.Stone.DefaultState);
        using var queue = new LightPropagationQueue();
        var storage = new ChunkLightStorage();

        Rebuild(chunks, queue, storage, receiver.ToChunkPos(), receiver.Down().ToChunkPos());
        Assert.Equal(14, ChunkLightStorage.Sky(storage.Get(receiver.ToChunkLocalPos())));

        chunks.SetBlock(roof, BuiltinBlocks.Air.DefaultState);
        Rebuild(chunks, queue, storage, receiver.ToChunkPos(), receiver.Down().ToChunkPos());
        Assert.Equal(15, ChunkLightStorage.Sky(storage.Get(receiver.ToChunkLocalPos())));
    }

    [Fact]
    public void MissingSkyLayerDoesNotDependOnHowFarTheBatchExtendsSideways()
    {
        var chunks = new ChunkManager();
        var receiver = new BlockPos(8, 16, 8);
        var target = receiver.ToChunkPos();
        chunks.SetBlock(receiver, BuiltinBlocks.Air.DefaultState);
        chunks.SetBlock(receiver.Up(2 * Chunk.SizeY), BuiltinBlocks.Stone.DefaultState);
        chunks.SetBlock(receiver.West(Chunk.SizeX), BuiltinBlocks.Air.DefaultState);
        chunks.SetBlock(receiver.East(Chunk.SizeX), BuiltinBlocks.Air.DefaultState);
        chunks.SetBlock(receiver.East(2 * Chunk.SizeX).Up(Chunk.SizeY), BuiltinBlocks.Stone.DefaultState);
        using var queue = new LightPropagationQueue();
        var storage = new ChunkLightStorage();

        Rebuild(chunks, queue, storage, target, target.Offset(-1, 0, 0));
        var sky = ChunkLightStorage.Sky(storage.Get(receiver.ToChunkLocalPos()));
        Assert.Equal(15, sky);

        Rebuild(chunks, queue, storage, target, target.Offset(1, 0, 0));
        Assert.Equal(sky, ChunkLightStorage.Sky(storage.Get(receiver.ToChunkLocalPos())));
    }

    private static void Rebuild(ChunkManager chunks, LightPropagationQueue queue, ChunkLightStorage storage,
        ChunkPos target, ChunkPos other)
    {
        using var region = LightWorkRegion.Capture(chunks,
            [new LightBuildTarget(other, 1), new LightBuildTarget(target, 1)]);
        var values = LightPropagation.Recompute(region, queue, out var boundaries);
        try
        {
            storage.ReplaceRegion(region, values, target, boundaries);
        }
        finally
        {
            ArrayPool<ushort>.Shared.Return(values);
        }
    }

    private static int Index(int x, int y, int z, int size = 16) => x + size * (z + size * y);
}