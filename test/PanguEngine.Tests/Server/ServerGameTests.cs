using PanguEngine.Audio;
using PanguEngine.Network;
using PanguEngine.Network.Packets;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.Network.Packets.Serverbound;
using PanguEngine.Registries;
using PanguEngine.Server;
using PanguEngine.Server.Game;
using PanguEngine.Tests.World.Entities;
using PanguEngine.World.Blocks;
using PanguEngine.World.Chunking;
using PanguEngine.World.Interaction;
using Silk.NET.Maths;

namespace PanguEngine.Tests.Server;

public sealed class ServerGameTests
{
    [Fact]
    public void TransferValidatesGameAndPoseBeforeCommittingTheOriginalRequestOnce()
    {
        var (game, player, _, _) = CreateGame();
        var (other, foreign, _, _) = CreateGame();
        var source = player.World;
        var moon = game.WorldManager.Create(ResourceKey.Parse("example:moon"));
        var entity = player.Entity;
        var previousId = entity.NetworkId;
        var center = player.InterestCenter;
        var chunks = player.InterestChunks.ToArray();
        var destination = new Vector3D<double>(12, 28, 31);
        entity.Rotation = new(1, 0, 0, 0);
        var rotation = entity.Rotation;
        Assert.Throws<PlayerTransferRejectedException>(() => game.RequestPlayerTransfer(player, source, default, 0, 0));
        Assert.Throws<InvalidOperationException>(() => game.RequestPlayerTransfer(foreign, moon, default, 0, 0));
        Assert.Throws<InvalidOperationException>(() =>
            game.RequestPlayerTransfer(player, foreign.World, default, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            game.RequestPlayerTransfer(player, moon, new(0, double.NaN, 0), 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            game.RequestPlayerTransfer(player, moon, default, double.PositiveInfinity, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => game.RequestPlayerTransfer(player, moon, default, 0, -90));
        game.RequestPlayerTransfer(player, moon, destination, 397, -15);
        Assert.Throws<PlayerTransferRejectedException>(() => game.RequestPlayerTransfer(player, moon, default, 0, 0));
        Assert.Equal(center, player.InterestCenter);
        Assert.True(player.InterestChunks.SetEquals(chunks));
        Assert.Equal(previousId, Assert.Single(player.KnownEntities));
        Assert.Same(player, Assert.Single(source.OnlinePlayers));

        var witness = moon.Entities.Spawn(EntityManagerTests.ProbeType.Create());
        witness.ServerTick = () =>
        {
            Assert.Same(moon, player.World);
            Assert.Same(player, Assert.Single(moon.OnlinePlayers));
            Assert.Empty(source.OnlinePlayers);
            Assert.False(source.Entities.TryGetEntity(previousId, out _));
            Assert.True(moon.Entities.TryGetEntity(entity.NetworkId, out var transferred));
            Assert.Same(entity, transferred);
            Assert.Equal((destination, destination), (entity.Position, entity.PreviousPosition));
            Assert.Equal((37d, -15d, rotation), (entity.Yaw, entity.Pitch, entity.Rotation));
            Assert.Equal((0d, 0d), (entity.MoveForward, entity.MoveRight));
            Assert.Null(player.InterestCenter);
            Assert.Empty(player.InterestChunks);
            Assert.Empty(player.KnownEntities);
            Assert.False(entity.HasFieldChanges);
            Assert.True(player.IsEnteringWorld);
        };
        game.Apply(player, [new PlayerInputPacket(PlayerMove.FromAxes(1, 1))]);
        game.AdvanceTick();
        Assert.NotEqual(previousId, player.Entity.NetworkId);
        Assert.Same(player, Assert.Single(game.PlayerManager.OnlinePlayers));
        Assert.Same(entity, player.Entity);
        Assert.Equal(destination, entity.Position);
        Assert.Throws<InvalidOperationException>(entity.Destroy);
        game.PlayerManager.Remove(player);
        Assert.False(entity.IsInWorld);
        Assert.Empty(moon.OnlinePlayers);
        Assert.Throws<InvalidOperationException>(() => game.RequestPlayerTransfer(player, source, default, 0, 0));
        game.Destroy();
        other.Destroy();
    }

    [Fact]
    public void ServerTickRequestWaitsForTheNextAdvancingRoundAndDisconnectCancelsIt()
    {
        var (game, player, _, connection) = CreateGame();
        var source = player.World;
        var moon = game.WorldManager.Create(ResourceKey.Parse("example:moon"));
        var probe = source.Entities.Spawn(EntityManagerTests.ProbeType.Create());
        probe.ServerTick = () => game.RequestPlayerTransfer(player, moon, default, 0, 0);
        game.BeginTick();
        game.AdvanceTick();
        probe.ServerTick = null;
        Assert.Same(source, player.World);
        game.BeginTick(paused: true);
        game.AdvanceTick(advance: false);
        Assert.Same(source, player.World);
        game.BeginTick();
        game.AdvanceTick();
        Assert.Same(moon, player.World);
        Assert.Equal(2L, game.Tick);
        game.RequestPlayerTransfer(player, source, default, 0, 0);
        connection.Close();
        game.AdvanceTick();
        Assert.Same(moon, player.World);
        Assert.Null(player.PendingTransfer);
        game.PlayerManager.Remove(player);
        game.Destroy();
    }

    [Fact]
    public void FailedTargetPreflightLeavesSourceMembershipAndObserverStateIntact()
    {
        var (game, player, _, _) = CreateGame();
        var source = player.World;
        var moon = game.WorldManager.Create(ResourceKey.Parse("example:moon"));
        var id = player.Entity.NetworkId;
        var chunks = player.InterestChunks.ToArray();
        game.RequestPlayerTransfer(player, moon, default, 0, 0);
        moon.Destroy();
        Assert.Throws<InvalidOperationException>(() => game.AdvanceTick());
        Assert.Same(source, player.World);
        Assert.Same(player, Assert.Single(source.OnlinePlayers));
        Assert.Same(player.Entity, Assert.Single(source.Entities));
        Assert.Equal(id, Assert.Single(player.KnownEntities));
        Assert.True(player.InterestChunks.SetEquals(chunks));
        Assert.False(player.IsEnteringWorld);
        game.Destroy();
    }

    [Fact]
    public void DirectWorldEditsAreIncludedInTheCurrentTickOnly()
    {
        var (game, player, _, _) = CreateGame();
        var position = new BlockPos(8, 22, 22);
        Assert.Null(game.CreateUpdate(player));

        game.BeginTick();
        player.World.SetBlock(position, BuiltinBlocks.Stone.DefaultState);
        player.World.SetBlock(position, BuiltinBlocks.Air.DefaultState);

        game.AdvanceTick(advance: false);
        var changes = game.CreateUpdate(player)!.Changes;
        Assert.Equal(2, changes.Count);
        Assert.Equal(position, changes[0].Position);
        Assert.Same(BuiltinBlocks.Stone.DefaultState, changes[0].State);
        Assert.Equal(position, changes[1].Position);
        Assert.Same(BuiltinBlocks.Air.DefaultState, changes[1].State);

        player.World.SetBlock(position, BuiltinBlocks.Dirt.DefaultState);
        game.AdvanceTick(advance: false);
        var laterChanges = game.CreateUpdate(player)!.Changes;
        Assert.Equal(3, laterChanges.Count);
        Assert.Same(BuiltinBlocks.Dirt.DefaultState, laterChanges[2].State);
        Assert.Equal(2, changes.Count);

        game.BeginTick();
        game.AdvanceTick(advance: false);
        Assert.Null(game.CreateUpdate(player));
        Assert.Equal(2, changes.Count);
        Assert.Equal(3, laterChanges.Count);
        game.Destroy();
    }

    [Fact]
    public void LatestInputAdvancesMovementOnlyOnce()
    {
        var (game, player, initial, connection) = CreateGame();
        var update = Update(game, player,
        [
            new PlayerInputPacket(PlayerMove.FromAxes(1, 0), PlayerLook.FromAngles(-90, 0)),
            new PlayerInputPacket(PlayerMove.FromAxes(-1, 0))
        ]);

        Assert.Equal(initial.Tick + 1, update.Tick);
        var client = TestEntities.Open(initial);
        var start = client.Player.Position;
        client.Apply(update);
        Assert.Equal(0.4, player.Entity.Position.Z - start.Z, 8);
        Assert.Equal(start.Z + 6554d / 16384, client.Player.Position.Z);
        client.Destroy();
        Assert.False(connection.TryReceive(out _));
        game.Destroy();
    }

    [Fact]
    public void PlayerPoseWritesPreserveASnapshotThatClientsCanDecode()
    {
        var (game, player, initial, _) = CreateGame();
        var entity = player.Entity;
        entity.Position = new(8, 30, 24);
        entity.Yaw = -135;
        entity.Pitch = 89;

        Assert.Throws<ArgumentOutOfRangeException>(() => entity.Pitch = 89.5);
        Assert.Throws<ArgumentOutOfRangeException>(() => entity.Pitch = -90);
        Assert.Throws<ArgumentOutOfRangeException>(() => entity.Pitch = double.NaN);
        Assert.Throws<ArgumentOutOfRangeException>(() => entity.Yaw = double.PositiveInfinity);
        Assert.Throws<ArgumentOutOfRangeException>(() => entity.Position = new(double.NaN, 30, 24));

        var bytes = TcpFraming.Encode(ConnectionPhase.Play, game.CreateUpdate(player)!).Body;
        var update = Assert.IsType<WorldUpdatePacket>(PacketCodec.ReadClientbound(ConnectionPhase.Play, bytes.Span));
        var client = TestEntities.Open(initial);
        client.Apply(update);
        Assert.Equal(new Vector3D<double>(8, 30, 24), client.Player.Position);
        Assert.Equal((-135d, 89d), (client.Player.Yaw, client.Player.Pitch));
        client.Destroy();
        game.Destroy();
    }

    [Fact]
    public void DiagonalFlightUsesPitchAndStopsWithoutReplayingTheLastStep()
    {
        var (game, player, _, _) = CreateGame();
        var entity = player.Entity;
        var start = entity.Position;
        entity.Rotation = new(0, 1, 0, 0);
        Update(game, player,
        [
            new PlayerInputPacket(PlayerMove.FromAxes(1, 1)),
            new PlayerInputPacket(Look: PlayerLook.FromAngles(-90, 45))
        ]);

        var delta = entity.Position - start;
        Assert.Equal(new Quaternion<double>(0, 1, 0, 0), entity.Rotation);
        Assert.Equal(0.4, Math.Sqrt(Vector3D.Dot(delta, delta)), 8);
        Assert.True(delta.Y > 0);
        Assert.True(delta.X > 0);
        var current = entity.Position;
        game.BeginTick(paused: true);
        game.Apply(player, []);
        game.BeginTick();
        game.AdvanceTick();
        Assert.Equal(current, entity.Position);
        Assert.Equal(current, entity.PreviousPosition);
        game.Destroy();
    }

    [Fact]
    public void RepeatedClicksUseCapturedDirectionAndSeePriorEdits()
    {
        var (game, player, _, connection) = CreateGame();
        var world = player.World;
        var first = new BlockPos(8, 22, 22);
        var second = new BlockPos(8, 22, 21);
        world.SetBlock(first, BuiltinBlocks.Stone.DefaultState);
        world.SetBlock(second, BuiltinBlocks.Stone.DefaultState);
        var third = new BlockPos(10, 22, 24);
        world.SetBlock(third, BuiltinBlocks.Stone.DefaultState);

        var update = Update(game, player, [
            new PlayerInputPacket(Look: PlayerLook.FromAngles(-90, 0), Action: InteractionAction.Attack),
            new PlayerInputPacket(Action: InteractionAction.Attack),
            new PlayerInputPacket(Look: PlayerLook.FromAngles(0, 0), Action: InteractionAction.Attack),
            new PlayerInputPacket(Look: PlayerLook.FromAngles(90, 0))
        ]);

        var results = new[]
        {
            ReadResult(connection, BuiltinSoundEvents.BlockBreak),
            ReadResult(connection, BuiltinSoundEvents.BlockBreak),
            ReadResult(connection, BuiltinSoundEvents.BlockBreak)
        };
        Assert.Equal([first, second, third], results.Select(result => result.Result.Position));
        Assert.Equal(90, player.Entity.Yaw);
        Assert.All(results, result => Assert.True(result.Result.IsSuccess));
        Assert.False(connection.TryReceive(out _));
        Assert.Equal([first, second, third], update.Changes.Select(change => change.Position));
        Assert.True(world.GetBlock(first).IsAir);
        Assert.True(world.GetBlock(second).IsAir);
        game.Destroy();
    }

    [Fact]
    public void MixedInteractionsPreserveOrderAndIntermediateChanges()
    {
        var (game, player, _, connection) = CreateGame();
        var world = player.World;
        world.SetBlock(new BlockPos(8, 22, 22), BuiltinBlocks.Stone.DefaultState);

        var update = Update(game, player, [
            new PlayerInputPacket(Look: PlayerLook.FromAngles(-90, 0), Action: InteractionAction.Use),
            new PlayerInputPacket(Action: InteractionAction.Attack)
        ]);

        var placeSound = Assert.IsType<PlaySoundAtPacket>(connection.WaitForPacket(TimeSpan.Zero));
        var placed = Assert.IsType<InteractionResultPacket>(connection.WaitForPacket(TimeSpan.Zero));
        var breakSound = Assert.IsType<PlaySoundAtPacket>(connection.WaitForPacket(TimeSpan.Zero));
        var broken = Assert.IsType<InteractionResultPacket>(connection.WaitForPacket(TimeSpan.Zero));
        Assert.Equal(InteractionAction.Use, placed.Action);
        Assert.Equal(InteractionAction.Attack, broken.Action);
        Assert.True(placed.Result.IsSuccess);
        Assert.True(broken.Result.IsSuccess);
        Assert.Same(BuiltinSoundEvents.BlockPlace, placeSound.Sound);
        Assert.Same(BuiltinSoundEvents.BlockBreak, breakSound.Sound);
        Assert.Equal(placeSound.Position, breakSound.Position);
        Assert.False(connection.TryReceive(out _));
        Assert.Equal(2, update.Changes.Count);
        Assert.Equal(update.Changes[0].Position, update.Changes[1].Position);
        Assert.Same(BuiltinBlocks.Stone.DefaultState, update.Changes[0].State);
        Assert.True(update.Changes[1].State.IsAir);
        game.Destroy();
    }

    [Fact]
    public void InteractionUsesPositionBeforeThisRoundsMovement()
    {
        var (game, player, _, connection) = CreateGame();
        var world = player.World;
        var target = new BlockPos(8, 22, 18);
        world.SetBlock(target, BuiltinBlocks.Stone.DefaultState);

        var update = Update(game, player, [
            new PlayerInputPacket(PlayerMove.FromAxes(-1, 0), PlayerLook.FromAngles(-90, 0), InteractionAction.Attack)
        ]);

        Assert.True(ReadResult(connection, BuiltinSoundEvents.BlockBreak).Result.IsSuccess);
        Assert.Equal(target, Assert.Single(update.Changes).Position);
        Assert.Equal(24.4, player.Entity.Position.Z, 8);
        game.Destroy();
    }

    [Fact]
    public void InitialSnapshotMatchesCurrentWorldWhenPlayerJoinsLater()
    {
        var game = new ServerGame();
        Assert.Empty(game.WorldManager.DefaultWorld.Entities);
        game.BeginTick();
        game.AdvanceTick();
        var names = new PlayerNames();
        names.Reserve("Player");
        var connection = new InMemoryConnection();
        var session = new RemoteSession(connection, "Player", names);
        var player = game.PlayerManager.Add("Player", game.SpawnPlayerEntity(), session);
        game.InitializeInterest(player);
        var initial = game.CreateInitial(player);

        Assert.Equal(1L, initial.Tick);
        var client = TestEntities.Open(initial);
        Assert.Equal(player.Entity.Position, client.Player.Position);
        Assert.Equal((player.Entity.Yaw, player.Entity.Pitch), (client.Player.Yaw, client.Player.Pitch));
        client.Destroy();
        game.Destroy();
    }

    [Fact]
    public void InitialInterestIncludesExistingVerticalChunksAndExcludesOutsideChunks()
    {
        var game = new ServerGame();
        var world = game.WorldManager.DefaultWorld;
        world.SetBlock(new BlockPos(0, 32, 16), BuiltinBlocks.Stone.DefaultState);
        world.SetBlock(new BlockPos(0, 96, 16), BuiltinBlocks.Stone.DefaultState);
        world.SetBlock(new BlockPos(80, 0, 0), BuiltinBlocks.Stone.DefaultState);
        var names = new PlayerNames();
        names.Reserve("Player");
        var connection = new InMemoryConnection();
        var session = new RemoteSession(connection, "Player", names);
        var player = game.PlayerManager.Add("Player", game.SpawnPlayerEntity(), session);
        var chunkCount = world.Chunks.Count;

        game.InitializeInterest(player);
        var chunks = game.CaptureChunks(player).Select(chunk => chunk.Position).ToArray();

        Assert.Contains(new ChunkPos(0, 2, 1), chunks);
        Assert.DoesNotContain(new ChunkPos(0, 6, 1), chunks);
        Assert.DoesNotContain(new ChunkPos(5, 0, 0), chunks);
        Assert.Equal(chunkCount, world.Chunks.Count);
        game.Destroy();
    }

    [Fact]
    public void ChunkPriorityUsesThePlayerPositionWithinTheChunkAndBreaksTiesInItsFavor()
    {
        var (game, player, _, _) = CreateGame();
        player.Entity.Position = new(0, 8, 8);
        game.InitializeInterest(player);
        var first = game.CaptureChunks(player).Take(2).Select(chunk => chunk.Position);
        Assert.Equal([new ChunkPos(0, 0, 0), new ChunkPos(-1, 0, 0)], first);

        player.Entity.Position = new(15.5, 8, 8);
        var shifted = game.CaptureChunks(player).Take(2).Select(chunk => chunk.Position);
        Assert.Equal([new ChunkPos(0, 0, 0), new ChunkPos(1, 0, 0)], shifted);
        game.Destroy();
    }

    [Fact]
    public void RefreshInterestReturnsOnlyChunksCrossingTheBoundary()
    {
        var (game, player, _, _) = CreateGame();
        player.World.SetBlock(new BlockPos(0, 0, 96), BuiltinBlocks.Stone.DefaultState);
        player.Entity.Position = new(8, 22, 96);

        var interest = game.RefreshInterest(player);

        Assert.Contains(new ChunkPos(0, 0, 6), interest.Loaded.Select(chunk => chunk.Position));
        Assert.Contains(new ChunkPos(0, 0, 0), interest.Unloaded);
        Assert.DoesNotContain(new ChunkPos(0, 0, 6), interest.Unloaded);
        Assert.All(interest.Loaded, chunk => Assert.Contains(chunk.Position, player.InterestChunks));
        Assert.All(interest.Unloaded, position => Assert.DoesNotContain(position, player.InterestChunks));
        game.Destroy();
    }

    [Fact]
    public void PlayerUpdateFiltersChangesAndRemotePlayersOutsideInterest()
    {
        var (game, player, _, connection) = CreateGame();
        var names = new PlayerNames();
        names.Reserve("Remote");
        var session = new RemoteSession(new InMemoryConnection(), "Remote", names);
        var remote = game.PlayerManager.Add("Remote", game.SpawnPlayerEntity(), session).Entity;
        ServerEngine.PublishPlayUpdate(game, player);
        var first = Assert.IsType<WorldUpdatePacket>(connection.WaitForPacket(TimeSpan.Zero));
        Assert.Equal(remote.NetworkId, Assert.Single(first.Spawned).NetworkId);
        remote.Position = new(8, 22, -64);
        var inside = new BlockPos(0, 0, 0);
        var outside = new BlockPos(0, 0, -64);

        game.BeginTick();
        player.World.SetBlock(inside, BuiltinBlocks.Stone.DefaultState);
        player.World.SetBlock(outside, BuiltinBlocks.Dirt.DefaultState);
        game.AdvanceTick();
        var update = game.CreateUpdate(player);

        Assert.NotNull(update);
        Assert.Equal([inside], update.Changes.Select(change => change.Position));
        Assert.Equal(remote.NetworkId, Assert.Single(update.Removed));
        game.Destroy();
    }

    private static (ServerGame Game, Player Player, InitialWorldStatePacket Initial, InMemoryConnection Connection)
        CreateGame()
    {
        var game = new ServerGame();
        var (player, connection) = MultiplayerGameTests.CreatePlayer(game, "Player", out var initial);
        return (game, player, initial, connection);
    }

    private static WorldUpdatePacket Update(ServerGame game, Player player, IReadOnlyList<ServerboundPacket> packets)
    {
        game.BeginTick();
        game.Apply(player, packets);
        game.AdvanceTick();
        var update = game.CreateUpdate(player);
        Assert.NotNull(update);
        return update;
    }

    private static InteractionResultPacket ReadResult(InMemoryConnection connection, SoundEvent sound)
    {
        Assert.Same(sound, Assert.IsType<PlaySoundAtPacket>(connection.WaitForPacket(TimeSpan.Zero)).Sound);
        return Assert.IsType<InteractionResultPacket>(connection.WaitForPacket(TimeSpan.Zero));
    }
}