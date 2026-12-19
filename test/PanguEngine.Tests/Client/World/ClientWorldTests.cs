using PanguEngine.Client.World;
using PanguEngine.Network.Packets;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.Tests.World.Entities;
using PanguEngine.World.Blocks;
using PanguEngine.World.Chunking;
using PanguEngine.World.Entities;
using PanguEngine.World.Entities.Components;
using PanguEngine.World.Items;
using Silk.NET.Maths;

namespace PanguEngine.Tests.Client.World;

public sealed class ClientWorldTests
{
    [Fact]
    public void ConstructorCreatesEmptyWorld()
    {
        var world = new ClientWorld();

        Assert.Empty(world.Chunks.EnumerateChunks());
    }

    [Fact]
    public void IsAirReflectsStoredBlockState()
    {
        var world = new ClientWorld();
        var position = new BlockPos(32, 4, 32);

        Assert.True(world.IsAir(position));

        world.SetBlock(position, BuiltinBlocks.Stone.DefaultState);

        Assert.False(world.IsAir(position));
    }

    [Fact]
    public void SetBlockNotifiesAfterStateIsStored()
    {
        var world = new ClientWorld();
        var position = new BlockPos(32, 4, 32);
        var notifications = new List<BlockPos>();
        BlockState? observedState = null;
        world.BlockChanged += changedPosition =>
        {
            notifications.Add(changedPosition);
            observedState = world.GetBlock(changedPosition);
        };

        world.SetBlock(position, BuiltinBlocks.Stone.DefaultState);

        Assert.Equal([position], notifications);
        Assert.Same(BuiltinBlocks.Stone.DefaultState, observedState);
    }

    [Fact]
    public void InitialSnapshotEstablishesStateWithoutEditNotifications()
    {
        var chunkPosition = new ChunkPos(2, 1, -3);
        var localPosition = new BlockPos(1, 2, 3);
        var source = new Chunk(chunkPosition);
        source.SetBlock(localPosition, BuiltinBlocks.Stone.DefaultState);
        var packet = ChunkDataPacket.Capture(source);
        var position = new BlockPos(
            chunkPosition.X * Chunk.SizeX + localPosition.X,
            chunkPosition.Y * Chunk.SizeY + localPosition.Y,
            chunkPosition.Z * Chunk.SizeZ + localPosition.Z);
        var world = new ClientWorld();
        var notifications = 0;
        var snapshots = new List<ChunkPos>();
        world.BlockChanged += _ => notifications++;
        world.ChunkChanged += changed =>
        {
            snapshots.Add(changed);
            Assert.Same(BuiltinBlocks.Stone.DefaultState, world.GetBlock(position));
        };
        var id = 1u;
        world.ApplyInitial(new InitialWorldStatePacket(7, id, 0.05, [new(id, default, 0)]));
        world.Chunks.SetBlock(position, BuiltinBlocks.Dirt.DefaultState);
        world.ApplyChunk(packet);

        Assert.Same(BuiltinBlocks.Stone.DefaultState, world.GetBlock(position));
        Assert.Equal(0, notifications);
        Assert.Equal([chunkPosition], snapshots);
        Assert.Equal(7L, world.Tick);
        world.Chunks.SetBlock(position, BuiltinBlocks.Air.DefaultState);
        var index = localPosition.X | (localPosition.Z << Chunk.BitsX) |
                    (localPosition.Y << (Chunk.BitsX + Chunk.BitsZ));
        Assert.Same(BuiltinBlocks.Stone.DefaultState, packet.GetBlock(index));
    }

    [Fact]
    public void ChunkUnloadRemovesChunkAndNotifiesAfterStorageUpdate()
    {
        var chunkPosition = new ChunkPos(2, 1, -3);
        var source = new Chunk(chunkPosition);
        source.SetBlock(new BlockPos(1, 2, 3), BuiltinBlocks.Stone.DefaultState);
        var world = new ClientWorld();
        var notifications = new List<ChunkPos>();
        var changedCount = 0;
        world.ChunkChanged += _ => changedCount++;
        world.ChunkRemoved += changed =>
        {
            notifications.Add(changed);
            Assert.Same(BuiltinBlocks.Air.DefaultState, world.GetBlock(new BlockPos(
                chunkPosition.X * Chunk.SizeX + 1,
                chunkPosition.Y * Chunk.SizeY + 2,
                chunkPosition.Z * Chunk.SizeZ + 3)));
        };

        world.ApplyChunk(ChunkDataPacket.Capture(source));
        world.ApplyChunkUnload(new ChunkUnloadPacket([chunkPosition]));

        Assert.Equal([chunkPosition], notifications);
        Assert.Equal(1, changedCount);
        Assert.Empty(world.Chunks.EnumerateChunks());
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(uint.MaxValue)]
    [InlineData(128u)]
    public void PlayerReplicaHasIndependentStorageAndLifetime(uint id)
    {
        using var context = EntityTestContext.Create();
        var source = context.SpawnPlayer(new Vector3D<double>(8, 22, 24));
        var initial = new InitialWorldStatePacket(7, id, 0.05,
            [new(id, new PlayerPose(source.Position.Current, source.Rotation.Yaw, source.Rotation.Pitch), 0)]);
        var world = new ClientWorld();
        world.Entities.Spawn(BuiltinEntityTypes.Player, EntityTestContext.CreatePlayerValues(default));
        world.ApplyInitial(initial);

        Assert.Equal(initial.PlayerNetworkId, world.PlayerNetworkId);
        Assert.Equal(id, world.Player.NetworkId);
        Assert.NotEqual(source.Handle, world.Player.Handle);
        Assert.Same(source.Type, world.Player.Type);
        Assert.NotSame(source, world.Player);
        var pose = new PlayerPose(new Vector3D<double>(9, 22, 24), 45, 10);
        world.Apply(new WorldUpdatePacket(8, [new(id, pose, 1)], []));

        Assert.Equal(pose.Position, world.Player.Position.Current);
        Assert.Equal(new RotationComponent(pose.Yaw, pose.Pitch), world.Player.Rotation);
        Assert.Same(BuiltinItems.Grass, world.Player.HeldItem);
        Assert.Same(BuiltinItems.Stone, source.HeldItem);
        Assert.Equal(initial.Player.Position, source.Position.Current);
        Assert.Equal(new RotationComponent(initial.Player.Yaw, initial.Player.Pitch), source.Rotation);
        world.Destroy();
        Assert.False(world.Player.IsAlive);
        Assert.True(source.IsAlive);
    }

    [Fact]
    public void FullPlayerListReusesSelfAndAddsUpdatesAndRemovesRemotePlayers()
    {
        var self = 1u;
        var remote = 2u;
        var world = new ClientWorld();
        world.ApplyInitial(new InitialWorldStatePacket(0, self, 0.05, [new(self, default, 0)]));
        var controlled = world.Player;
        var pose = new PlayerPose(new Vector3D<double>(3, 4, 5), 40, 10);
        world.Apply(new WorldUpdatePacket(1, [new(self, default, 0), new(remote, pose, 0)], []));
        var other = world.Players[remote];
        Assert.Equal(remote, other.NetworkId);
        Assert.Equal(pose.Position, other.Position.Previous);
        Assert.Equal(pose.Position, other.Position.Current);
        var next = pose with { Position = new Vector3D<double>(6, 4, 5) };
        world.Apply(new WorldUpdatePacket(1, [new(self, default, 0), new(remote, next, 0)], []));
        Assert.Same(controlled, world.Player);
        Assert.Same(controlled, world.Players[self]);
        Assert.Same(other, world.Players[remote]);
        Assert.Equal(pose.Position, other.Position.Previous);
        Assert.Equal(next.Position, other.Position.Current);
        world.Apply(new WorldUpdatePacket(2, [new(self, default, 0)], []));
        Assert.False(other.IsAlive);
        Assert.Single(world.Players);
        world.Destroy();
    }
}