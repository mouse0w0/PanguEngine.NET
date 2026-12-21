using System.Reflection;
using PanguEngine.Audio;
using PanguEngine.Chat;
using PanguEngine.Client.World;
using PanguEngine.Network;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.Network.Packets.Serverbound;
using PanguEngine.Server;
using PanguEngine.Server.Game;
using PanguEngine.Tests.World.Entities;
using PanguEngine.World.Blocks;
using PanguEngine.World.Chunking;
using PanguEngine.World.Entities;
using PanguEngine.World.Interaction;
using Silk.NET.Maths;

namespace PanguEngine.Tests.Server;

public sealed class MultiplayerGameTests
{
    [Fact]
    public void PublicChatReachesEveryPlayerInTheGameWithTheAcceptedUsername()
    {
        var game = new ServerGame();
        var (alice, aliceConnection) = CreatePlayer(game, "Alice");
        var (_, bobConnection) = CreatePlayer(game, "Bob");
        var otherGame = new ServerGame();
        var (_, carolConnection) = CreatePlayer(otherGame, "Carol");

        game.BeginTick();
        game.Apply(alice, [new ChatInputPacket("你好")]);
        game.FinishTick();

        var message = Assert.IsType<ChatMessagePacket>(aliceConnection.WaitForPacket(TimeSpan.Zero)).Message;
        Assert.Equal(new ChatMessage(BuiltinMessageCategories.Public, "Alice: 你好"), message);
        Assert.Equal(message, Assert.IsType<ChatMessagePacket>(bobConnection.WaitForPacket(TimeSpan.Zero)).Message);
        Assert.False(aliceConnection.TryReceive(out _));
        Assert.False(bobConnection.TryReceive(out _));
        Assert.False(carolConnection.TryReceive(out _));
        game.Destroy();
        otherGame.Destroy();
    }

    [Fact]
    public void TeleportMovesOnlyTheRequesterAndRepliesPrivately()
    {
        var game = new ServerGame();
        var (alice, aliceConnection) = CreatePlayer(game, "Alice");
        var (bob, bobConnection) = CreatePlayer(game, "Bob");
        var bobPosition = bob.Entity.Position;
        var heldItem = alice.Entity.HeldItem;
        var target = new Vector3D<double>(1.5, 30, -2);

        game.BeginTick();
        game.Apply(alice, [new InputStatePacket(1, 1, 45, 10), new ChatInputPacket("/tp 1.5 30 -2")]);
        var update = game.FinishTick();

        Assert.Equal(target, alice.Entity.Position);
        Assert.Equal(target, alice.Entity.PreviousPosition);
        Assert.Equal((45d, 10d), (alice.Entity.Yaw, alice.Entity.Pitch));
        Assert.Equal((0d, 0d), (alice.Entity.MoveForward, alice.Entity.MoveRight));
        Assert.Same(heldItem, alice.Entity.HeldItem);
        Assert.Equal(target, update.Players.Single(state => state.NetworkId == alice.Entity.NetworkId).Pose.Position);
        Assert.Equal(bobPosition, bob.Entity.Position);
        var teleport = Assert.IsType<EntityTeleportPacket>(aliceConnection.WaitForPacket(TimeSpan.Zero));
        Assert.Equal(new EntityTeleportPacket(alice.Entity.NetworkId, target), teleport);
        Assert.Equal(teleport, Assert.IsType<EntityTeleportPacket>(bobConnection.WaitForPacket(TimeSpan.Zero)));
        var response = Assert.IsType<ChatMessagePacket>(aliceConnection.WaitForPacket(TimeSpan.Zero)).Message;
        Assert.Equal(BuiltinMessageCategories.Command, response.Category);
        Assert.DoesNotContain("/tp 1.5 30 -2", response.Text);
        Assert.False(aliceConnection.TryReceive(out _));
        Assert.False(bobConnection.TryReceive(out _));

        game.BeginTick();
        game.Apply(alice, [new InputStatePacket(1, 0, 45, 10)]);
        game.FinishTick();
        Assert.Equal(target, alice.Entity.PreviousPosition);
        Assert.NotEqual(target, alice.Entity.Position);
        game.Destroy();
    }

    [Theory]
    [InlineData("/unknown")]
    [InlineData("/tp 1 2")]
    [InlineData("/tp 1 2 3 4")]
    [InlineData("/tp ~1 2 3")]
    [InlineData("/tp a 2 3")]
    [InlineData("/tp 1 NaN 3")]
    [InlineData("/tp 1 Infinity 3")]
    [InlineData("/tp 1 2 2147483648")]
    [InlineData("/tp -2147483649 2 3")]
    public void InvalidCommandDoesNotMovePlayersOrBroadcastResponse(string input)
    {
        var game = new ServerGame();
        var (alice, aliceConnection) = CreatePlayer(game, "Alice");
        var (_, bobConnection) = CreatePlayer(game, "Bob");
        game.BeginTick();
        game.Apply(alice, [new InputStatePacket(1, 0, 45, 10)]);
        var position = (alice.Entity.PreviousPosition, alice.Entity.Position);
        var rotation = (alice.Entity.Yaw, alice.Entity.Pitch);
        var intent = (alice.Entity.MoveForward, alice.Entity.MoveRight);
        game.Apply(alice, [new ChatInputPacket(input)]);
        game.FinishTick(advance: false);

        Assert.Equal(position, (alice.Entity.PreviousPosition, alice.Entity.Position));
        Assert.Equal(rotation, (alice.Entity.Yaw, alice.Entity.Pitch));
        Assert.Equal(intent, (alice.Entity.MoveForward, alice.Entity.MoveRight));
        Assert.Equal(BuiltinMessageCategories.Command,
            Assert.IsType<ChatMessagePacket>(aliceConnection.WaitForPacket(TimeSpan.Zero)).Message.Category);
        Assert.False(aliceConnection.TryReceive(out _));
        Assert.False(bobConnection.TryReceive(out _));
        game.Destroy();
    }

    [Fact]
    public void SeparatePlayersMoveWithinOneWorldStepAndLeaveIndependently()
    {
        var game = new ServerGame();
        var (first, _) = CreatePlayer(game, "Alice");
        var (second, _) = CreatePlayer(game, "Bob");
        var before = game.CreateInitial(first).Player.Position;
        game.BeginTick();
        game.Apply(first, [new InputStatePacket(1, 0, -90, 0)]);
        game.Apply(second, [new InputStatePacket(-1, 0, -90, 0)]);
        var update = game.FinishTick();
        Assert.Equal(1L, update.Tick);
        Assert.Equal(before.Z - 0.4, update.Players.Single(p => p.NetworkId == first.Entity.NetworkId).Pose.Position.Z,
            8);
        Assert.Equal(before.Z + 0.4, update.Players.Single(p => p.NetworkId == second.Entity.NetworkId).Pose.Position.Z,
            8);
        game.PlayerManager.Remove(first);
        Assert.False(first.Entity.IsInWorld);
        Assert.Equal(second.Entity.NetworkId, Assert.Single(game.FinishTick(false).Players).NetworkId);
        game.Destroy();
    }

    [Fact]
    public void RejoiningAtIdWrapReplacesTheOldReplicaInsteadOfMovingIt()
    {
        var game = new ServerGame();
        var (leaving, _) = CreatePlayer(game, "Alice");
        var (viewer, connection) = CreatePlayer(game, "Bob");
        var world = new ClientWorld();
        world.ApplyInitial(game.CreateInitial(viewer));
        var oldId = leaving.Entity.NetworkId;
        Assert.True(world.Entities.TryGetEntity(oldId, out var original));

        game.BeginTick();
        game.PlayerManager.Remove(leaving);
        typeof(EntityManager).GetField("_nextNetworkId", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(game.World.Entities, oldId);
        var (arriving, _) = CreatePlayer(game, "Carol");
        game.AdvanceTick();
        ServerEngine.PublishPlayUpdate(game, viewer);
        world.Apply(Assert.IsType<WorldUpdatePacket>(connection.WaitForPacket(TimeSpan.Zero)));

        Assert.False(original!.IsInWorld);
        Assert.True(world.Entities.TryGetEntity(arriving.Entity.NetworkId, out var replacement));
        Assert.NotSame(original, replacement);
        world.Destroy();
        game.Destroy();
    }

    [Fact]
    public void ExtremeFiniteYawDoesNotPoisonMovementOrInteraction()
    {
        var game = new ServerGame();
        var (player, _) = CreatePlayer(game, "Alice");
        game.BeginTick();
        game.Apply(player,
        [
            new InputStatePacket(1, 0, 1e308, 0),
            new InteractionPacket(InteractionAction.Attack, 1e308, 0)
        ]);
        var position = Assert.Single(game.FinishTick().Players).Pose.Position;
        Assert.True(double.IsFinite(position.X) && double.IsFinite(position.Y) && double.IsFinite(position.Z));
        game.Destroy();
    }

    [Fact]
    public void WorldSoundUsesTheSourcePositionAndOnlyReachesNearbyPlayersInThatWorld()
    {
        var game = new ServerGame();
        var (first, firstConnection) = CreatePlayer(game, "Alice");
        var (second, secondConnection) = CreatePlayer(game, "Bob");
        var otherGame = new ServerGame();
        var (other, otherConnection) = CreatePlayer(otherGame, "Carol");
        var definition = new SoundEvent(BuiltinSoundCategories.SoundEffects,
            broadcastDistance: 24, maxDistance: 4);
        var source = new Vector3D<double>(100, 22, 24);
        var boundary = new Vector3D<double>(124, 22, 24);
        first.Entity.Position = boundary;
        second.Entity.Position = source;
        other.Entity.Position = source;

        game.World.PlaySoundAt(definition, source, volume: 0.25f, pitch: 1.5f);

        var sound = Assert.IsType<PlaySoundAtPacket>(firstConnection.WaitForPacket(TimeSpan.Zero));
        Assert.Same(sound, Assert.IsType<PlaySoundAtPacket>(secondConnection.WaitForPacket(TimeSpan.Zero)));
        Assert.Same(definition, sound.Sound);
        Assert.Equal(source, sound.Position);
        Assert.Equal(0.25f, sound.Volume);
        Assert.Equal(1.5f, sound.Pitch);
        Assert.False(firstConnection.TryReceive(out _));
        Assert.False(secondConnection.TryReceive(out _));
        Assert.False(otherConnection.TryReceive(out _));

        var outside = new Vector3D<double>(100, 46.01, 24);
        first.Entity.Position = outside;
        game.World.PlaySoundAt(definition, source, volume: 4);
        Assert.False(firstConnection.TryReceive(out _));
        Assert.IsType<PlaySoundAtPacket>(secondConnection.WaitForPacket(TimeSpan.Zero));

        game.PlayerManager.Remove(first);
        game.World.PlaySoundAt(definition, new(100, 34, 24));
        Assert.False(firstConnection.TryReceive(out _));
        Assert.IsType<PlaySoundAtPacket>(secondConnection.WaitForPacket(TimeSpan.Zero));
        game.Destroy();
        otherGame.Destroy();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PlayerSoundOnlyReachesTheSelectedPlayer(bool spatial)
    {
        var game = new ServerGame();
        var (first, firstConnection) = CreatePlayer(game, "Alice");
        var (_, secondConnection) = CreatePlayer(game, "Bob");

        if (spatial)
            first.PlaySoundAt(BuiltinSoundEvents.BlockPlace, Vector3D<double>.Zero, 0.5f, 1.25f);
        else
            first.PlaySound(BuiltinSoundEvents.BlockPlace, 0.5f, 1.25f);

        var packet = firstConnection.WaitForPacket(TimeSpan.Zero);
        if (spatial)
        {
            var sound = Assert.IsType<PlaySoundAtPacket>(packet);
            Assert.Same(BuiltinSoundEvents.BlockPlace, sound.Sound);
            Assert.Equal(Vector3D<double>.Zero, sound.Position);
            Assert.Equal(0.5f, sound.Volume);
            Assert.Equal(1.25f, sound.Pitch);
        }
        else
        {
            var sound = Assert.IsType<PlaySoundPacket>(packet);
            Assert.Same(BuiltinSoundEvents.BlockPlace, sound.Sound);
            Assert.Equal(0.5f, sound.Volume);
            Assert.Equal(1.25f, sound.Pitch);
        }

        Assert.False(firstConnection.TryReceive(out _));
        Assert.False(secondConnection.TryReceive(out _));
        game.Destroy();
    }

    [Fact]
    public void ZeroBroadcastDistanceOnlyIncludesPlayersAtTheSource()
    {
        var game = new ServerGame();
        var (first, firstConnection) = CreatePlayer(game, "Alice");
        var (second, secondConnection) = CreatePlayer(game, "Bob");
        var source = new Vector3D<double>(0, 22, 24);
        var outside = new Vector3D<double>(1e-200, 22, 24);
        first.Entity.Position = source;
        second.Entity.Position = outside;
        var sound = new SoundEvent(BuiltinSoundCategories.SoundEffects, broadcastDistance: 0);

        game.World.PlaySoundAt(sound, source);

        Assert.IsType<PlaySoundAtPacket>(firstConnection.WaitForPacket(TimeSpan.Zero));
        Assert.False(secondConnection.TryReceive(out _));
        game.Destroy();
    }

    [Fact]
    public void PlayersShareOrderedEditsButKeepTheirOwnOperationResults()
    {
        var game = new ServerGame();
        var target = new BlockPos(8, 22, 22);
        game.World.SetBlock(target, BuiltinBlocks.Stone.DefaultState);
        var (first, firstConnection) = CreatePlayer(game, "Alice");
        var (second, secondConnection) = CreatePlayer(game, "Bob");
        game.BeginTick();
        game.Apply(first, [new InteractionPacket(InteractionAction.Attack, -90, 0)]);
        game.Apply(second, [new InteractionPacket(InteractionAction.Attack, -90, 0)]);
        var firstSound = Assert.IsType<PlaySoundAtPacket>(firstConnection.WaitForPacket(TimeSpan.Zero));
        Assert.Same(BuiltinSoundEvents.BlockBreak, firstSound.Sound);
        Assert.Equal(new Vector3D<double>(8.5, 22.5, 22.5), firstSound.Position);
        Assert.Equal(InteractionStatus.Success,
            Assert.IsType<InteractionResultPacket>(firstConnection.WaitForPacket(TimeSpan.Zero)).Result.Status);
        Assert.Same(firstSound, Assert.IsType<PlaySoundAtPacket>(secondConnection.WaitForPacket(TimeSpan.Zero)));
        Assert.Equal(InteractionStatus.NoHit,
            Assert.IsType<InteractionResultPacket>(secondConnection.WaitForPacket(TimeSpan.Zero)).Result.Status);
        Assert.False(firstConnection.TryReceive(out _));
        Assert.False(secondConnection.TryReceive(out _));
        var update = game.FinishTick();
        Assert.Equal(target, Assert.Single(update.Changes).Position);
        CreatePlayer(game, "Carol");
        var chunk = game.CaptureChunks(first).Single(c => c.Position == new ChunkPos(0, 1, 1));
        var index = 8 | (6 << Chunk.BitsX) | (6 << (Chunk.BitsX + Chunk.BitsZ));
        Assert.True(chunk.GetBlock(index).IsAir);
        Assert.Equal(3, game.CreateInitial(first).Players.Count);
        game.Destroy();
    }

    [Fact]
    public void InvalidTeleportOfAnUnknownEntityDoesNotMoveItOrNotifyPlayers()
    {
        var game = new ServerGame();
        var (_, observer) = CreatePlayer(game, "Alice");
        var entity = game.World.Entities.Spawn(EntityManagerTests.ProbeType.Create());
        entity.Position = new(1, 2, 3);

        Assert.Throws<ArgumentOutOfRangeException>(() => entity.Teleport(new(1, double.NaN, 3)));

        Assert.Equal(new Vector3D<double>(1, 2, 3), entity.Position);
        Assert.Equal(Vector3D<double>.Zero, entity.PreviousPosition);
        Assert.False(observer.TryReceive(out _));
        game.Destroy();
    }

    [Fact]
    public void TeleportReachesOnlyThisWorldBeforeTheNextMovementSnapshot()
    {
        var game = new ServerGame();
        var (player, self) = CreatePlayer(game, "Alice");
        var (_, observer) = CreatePlayer(game, "Bob");
        var other = new ServerGame();
        var (_, elsewhere) = CreatePlayer(other, "Carol");
        var target = new Vector3D<double>(10, 22, 24);

        game.BeginTick();
        game.Apply(player, [new InputStatePacket(1, 0, -90, 0)]);
        player.Entity.Teleport(target);
        Assert.Equal(target, player.Entity.PreviousPosition);
        game.AdvanceTick();
        ServerEngine.PublishPlayUpdate(game, player);

        var teleport = new EntityTeleportPacket(player.Entity.NetworkId, target);
        Assert.Equal(teleport, self.WaitForPacket(TimeSpan.Zero));
        Assert.Equal(teleport, observer.WaitForPacket(TimeSpan.Zero));
        var update = Assert.IsType<WorldUpdatePacket>(self.WaitForPacket(TimeSpan.Zero));
        var state = update.Players.Single(state => state.NetworkId == player.Entity.NetworkId);
        Assert.Equal(target.Z - 0.4, state.Pose.Position.Z, 8);
        Assert.False(observer.TryReceive(out _));
        Assert.False(elsewhere.TryReceive(out _));
        game.Destroy();
        other.Destroy();
    }

    [Theory]
    [InlineData(34359738368d, 22, 24)]
    [InlineData(8, -34359738369d, 24)]
    [InlineData(8, 22, double.MaxValue)]
    public void PlayerOutsideChunkCoordinatesKeepsSelfAndRegainsInterestOnReturn(double x, double y, double z)
    {
        var game = new ServerGame();
        var (traveler, _) = CreatePlayer(game, "Alice");
        var (observer, _) = CreatePlayer(game, "Bob");
        var start = traveler.Entity.Position;
        var originalChunks = traveler.InterestChunks.ToArray();
        Assert.NotEmpty(originalChunks);

        game.BeginTick();
        traveler.Entity.Teleport(new(x, y, z));
        game.World.SetBlock(new BlockPos(0, 0, 0), BuiltinBlocks.Dirt.DefaultState);
        game.AdvanceTick();

        var departure = game.RefreshInterest(traveler);
        Assert.Equal(originalChunks.Length, departure.Unloaded.Count);
        Assert.Empty(departure.Loaded);
        Assert.Empty(traveler.InterestChunks);
        var update = game.CreateUpdate(traveler);
        Assert.Empty(update.Changes);
        var self = Assert.Single(update.Players);
        Assert.Equal(traveler.Entity.NetworkId, self.NetworkId);
        Assert.Equal(traveler.Entity.Position, self.Pose.Position);
        Assert.Equal(observer.Entity.NetworkId, Assert.Single(game.CreateUpdate(observer).Players).NetworkId);

        game.InitializeInterest(traveler);
        Assert.Empty(game.CaptureChunks(traveler));
        Assert.Equal(self, Assert.Single(game.CreateInitial(traveler).Players));
        traveler.Entity.Position = start;
        var arrival = game.RefreshInterest(traveler);
        Assert.Empty(arrival.Unloaded);
        Assert.Equal(originalChunks.Length, arrival.Loaded.Count);
        Assert.True(traveler.InterestChunks.SetEquals(originalChunks));
        Assert.Equal(2, game.CreateUpdate(traveler).Players.Count);
        game.Destroy();
    }

    [Fact]
    public void ServerWorldCapturesDistinctBlockChangeChunksPerTick()
    {
        var game = new ServerGame();
        var first = new BlockPos(8, 16, 40);
        var second = new BlockPos(8, 16, 56);

        game.BeginTick();
        game.World.SetBlock(first, BuiltinBlocks.Stone.DefaultState);
        game.World.SetBlock(first, BuiltinBlocks.Dirt.DefaultState);
        game.World.SetBlock(second, BuiltinBlocks.Stone.DefaultState);
        Assert.True(game.World.ChunksAddedByBlockChange.SetEquals([first.ToChunkPos(), second.ToChunkPos()]));

        game.BeginTick();
        game.World.SetBlock(second, BuiltinBlocks.Dirt.DefaultState);
        Assert.Empty(game.World.ChunksAddedByBlockChange);
        game.Destroy();
    }

    [Fact]
    public void IncrementalChunkIsSubscribedSeparatelyForEachObserver()
    {
        var game = new ServerGame();
        var (alice, aliceConnection) = CreatePlayer(game, "Alice");
        var (bob, bobConnection) = CreatePlayer(game, "Bob");
        var direct = new BlockPos(8, 16, 40);
        var incremental = new BlockPos(8, 16, 56);

        game.BeginTick();
        game.World.Chunks.SetBlock(direct, BuiltinBlocks.Stone.DefaultState);
        game.World.SetBlock(incremental, BuiltinBlocks.Stone.DefaultState);
        game.AdvanceTick();
        Assert.Equal(incremental.ToChunkPos(), Assert.Single(game.World.ChunksAddedByBlockChange));
        ServerEngine.PublishPlayUpdate(game, alice);

        var update = Assert.IsType<WorldUpdatePacket>(aliceConnection.WaitForPacket(TimeSpan.Zero));
        Assert.Equal(incremental, Assert.Single(update.Changes).Position);
        Assert.Contains(incremental.ToChunkPos(), alice.InterestChunks);
        Assert.DoesNotContain(direct.ToChunkPos(), alice.InterestChunks);
        Assert.DoesNotContain(incremental.ToChunkPos(), bob.InterestChunks);

        ServerEngine.PublishPlayUpdate(game, bob);
        var bobUpdate = Assert.IsType<WorldUpdatePacket>(bobConnection.WaitForPacket(TimeSpan.Zero));
        Assert.Equal(incremental, Assert.Single(bobUpdate.Changes).Position);
        Assert.Contains(incremental.ToChunkPos(), bob.InterestChunks);
        Assert.DoesNotContain(direct.ToChunkPos(), bob.InterestChunks);

        game.BeginTick();
        alice.Entity.Position = new(8, 22, 40);
        game.AdvanceTick();
        var interest = game.RefreshInterest(alice);
        Assert.Contains(interest.Loaded, packet => packet.Position == direct.ToChunkPos());
        Assert.DoesNotContain(interest.Loaded, packet => packet.Position == incremental.ToChunkPos());
        game.Destroy();
    }

    [Fact]
    public void IncrementalChunksFromOneUpdateAreUnloadedWhenPlayerTeleportsOutOfRange()
    {
        var game = new ServerGame();
        var (player, connection) = CreatePlayer(game, "Alice");
        var (outside, outsideConnection) = CreatePlayer(game, "Bob");
        outside.Entity.Position = new(8, 22, -160);
        game.RefreshInterest(outside);
        var world = new ClientWorld();
        world.ApplyInitial(game.CreateInitial(player));
        BlockPos[] targets = [new(8, 16, 40), new(8, 16, 56)];
        foreach (var target in targets)
            Assert.False(game.World.Chunks.TryGetChunk(target.ToChunkPos(), out _));

        game.BeginTick();
        foreach (var target in targets)
            game.World.SetBlock(target, BuiltinBlocks.Stone.DefaultState);
        game.AdvanceTick();
        ServerEngine.PublishPlayUpdate(game, player);
        ServerEngine.PublishPlayUpdate(game, outside);

        world.Apply(Assert.IsType<WorldUpdatePacket>(connection.WaitForPacket(TimeSpan.Zero)));
        Assert.Empty(Assert.IsType<WorldUpdatePacket>(outsideConnection.WaitForPacket(TimeSpan.Zero)).Changes);
        foreach (var target in targets)
        {
            Assert.Same(BuiltinBlocks.Stone.DefaultState, world.GetBlock(target));
            Assert.Contains(target.ToChunkPos(), player.InterestChunks);
            Assert.DoesNotContain(target.ToChunkPos(), outside.InterestChunks);
        }

        game.BeginTick();
        player.Entity.Teleport(new(8, 22, 256));
        game.AdvanceTick();
        ServerEngine.PublishPlayUpdate(game, player);

        world.ApplyTeleport(Assert.IsType<EntityTeleportPacket>(connection.WaitForPacket(TimeSpan.Zero)));
        world.ApplyChunkUnload(Assert.IsType<ChunkUnloadPacket>(connection.WaitForPacket(TimeSpan.Zero)));
        foreach (var target in targets)
            Assert.False(world.Chunks.TryGetChunk(target.ToChunkPos(), out _));
        world.Destroy();
        game.Destroy();
    }

    [Fact]
    public void PlayerUpdatesOnlyContainTheirInterestArea()
    {
        var game = new ServerGame();
        var (first, _) = CreatePlayer(game, "Alice");
        var (second, _) = CreatePlayer(game, "Bob");
        var outsideFirst = new Vector3D<double>(8, 22, -160);
        second.Entity.Position = outsideFirst;
        game.RefreshInterest(second);

        game.BeginTick();
        var firstChange = new BlockPos(0, 0, 0);
        var secondChange = new BlockPos(0, 0, -160);
        game.World.SetBlock(firstChange, BuiltinBlocks.Stone.DefaultState);
        game.World.SetBlock(secondChange, BuiltinBlocks.Dirt.DefaultState);
        game.FinishTick();

        var firstUpdate = game.CreateUpdate(first);
        var secondUpdate = game.CreateUpdate(second);
        Assert.Equal([firstChange], firstUpdate.Changes.Select(change => change.Position));
        Assert.Equal([secondChange], secondUpdate.Changes.Select(change => change.Position));
        Assert.DoesNotContain(firstUpdate.Players, state => state.NetworkId == second.Entity.NetworkId);
        Assert.DoesNotContain(secondUpdate.Players, state => state.NetworkId == first.Entity.NetworkId);
        game.Destroy();
    }

    private static (Player Player, InMemoryConnection Connection) CreatePlayer(ServerGame game, string username)
    {
        var names = new PlayerNames();
        names.Reserve(username);
        var connection = new InMemoryConnection();
        var session = new RemoteSession(connection, username, names);
        session.EnableCustomPackets();
        var player = game.PlayerManager.Add(username, game.SpawnPlayerEntity(), session);
        game.InitializeInterest(player);
        return (player, connection);
    }
}