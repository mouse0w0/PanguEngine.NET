using PanguEngine.Client.World;
using PanguEngine.Network;
using PanguEngine.Network.Packets;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.Tests.World.Entities;
using PanguEngine.World.Blocks;
using PanguEngine.World.Chunking;
using PanguEngine.World.Entities;
using PanguEngine.World.Items;
using Silk.NET.Maths;

namespace PanguEngine.Tests.Client.World;

public sealed class ClientWorldTests
{
    [Fact]
    public void ConstructorCreatesEmptyWorld()
    {
        var world = new ClientWorld(0);

        Assert.Empty(world.Chunks.EnumerateChunks());
    }

    [Fact]
    public void IsAirReflectsStoredBlockState()
    {
        var world = new ClientWorld(0);
        var position = new BlockPos(32, 4, 32);

        Assert.True(world.IsAir(position));

        world.SetBlock(position, BuiltinBlocks.Stone.DefaultState);

        Assert.False(world.IsAir(position));
    }

    [Fact]
    public void SetBlockNotifiesAfterStateIsStored()
    {
        var world = new ClientWorld(0);
        var position = new BlockPos(32, 4, 32);
        var notifications = new List<BlockPos>();
        BlockState? observedState = null;
        world.BlockChanged += (changedPosition, _) =>
        {
            notifications.Add(changedPosition);
            observedState = world.GetBlock(changedPosition);
        };

        world.SetBlock(position, BuiltinBlocks.Stone.DefaultState);

        Assert.Equal([position], notifications);
        Assert.Same(BuiltinBlocks.Stone.DefaultState, observedState);
    }

    [Fact]
    public void UpdateNotifiesOnlyNetChangesAfterTheBatchAndPreservesNewAirChunks()
    {
        var world = new ClientWorld(0);
        var existing = new BlockPos(4, 4, 4);
        var added = new BlockPos(20, 4, 4);
        var changed = new BlockPos(5, 4, 4);
        var stone = BuiltinBlocks.Stone.DefaultState;
        var dirt = BuiltinBlocks.Dirt.DefaultState;
        var air = BuiltinBlocks.Air.DefaultState;
        world.SetBlock(existing, stone);
        var notifications = new Dictionary<BlockPos, BlockState?>();
        world.BlockChanged += (position, previous) =>
        {
            Assert.Same(dirt, world.GetBlock(changed));
            notifications.Add(position, previous);
        };

        world.Apply(new WorldUpdatePacket(1, [], [], [],
            [new(existing, dirt), new(added, air), new(existing, stone), new(changed, dirt)]));
        world.SetBlock(changed, dirt);

        Assert.True(world.Chunks.TryGetChunk(added.ToChunkPos(), out _));
        Assert.Null(notifications[added]);
        Assert.Same(air, notifications[changed]);
        Assert.DoesNotContain(existing, notifications.Keys);
        world.Destroy();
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
        var world = TestEntities.Open(new InitialWorldStatePacket(0, 7, 0.05, 0, TestEntities.Player(1)));
        var notifications = 0;
        var snapshots = new List<ChunkPos>();
        world.BlockChanged += (_, _) => notifications++;
        world.ChunkChanged += changed =>
        {
            snapshots.Add(changed);
            Assert.Same(BuiltinBlocks.Stone.DefaultState, world.GetBlock(position));
        };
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
        var world = new ClientWorld(0);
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
        var server = TestEntities.CreateWorld();
        var source = BuiltinEntityTypes.Player.Create();
        source.Position = new(8, 22, 24);
        source.Yaw = -90;
        source.Pitch = -20;
        server.Entities.Spawn(source);
        var initial = new InitialWorldStatePacket(server.Id, 7, 0.05, 0,
            EntitySpawn.Capture(source) with { NetworkId = id });
        var world = TestEntities.Open(initial);

        Assert.Equal(id, world.Player.NetworkId);
        Assert.Same(source.Type, world.Player.Type);
        Assert.NotSame(source, world.Player);
        var position = new Vector3D<double>(9, 22, 24);
        source.Position = position;
        source.Yaw = 45;
        source.Pitch = 10;
        source.HeldItem = BuiltinItems.Grass;
        var change = EntityFieldData.CaptureDelta(source)!.Value;
        source.HeldItem = BuiltinItems.Stone;
        world.Apply(new WorldUpdatePacket(8, [], [], [change with { NetworkId = id }], []));

        Assert.Equal(position, world.Player.Position);
        Assert.Equal((45d, 10d), (world.Player.Yaw, world.Player.Pitch));
        Assert.Same(BuiltinItems.Grass, world.Player.HeldItem);
        Assert.Same(BuiltinItems.Stone, source.HeldItem);
        world.Player.Position = default;
        Assert.Equal(position, source.Position);
        world.Destroy();
        Assert.False(world.Player.IsInWorld);
        Assert.True(source.IsInWorld);
        server.Destroy();
    }

    [Fact]
    public void EntityUpdatesReuseSelfAndReplaceRemoteReplicasOnReentry()
    {
        var self = 1u;
        var remote = 2u;
        var world = TestEntities.Open(new InitialWorldStatePacket(0, 0, 0.05, 0, TestEntities.Player(self)));
        var controlled = world.Player;
        var position = new Vector3D<double>(3, 4, 5);
        world.Apply(new WorldUpdatePacket(1, [], [TestEntities.Player(remote, position, 40, 10)], [], []));
        Assert.True(world.Entities.TryGetEntity(remote, out var replica));
        var other = Assert.IsType<PlayerEntity>(replica);
        Assert.Equal(remote, other.NetworkId);
        Assert.Equal(position, other.PreviousPosition);
        Assert.Equal(position, other.Position);
        var next = new Vector3D<double>(6, 4, 5);
        var change = TestEntities.ChangePlayer(remote, p => p.Position = next, position);
        world.Apply(new WorldUpdatePacket(1, [], [], [change], []));
        Assert.Same(controlled, world.Player);
        Assert.True(world.Entities.TryGetEntity(remote, out var updated));
        Assert.Same(other, updated);
        Assert.Equal(position, other.PreviousPosition);
        Assert.Equal(next, other.Position);
        world.Apply(new WorldUpdatePacket(2, [remote], [], [], []));
        Assert.False(other.IsInWorld);
        Assert.Same(controlled, Assert.Single(world.Entities));
        world.Apply(new WorldUpdatePacket(3, [], [TestEntities.Player(remote, position, 40, 10)], [], []));
        Assert.True(world.Entities.TryGetEntity(remote, out var reappeared));
        Assert.NotSame(other, reappeared);
        Assert.Equal(position, reappeared!.PreviousPosition);
        world.Apply(new WorldUpdatePacket(4, [], [], [change], []));
        Assert.Equal(next, reappeared.Position);
        world.Destroy();
    }

    [Fact]
    public void LocalWritesAndTeleportNeverChangeTheNetworkBaseline()
    {
        var start = new Vector3D<double>(5, 4, 3);
        var world = TestEntities.Open(new InitialWorldStatePacket(0, 0, 0.05, 0, TestEntities.Player(0, start)));
        var local = new Vector3D<double>(100, 100, 100);
        world.Player.Teleport(local, 120, 32);
        world.Apply(new WorldUpdatePacket(1, [], [], [TestEntities.ChangePlayer(0, p => p.Yaw = 721)], []));
        Assert.Equal(local, world.Player.Position);
        Assert.Equal(1, world.Player.Yaw);
        Assert.Equal(32, world.Player.Pitch);
        var next = start + new Vector3D<double>(1, 0, 0);
        world.Apply(new WorldUpdatePacket(2, [], [], [TestEntities.ChangePlayer(0, p => p.Position = next, start)],
            []));
        Assert.Equal(next, world.Player.Position);
        Assert.Equal(1, world.Player.Yaw);
        world.Destroy();
    }

    [Fact]
    public void TeleportWithLookRejectsANonPlayerBeforeMovingIt()
    {
        var spawn = EntitySpawn.Capture(TestEntities.EmptyType.Create()) with { NetworkId = 2 };
        var world = TestEntities.Open(new InitialWorldStatePacket(0, 0, 0.05, 0, TestEntities.Player(1)));
        world.Apply(new WorldUpdatePacket(1, [], [spawn], [], []));
        var packet = new EntityTeleportPacket(2, new(1, 2, 3), PlayerLook.FromAngles(45, 0));

        Assert.Throws<ConnectionClosedException>(() => world.ApplyTeleport(packet));
        Assert.True(world.Entities.TryGetEntity(2, out var entity));
        Assert.Equal(Vector3D<double>.Zero, entity!.Position);
        world.Destroy();
    }

    [Fact]
    public void WorldUpdatesMustRespectReplicaMembershipAndType()
    {
        var world = TestEntities.Open(new InitialWorldStatePacket(0, 0, 0.05, 0, TestEntities.Player(0)));
        Assert.Throws<ConnectionClosedException>(() => world.Apply(new WorldUpdatePacket(1, [1], [], [], [])));
        Assert.Throws<ConnectionClosedException>(() =>
            world.Apply(new WorldUpdatePacket(1, [], [], [TestEntities.ChangePlayer(1, p => p.Yaw = 1)], [])));
        Assert.Throws<ConnectionClosedException>(() =>
            world.Apply(new WorldUpdatePacket(1, [], [], [new(0, false, new byte[] { 7, 0x80, 0xe8, 2 })], [])));
        Assert.Throws<ConnectionClosedException>(() =>
            world.Apply(new WorldUpdatePacket(1, [], [TestEntities.Player(0)], [], [])));
        world.Destroy();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TruncatedOrTrailingInitialFieldsPreventAdmission(bool truncate)
    {
        var player = TestEntities.Player(0);
        var fields = player.Fields.ToArray();
        player = player with { Fields = truncate ? fields[..^1] : fields.Append((byte)0).ToArray() };
        Assert.Throws<ConnectionClosedException>(() =>
            ClientWorld.DecodeInitialPlayer(new InitialWorldStatePacket(0, 0, 0.05, 0, player)));
    }

    [Theory]
    [InlineData(false, new byte[] { 10, 0 })]
    [InlineData(false, new byte[] { 5, 0, 5, 0 })]
    [InlineData(false, new byte[] { 4, 0, 0, 0, 0, 0, 0, 0, 0, 5, 0 })]
    [InlineData(false, new byte[] { 7, 0, 5, 0 })]
    [InlineData(false, new byte[] { 9, 0 })]
    [InlineData(false, new byte[] { 3, 0 })]
    [InlineData(false, new byte[] { 2, 5 })]
    [InlineData(false, new byte[] { 2, 1, 0, 128, 0, 0, 0, 0 })]
    [InlineData(false, new byte[] { 2, 4, 255, 127, 255, 127, 0, 0 })]
    [InlineData(false, new byte[] { 1, 0 })]
    [InlineData(false, new byte[] { 0 })]
    [InlineData(false, new byte[] { 128 })]
    [InlineData(true, new byte[] { 1, 0, 0, 0 })]
    [InlineData(true, new byte[] { 5, 0 })]
    public void FieldDeltasRejectInvalidModesOrderingAndData(bool reset, byte[] fields)
    {
        var world = TestEntities.Open(new InitialWorldStatePacket(0, 0, 0.05, 0, TestEntities.Player(0)));
        Assert.Throws<ConnectionClosedException>(() =>
            world.Apply(new WorldUpdatePacket(1, [], [], [new(0, reset, fields)], [])));
        world.Destroy();
    }

    [Theory]
    [InlineData(549755813888d)]
    [InlineData(549755813887.99994d)]
    public void DeltasCannotStartOrEndOutsideQuantizedRange(double x)
    {
        var world = TestEntities.Open(new InitialWorldStatePacket(0, 0, 0.05, 0,
            TestEntities.Player(0, new(x, 0, 0))));
        var delta = new EntityDelta(0, false, new byte[] { 1, 2, 0, 0 });
        Assert.Throws<ConnectionClosedException>(() => world.Apply(new WorldUpdatePacket(1, [], [], [delta], [])));
        world.Destroy();
    }

    [Fact]
    public void FullFallbackPreservesInterpolationAndRestoresTheBaselineForLaterMovement()
    {
        var start = new Vector3D<double>(549755813888d, 0, 0);
        var world = TestEntities.Open(new InitialWorldStatePacket(0, 0, 0.05, 0, TestEntities.Player(0, start)));
        var inside = new Vector3D<double>(start.X - 1, 0.4, 0);
        var fallback = TestEntities.ChangePlayer(0, p => p.Position = inside, start);
        Assert.False(fallback.ResetPosition);
        Assert.Equal(25, fallback.Fields.Length);
        world.Apply(new WorldUpdatePacket(1, [], [], [fallback], []));
        Assert.Equal(start, world.Player.PreviousPosition);
        Assert.Equal(inside, world.Player.Position);

        var relative = TestEntities.ChangePlayer(0, p => p.Position = new(inside.X - 1, 0.8, 0), inside);
        Assert.Equal(1, relative.Fields.Span[0]);
        world.Apply(new WorldUpdatePacket(2, [], [], [relative], []));
        Assert.Equal(inside, world.Player.PreviousPosition);
        Assert.Equal(new Vector3D<double>(inside.X - 1, 13107d / 16384, 0), world.Player.Position);
        world.Destroy();
    }

    [Fact]
    public void InvalidCustomDeltaIsReportedAsAConnectionErrorBeforeAssignment()
    {
        var probe = EntityManagerTests.ProbeType.Create();
        probe.Number = int.MaxValue;
        var world = TestEntities.Open(new InitialWorldStatePacket(0, 0, 0.05, 0, TestEntities.Player(1)));
        world.Apply(new WorldUpdatePacket(1, [], [EntitySpawn.Capture(probe)], [], []));
        var delta = new EntityDelta(0, false, new byte[] { 5, 2 });
        Assert.Throws<ConnectionClosedException>(() => world.Apply(new WorldUpdatePacket(1, [], [], [delta], [])));
        Assert.True(world.Entities.TryGetEntity(0, out var replica));
        Assert.Equal(int.MaxValue, Assert.IsType<EntityManagerTests.ProbeEntity>(replica).Number);
        world.Destroy();
    }

    [Fact]
    public void LocalPoseCannotSubstituteForAMissingNetworkSnapshot()
    {
        var world = new ClientWorld(0);
        var replica = world.Entities.Spawn(BuiltinEntityTypes.Player.Create(), 1);
        replica.Yaw = 50;
        var delta = TestEntities.ChangePlayer(1, p => p.Yaw = 20);
        Assert.Throws<ConnectionClosedException>(() => world.Apply(new WorldUpdatePacket(1, [], [], [delta], [])));
        world.Destroy();
    }
}