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
        game.AdvanceTick();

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
        game.Apply(alice,
        [
            new PlayerInputPacket(PlayerMove.FromAxes(1, 1), PlayerLook.FromAngles(45, 10)),
            new ChatInputPacket("/tp 1.5 30 -2")
        ]);
        game.AdvanceTick();
        var update = game.CreateUpdate(alice);

        Assert.Equal(target, alice.Entity.Position);
        Assert.Equal(target, alice.Entity.PreviousPosition);
        Assert.Equal((45d, 10d), (alice.Entity.Yaw, alice.Entity.Pitch));
        Assert.Equal((0d, 0d), (alice.Entity.MoveForward, alice.Entity.MoveRight));
        Assert.Same(heldItem, alice.Entity.HeldItem);
        Assert.Equal(5, Assert.Single(update.Deltas).Fields.Span[0]);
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
        game.Apply(alice, [new PlayerInputPacket(PlayerMove.FromAxes(1, 0), PlayerLook.FromAngles(45, 10))]);
        game.AdvanceTick();
        Assert.Equal(target, alice.Entity.PreviousPosition);
        Assert.NotEqual(target, alice.Entity.Position);
        game.Destroy();
    }

    [Fact]
    public void TeleportWithLookPublishesTheEffectiveAnglesAndDiscardsInFlightInput()
    {
        var game = new ServerGame();
        var (player, self) = CreatePlayer(game, "Alice");
        var (other, observer) = CreatePlayer(game, "Bob");
        var entity = player.Entity;
        var input = new PlayerInputPacket(PlayerMove.FromAxes(1, 1), PlayerLook.FromAngles(45, 10));

        game.BeginTick();
        Assert.True(self.TrySend(input));
        Assert.True(self.TrySend(new ChatInputPacket("/tp 1 20 3 1e10 -20.1")));
        Assert.True(self.TrySend(input with { Action = InteractionAction.Pick }));
        Assert.True(player.Session.TryReceiveBatch(out var requests));
        game.Apply(player, requests);
        game.AdvanceTick();

        var look = PlayerLook.FromAngles(-80, -20.1);
        var expected = new EntityTeleportPacket(entity.NetworkId, new(1, 20, 3), look);
        var teleport = Assert.IsType<EntityTeleportPacket>(self.WaitForPacket(TimeSpan.Zero));
        Assert.NotEqual(0u, teleport.TeleportId);
        Assert.Equal(expected with { TeleportId = teleport.TeleportId }, teleport);
        Assert.Equal(expected, observer.WaitForPacket(TimeSpan.Zero));
        Assert.IsType<ChatMessagePacket>(self.WaitForPacket(TimeSpan.Zero));
        Assert.False(self.TryReceive(out _));
        Assert.False(observer.TryReceive(out _));
        Assert.Equal((expected.Position, expected.Position), (entity.PreviousPosition, entity.Position));
        Assert.Equal((look.Yaw, look.Pitch), (entity.Yaw, entity.Pitch));
        Assert.Equal((0d, 0d), (entity.MoveForward, entity.MoveRight));
        Assert.Empty(game.CreateUpdate(player).Deltas);

        var confirmation = new TeleportConfirmPacket(teleport.TeleportId);
        game.Apply(other, [confirmation, input]);
        Assert.Equal(45, other.Entity.Yaw);
        Assert.True(self.TrySend(new PlayerInputPacket(Action: InteractionAction.Pick)));
        Assert.True(self.TrySend(confirmation));
        Assert.True(self.TrySend(input));
        Assert.True(player.Session.TryReceiveBatch(out var resumed));
        game.Apply(player, resumed);
        Assert.False(self.TryReceive(out _));
        Assert.Equal((45d, 10d), (entity.Yaw, entity.Pitch));
        Assert.Equal((1d, 1d), (entity.MoveForward, entity.MoveRight));
        game.Destroy();
    }

    [Fact]
    public void OnlyTheLatestTeleportConfirmationReleasesInputEvenAfterAPositionOnlyTeleport()
    {
        var game = new ServerGame();
        var (player, connection) = CreatePlayer(game, "Alice");
        var input = new PlayerInputPacket(Look: PlayerLook.FromAngles(45, 10));
        game.Apply(player,
        [
            new ChatInputPacket("/tp 1 2 3 180 -89"),
            new ChatInputPacket("/tp 4 5 6 539.99999999 -89")
        ]);
        var first = Assert.IsType<EntityTeleportPacket>(connection.WaitForPacket(TimeSpan.Zero));
        Assert.IsType<ChatMessagePacket>(connection.WaitForPacket(TimeSpan.Zero));
        var second = Assert.IsType<EntityTeleportPacket>(connection.WaitForPacket(TimeSpan.Zero));
        Assert.IsType<ChatMessagePacket>(connection.WaitForPacket(TimeSpan.Zero));
        Assert.NotEqual(0u, first.TeleportId);
        Assert.Equal(first.TeleportId + 1, second.TeleportId);
        Assert.Equal(first.Look, second.Look);

        game.Apply(player,
        [
            new TeleportConfirmPacket(first.TeleportId),
            new ChatInputPacket("/tp 0 0 0 0 89.000000001"),
            input
        ]);
        var error = Assert.IsType<ChatMessagePacket>(connection.WaitForPacket(TimeSpan.Zero));
        Assert.Contains("Pitch", error.Message.Text);
        Assert.Equal(second.Position, player.Entity.Position);
        Assert.Equal((-180d, -89d), (player.Entity.Yaw, player.Entity.Pitch));

        game.Apply(player, [new ChatInputPacket("/tp 7 8 9"), input]);
        var positionOnly = Assert.IsType<EntityTeleportPacket>(connection.WaitForPacket(TimeSpan.Zero));
        Assert.Null(positionOnly.Look);
        Assert.Equal((-180d, -89d), (player.Entity.Yaw, player.Entity.Pitch));
        game.Apply(player, [new TeleportConfirmPacket(second.TeleportId), input]);
        Assert.Equal((45d, 10d), (player.Entity.Yaw, player.Entity.Pitch));
        game.Destroy();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TeleportConfirmationOnlyReleasesLaterInputInPlayAndShutdown(bool shutdown)
    {
        var game = new ServerGame();
        var (player, connection) = CreatePlayer(game, "Alice");
        player.Entity.Teleport(player.Entity.Position, 90, 89);
        var teleport = Assert.IsType<EntityTeleportPacket>(connection.WaitForPacket(TimeSpan.Zero));
        var stale = new PlayerInputPacket(PlayerMove.FromAxes(0, 1), PlayerLook.FromAngles(-90, 0),
            InteractionAction.Attack);
        var current = new PlayerInputPacket(PlayerMove.FromAxes(1, 0), PlayerLook.FromAngles(45, 10),
            InteractionAction.Pick);

        game.Apply(player, [stale, new TeleportConfirmPacket(teleport.TeleportId), current], shutdown);

        Assert.Equal((45d, 10d), (player.Entity.Yaw, player.Entity.Pitch));
        Assert.Equal((1d, 0d), (player.Entity.MoveForward, player.Entity.MoveRight));
        var result = Assert.IsType<InteractionResultPacket>(connection.WaitForPacket(TimeSpan.Zero));
        Assert.Equal(InteractionAction.Pick, result.Action);
        Assert.False(connection.TryReceive(out _));
        game.Destroy();
    }

    [Theory]
    [InlineData("/unknown", "Unknown command.")]
    [InlineData("/tp 1 2", "Expected 3 or 5 arguments.")]
    [InlineData("/tp 1 2 3 4", "Expected 3 or 5 arguments.")]
    [InlineData("/tp 1 2 3 4 5 6", "Expected 3 or 5 arguments.")]
    [InlineData("/tp ~1 2 3", "Invalid world coordinates.")]
    [InlineData("/tp a 2 3", "Invalid world coordinates.")]
    [InlineData("/tp 1 NaN 3", "Invalid world coordinates.")]
    [InlineData("/tp 1 Infinity 3", "Invalid world coordinates.")]
    [InlineData("/tp 1 2 2147483648", "Invalid world coordinates.")]
    [InlineData("/tp -2147483649 2 3", "Invalid world coordinates.")]
    [InlineData("/tp 1 2 3 a 0", "Yaw")]
    [InlineData("/tp 1 2 3 Infinity 0", "Yaw")]
    [InlineData("/tp 1 2 3 90 a", "Pitch")]
    [InlineData("/tp 1 2 3 90 NaN", "Pitch")]
    [InlineData("/tp 1 2 3 90 -90", "Pitch")]
    [InlineData("/tp 1 2 3 90 89.000000001", "Pitch")]
    public void InvalidCommandDoesNotMovePlayersOrBroadcastResponse(string input, string error)
    {
        var game = new ServerGame();
        var (alice, aliceConnection) = CreatePlayer(game, "Alice");
        var (_, bobConnection) = CreatePlayer(game, "Bob");
        var entity = alice.Entity;
        game.BeginTick();
        entity.Position = new(8.5, 22, 24);
        entity.Rotation = new(0, 1, 0, 0);
        game.Apply(alice, [new PlayerInputPacket(PlayerMove.FromAxes(1, 0), PlayerLook.FromAngles(45, 10))]);
        var position = (entity.PreviousPosition, entity.Position);
        var rotation = (entity.Rotation, entity.Yaw, entity.Pitch);
        var intent = (entity.MoveForward, entity.MoveRight);
        var pending = Assert.Single(game.CreateUpdate(alice).Deltas).Fields.ToArray();

        game.Apply(alice, [new ChatInputPacket(input)]);
        game.AdvanceTick(advance: false);

        Assert.Equal(position, (entity.PreviousPosition, entity.Position));
        Assert.Equal(rotation, (entity.Rotation, entity.Yaw, entity.Pitch));
        Assert.Equal(intent, (entity.MoveForward, entity.MoveRight));
        Assert.Equal(pending, Assert.Single(game.CreateUpdate(alice).Deltas).Fields.ToArray());
        Assert.False(alice.IsAwaitingTeleport);
        var reply = Assert.IsType<ChatMessagePacket>(aliceConnection.WaitForPacket(TimeSpan.Zero)).Message;
        Assert.Equal(BuiltinMessageCategories.Command, reply.Category);
        Assert.StartsWith(error, reply.Text);
        if (input != "/unknown")
            Assert.Contains("Usage: /tp <x> <y> <z> or /tp <x> <y> <z> <yaw> <pitch>", reply.Text);
        Assert.False(aliceConnection.TryReceive(out _));
        Assert.False(bobConnection.TryReceive(out _));
        game.Destroy();
    }

    [Fact]
    public void SeparatePlayersMoveWithinOneWorldStepAndLeaveIndependently()
    {
        var game = new ServerGame();
        var (first, _) = CreatePlayer(game, "Alice");
        var (second, _) = CreatePlayer(game, "Bob", out var initial);
        var world = TestEntities.Open(initial);
        var before = first.Entity.Position;
        game.BeginTick();
        game.Apply(first, [new PlayerInputPacket(PlayerMove.FromAxes(1, 0), PlayerLook.FromAngles(-90, 0))]);
        game.Apply(second, [new PlayerInputPacket(PlayerMove.FromAxes(-1, 0), PlayerLook.FromAngles(-90, 0))]);
        game.AdvanceTick();
        var update = game.CreateUpdate(second);
        Assert.Equal(1L, update.Tick);
        world.Apply(update);
        Assert.True(world.Entities.TryGetEntity(first.Entity.NetworkId, out var remote));
        Assert.Equal(before.Z - 6554d / 16384, remote!.Position.Z);
        Assert.Equal(before.Z + 6554d / 16384, world.Player.Position.Z);
        world.Destroy();
        game.PlayerManager.Remove(first);
        Assert.False(first.Entity.IsInWorld);
        Assert.Equal(first.Entity.NetworkId, Assert.Single(game.CreateUpdate(second).Removed));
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
        var (player, _) = CreatePlayer(game, "Alice", out var initial);
        game.BeginTick();
        player.Entity.Yaw = 1e308;
        game.Apply(player, [new PlayerInputPacket(PlayerMove.FromAxes(1, 0), Action: InteractionAction.Attack)]);
        game.AdvanceTick();
        var world = TestEntities.Open(initial);
        world.Apply(game.CreateUpdate(player));
        var position = world.Player.Position;
        Assert.True(double.IsFinite(position.X) && double.IsFinite(position.Y) && double.IsFinite(position.Z));
        Assert.Equal(EntityPoseMath.NormalizeYaw(1e308), world.Player.Yaw);
        world.Destroy();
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
        var attack = new PlayerInputPacket(Look: PlayerLook.FromAngles(-90, 0), Action: InteractionAction.Attack);
        game.Apply(first, [attack]);
        game.Apply(second, [attack]);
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
        game.AdvanceTick();
        var update = game.CreateUpdate(first);
        Assert.Equal(target, Assert.Single(update.Changes).Position);
        CreatePlayer(game, "Carol");
        var chunk = game.CaptureChunks(first).Single(c => c.Position == new ChunkPos(0, 1, 1));
        var index = 8 | (6 << Chunk.BitsX) | (6 << (Chunk.BitsX + Chunk.BitsZ));
        Assert.True(chunk.GetBlock(index).IsAir);
        Assert.Equal(3, game.CreateInitial(first).Entities.Count);
        game.Destroy();
    }

    [Fact]
    public void OrdinaryEntityReplicasReceiveInitialValuesBeforeSpawnAndOnlyChangedFieldsThereafter()
    {
        var game = new ServerGame();
        var source = EntityManagerTests.ProbeType.Create();
        source.Position = new(8, 72, 24);
        source.Rotation = new(1, 0, 0, 0);
        source.Label = "before spawn";
        game.World.Entities.Spawn(source);
        var (viewer, connection) = CreatePlayer(game, "Alice", out var initial);
        var world = new ClientWorld();
        world.ApplyInitial(initial);
        Assert.True(world.Entities.TryGetEntity(source.NetworkId, out var entity));
        var replica = Assert.IsType<EntityManagerTests.ProbeEntity>(entity);
        Assert.NotSame(source, replica);
        Assert.Equal((42, "before spawn"), replica.AtSpawn);
        Assert.Equal(source.Rotation, replica.Rotation);

        replica.Number = 9;
        replica.Position = default;
        source.Number = 42;
        source.Label = "intermediate";
        source.Label = "captured";
        ServerEngine.PublishPlayUpdate(game, viewer);
        game.FinishPublication();
        source.Label = "after send";
        var update = Assert.IsType<WorldUpdatePacket>(connection.WaitForPacket(TimeSpan.Zero));
        Assert.Equal(6, Assert.Single(update.Deltas).Fields.Span[0]);
        world.Apply(update);
        Assert.Equal("captured", replica.Label);
        Assert.Equal(9, replica.Number);
        Assert.Equal(Vector3D<double>.Zero, replica.Position);

        source.Number = 7;
        source.Rotation = new(0, 1, 0, 0);
        ServerEngine.PublishPlayUpdate(game, viewer);
        world.Apply(Assert.IsType<WorldUpdatePacket>(connection.WaitForPacket(TimeSpan.Zero)));
        Assert.Equal(7, replica.Number);
        Assert.Equal("after send", replica.Label);
        Assert.Equal(Vector3D<double>.Zero, replica.Position);
        Assert.Equal(source.Rotation, replica.Rotation);
        world.Destroy();
        game.Destroy();
    }

    [Fact]
    public void OrdinaryEntityEnteringAndLeavingRangeUsesTheObserversQueuedMembership()
    {
        var game = new ServerGame();
        var (alice, first) = CreatePlayer(game, "Alice");
        var source = game.World.Entities.Spawn(EntityManagerTests.ProbeType.Create());
        source.Teleport(new(8, 22, 24));
        Assert.False(first.TryReceive(out _));
        ServerEngine.PublishPlayUpdate(game, alice);
        var initial = Assert.IsType<WorldUpdatePacket>(first.WaitForPacket(TimeSpan.Zero));
        Assert.Equal(source.NetworkId, Assert.Single(initial.Spawned).NetworkId);
        game.FinishPublication();

        source.Label = "visible";
        var (bob, second) = CreatePlayer(game, "Bob", out var joining);
        var world = new ClientWorld();
        world.ApplyInitial(joining);
        Assert.True(world.Entities.TryGetEntity(source.NetworkId, out var replica));
        Assert.Equal((42, "visible"), Assert.IsType<EntityManagerTests.ProbeEntity>(replica).AtSpawn);
        ServerEngine.PublishPlayUpdate(game, alice);
        var changed = Assert.IsType<WorldUpdatePacket>(first.WaitForPacket(TimeSpan.Zero));
        Assert.Equal(bob.Entity.NetworkId, Assert.Single(changed.Spawned).NetworkId);
        var delta = Assert.Single(changed.Deltas);
        Assert.Equal(source.NetworkId, delta.NetworkId);
        Assert.Equal(6, delta.Fields.Span[0]);
        Assert.False(delta.Fields.IsEmpty);
        source.Teleport(new(8, 22, 160));
        Assert.IsType<EntityTeleportPacket>(first.WaitForPacket(TimeSpan.Zero));
        Assert.IsType<EntityTeleportPacket>(second.WaitForPacket(TimeSpan.Zero));
        ServerEngine.PublishPlayUpdate(game, alice);
        Assert.Equal(source.NetworkId,
            Assert.Single(Assert.IsType<WorldUpdatePacket>(first.WaitForPacket(TimeSpan.Zero)).Removed));

        source.Teleport(new(8, 22, 24));
        Assert.False(first.TryReceive(out _));
        Assert.IsType<EntityTeleportPacket>(second.WaitForPacket(TimeSpan.Zero));
        ServerEngine.PublishPlayUpdate(game, alice);
        var returned = Assert.IsType<WorldUpdatePacket>(first.WaitForPacket(TimeSpan.Zero));
        Assert.Equal(source.NetworkId, Assert.Single(returned.Spawned).NetworkId);
        Assert.Empty(returned.Deltas);
        world.Destroy();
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
    public void InvalidTeleportLookDoesNotPartiallyUpdateAKnownPlayer()
    {
        var game = new ServerGame();
        var (player, connection) = CreatePlayer(game, "Alice");
        var entity = player.Entity;
        var before = (entity.Position, entity.PreviousPosition, entity.Yaw, entity.Pitch);

        Assert.Throws<ArgumentOutOfRangeException>(() => entity.Teleport(new(1, 2, 3), 450, 89.000000001));
        Assert.Throws<ArgumentOutOfRangeException>(() => entity.Teleport(new(1, 2, 3), double.NaN, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => entity.Teleport(new(1, double.NaN, 3), 90, 0));

        Assert.Equal(before, (entity.Position, entity.PreviousPosition, entity.Yaw, entity.Pitch));
        Assert.Empty(game.CreateUpdate(player).Deltas);
        Assert.False(connection.TryReceive(out _));
        game.Destroy();
    }

    [Fact]
    public void TeleportReachesOnlyThisWorldBeforeTheNextMovementSnapshot()
    {
        var game = new ServerGame();
        var (player, self) = CreatePlayer(game, "Alice", out var initial);
        var (_, observer) = CreatePlayer(game, "Bob");
        var other = new ServerGame();
        var (_, elsewhere) = CreatePlayer(other, "Carol");
        var target = new Vector3D<double>(10, 22, 24);

        game.BeginTick();
        game.Apply(player, [new PlayerInputPacket(PlayerMove.FromAxes(1, 0), PlayerLook.FromAngles(-90, 0))]);
        player.Entity.Teleport(target);
        Assert.Equal(target, player.Entity.PreviousPosition);
        game.AdvanceTick();
        ServerEngine.PublishPlayUpdate(game, player);

        var teleport = new EntityTeleportPacket(player.Entity.NetworkId, target);
        Assert.Equal(teleport, self.WaitForPacket(TimeSpan.Zero));
        Assert.Equal(teleport, observer.WaitForPacket(TimeSpan.Zero));
        var update = Assert.IsType<WorldUpdatePacket>(self.WaitForPacket(TimeSpan.Zero));
        var world = TestEntities.Open(initial);
        world.ApplyTeleport(teleport);
        world.Apply(update);
        Assert.Equal(target, world.Player.PreviousPosition);
        Assert.Equal(target.Z - 6554d / 16384, world.Player.Position.Z);
        world.Destroy();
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
        var (traveler, connection) = CreatePlayer(game, "Alice");
        var (observer, _) = CreatePlayer(game, "Bob");
        ServerEngine.PublishPlayUpdate(game, traveler);
        Assert.IsType<WorldUpdatePacket>(connection.WaitForPacket(TimeSpan.Zero));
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
        ServerEngine.PublishPlayUpdate(game, traveler);
        var teleport = Assert.IsType<EntityTeleportPacket>(connection.WaitForPacket(TimeSpan.Zero));
        Assert.Equal(traveler.Entity.Position, teleport.Position);
        var update = Assert.IsType<WorldUpdatePacket>(connection.WaitForPacket(TimeSpan.Zero));
        Assert.Empty(update.Changes);
        Assert.Equal(observer.Entity.NetworkId, Assert.Single(update.Removed));
        Assert.Empty(update.Deltas);
        Assert.Equal(traveler.Entity.NetworkId, Assert.Single(game.CreateUpdate(observer).Removed));

        game.InitializeInterest(traveler);
        Assert.Empty(game.CaptureChunks(traveler));
        var world = TestEntities.Open(game.CreateInitial(traveler));
        Assert.Equal(teleport.Position, Assert.Single(world.Entities).Position);
        world.Destroy();
        traveler.Entity.Position = start;
        var arrival = game.RefreshInterest(traveler);
        Assert.Empty(arrival.Unloaded);
        Assert.Equal(originalChunks.Length, arrival.Loaded.Count);
        Assert.True(traveler.InterestChunks.SetEquals(originalChunks));
        Assert.Equal(observer.Entity.NetworkId, Assert.Single(game.CreateUpdate(traveler).Spawned).NetworkId);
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
    public void OnlyVisibleBlockChangesCountTowardsTheEntityUpdateFrameLimit()
    {
        var game = new ServerGame();
        var (viewer, connection) = CreatePlayer(game, "Alice");
        var source = game.World.Entities.Spawn(EntityManagerTests.ProbeType.Create());
        const int sampleLength = 1 << 14;
        source.Label = new string('x', sampleLength);
        var overhead = TcpFraming.Encode(ConnectionPhase.Play, game.CreateUpdate(viewer)).BodyLength - sampleLength;
        source.Label = new string('x', NetworkLimits.MaxFrameBytes - overhead);

        game.BeginTick();
        game.World.SetBlock(new(160, 16, 40), BuiltinBlocks.Stone.DefaultState);
        game.World.SetBlock(new(160, 16, 41), BuiltinBlocks.Dirt.DefaultState);
        game.AdvanceTick(advance: false);
        var full = game.CreateUpdate(viewer);
        Assert.Empty(full.Changes);
        Assert.Equal(NetworkLimits.MaxFrameBytes, TcpFraming.Encode(ConnectionPhase.Play, full).BodyLength);

        var target = new BlockPos(8, 16, 40);
        game.World.SetBlock(target, BuiltinBlocks.Stone.DefaultState);
        game.World.SetBlock(target, BuiltinBlocks.Dirt.DefaultState);
        game.AdvanceTick(advance: false);
        ServerEngine.PublishPlayUpdate(game, viewer);
        Assert.IsType<DisconnectPacket>(connection.WaitForPacket(TimeSpan.Zero));
        Assert.DoesNotContain(source.NetworkId, viewer.KnownEntities);
        Assert.DoesNotContain(target.ToChunkPos(), viewer.InterestChunks);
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
        game.AdvanceTick();

        var firstUpdate = game.CreateUpdate(first);
        var secondUpdate = game.CreateUpdate(second);
        Assert.Equal([firstChange], firstUpdate.Changes.Select(change => change.Position));
        Assert.Equal([secondChange], secondUpdate.Changes.Select(change => change.Position));
        Assert.Empty(firstUpdate.Spawned);
        Assert.Equal(first.Entity.NetworkId, Assert.Single(secondUpdate.Removed));
        game.Destroy();
    }

    internal static (Player Player, InMemoryConnection Connection) CreatePlayer(ServerGame game, string username) =>
        CreatePlayer(game, username, out _);

    internal static (Player Player, InMemoryConnection Connection) CreatePlayer(ServerGame game, string username,
        out InitialWorldStatePacket initial)
    {
        var names = new PlayerNames();
        names.Reserve(username);
        var connection = new InMemoryConnection();
        var session = new RemoteSession(connection, username, names);
        Player? player = null;
        ServerEngine.CollectPlayPackets(game, session, ref player);
        initial = Assert.IsType<InitialWorldStatePacket>(connection.WaitForPacket(TimeSpan.Zero));
        while (connection.TryReceive(out var packet))
            Assert.IsType<ChunkDataPacket>(packet);
        return (player!, connection);
    }
}