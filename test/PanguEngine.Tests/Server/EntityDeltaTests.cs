using PanguEngine.Client.World;
using PanguEngine.Network;
using PanguEngine.Network.Packets;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.Registries;
using PanguEngine.Server;
using PanguEngine.Server.Game;
using PanguEngine.Server.World;
using PanguEngine.Tests.World.Entities;
using PanguEngine.World.Entities;
using Silk.NET.Maths;

namespace PanguEngine.Tests.Server;

public sealed class EntityDeltaTests
{
    [Fact]
    public void SharedPublicationSeparatesEqualIdsAndTheirCorrectionsByWorld()
    {
        var game = new ServerGame();
        var moon = game.WorldManager.Create(ResourceKey.Parse("example:moon"));
        var first = game.WorldManager.DefaultWorld.Entities.Spawn(TestEntities.WideType.Create());
        var second = moon.Entities.Spawn(TestEntities.WideType.Create());
        Assert.Equal(first.NetworkId, second.NetworkId);
        var alice = Observe(game, "Alice", first);
        var bob = Observe(game, "Bob", first);
        var carol = Observe(game, "Carol", second);
        var dan = Observe(game, "Dan", second);
        first.Field64 = 3;
        second.Field64 = 6;
        game.BeginPublication();
        alice.Publish();
        carol.Publish();
        bob.Publish();
        dan.Publish();
        game.FinishPublication();
        Assert.Equal(2, alice.Replica.Field64);
        Assert.Equal(2, bob.Replica.Field64);
        Assert.Equal(6, carol.Replica.Field64);
        Assert.Equal(6, dan.Replica.Field64);

        game.BeginPublication();
        Assert.Empty(carol.Publish().Deltas);
        Assert.Empty(dan.Publish().Deltas);
        alice.Publish();
        bob.Publish();
        game.FinishPublication();
        Assert.Equal(3, alice.Replica.Field64);
        Assert.Equal(3, bob.Replica.Field64);
        alice.World.Destroy();
        bob.World.Destroy();
        carol.World.Destroy();
        dan.World.Destroy();
        game.Destroy();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(20)]
    [InlineData(40)]
    public void MidRoundJoinSpawnsTheRemoteEntityAtItsFinalPositionAndValue(double end)
    {
        var game = new ServerGame();
        var source = game.WorldManager.DefaultWorld.Entities.Spawn(EntityManagerTests.ProbeType.Create());
        var alice = Observe(game, "Alice", source);
        source.Position = new(20, 0, 0);
        source.Number = 70;
        var (bob, connection) = MultiplayerGameTests.CreatePlayer(game, "Bob", out var initial);
        var world = TestEntities.Open(initial);
        Assert.False(world.Entities.TryGetEntity(source.NetworkId, out _));
        source.Position = new(end, 0, 0);
        source.Number = 42;

        game.BeginPublication();
        var first = alice.Publish();
        var second = MultiplayerGameTests.Publish(bob, connection);
        world.Apply(second);
        game.FinishPublication();
        Assert.Empty(second.Deltas);
        Assert.True(world.Entities.TryGetEntity(source.NetworkId, out var entity));
        var remote = Assert.IsType<EntityManagerTests.ProbeEntity>(entity);
        Assert.Equal(end, alice.Replica.Position.X);
        Assert.Equal(end, remote.Position.X);
        Assert.Equal(end > 32 ? end : 0, alice.Replica.PreviousPosition.X);
        Assert.Equal(end, remote.PreviousPosition.X);
        var firstChange = Assert.Single(first.Deltas);
        Assert.Equal(end > 32, firstChange.ResetPosition);
        Assert.Equal(end == 0 ? 5 : end > 32 ? 0 : 1, firstChange.Fields.Span[0]);
        Assert.Equal(42, remote.Number);
        Assert.Equal(42, alice.Replica.Number);

        source.Position = new(end + 1, 0, 0);
        source.Number++;
        alice.Publish();
        world.Apply(MultiplayerGameTests.Publish(bob, connection));
        Assert.Equal(source.Position, alice.Replica.Position);
        Assert.Equal(source.Position, remote.Position);
        Assert.Equal(43, remote.Number);
        alice.World.Destroy();
        world.Destroy();
        game.Destroy();
    }

    [Theory]
    [InlineData(0.99999, 1)]
    [InlineData(1d / 65536, 0)]
    public void OnlyAnObserverWithResidualPositionGetsOneCorrectionEvenWhileRotating(double x, double rounded)
    {
        var game = new ServerGame();
        var source = game.WorldManager.DefaultWorld.Entities.Spawn(BuiltinEntityTypes.Player.Create());
        var alice = Observe(game, "Alice", source);
        source.Position = new(x, 0, 0);
        alice.Publish();
        game.FinishPublication();
        Assert.Equal(rounded, alice.Replica.Position.X);
        var bob = Observe(game, "Bob", source);
        source.Yaw = 0.08;
        source.Pitch = -0.08;
        game.BeginPublication();
        var correction = Assert.Single(alice.Publish().Deltas);
        var rotation = Assert.Single(bob.Publish().Deltas);
        game.FinishPublication();
        Assert.False(correction.ResetPosition);
        Assert.Equal(25 + rotation.Fields.Length, correction.Fields.Length);
        Assert.Equal(rounded, alice.Replica.PreviousPosition.X);
        Assert.Equal(x, alice.Replica.Position.X);
        Assert.Equal(x, bob.Replica.Position.X);
        Assert.Equal(20d / 256, alice.Replica.Yaw);
        Assert.Equal(-20d / 256, alice.Replica.Pitch);
        Assert.Empty(alice.Publish().Deltas);
        Assert.Empty(bob.Publish().Deltas);
        alice.World.Destroy();
        bob.World.Destroy();
        game.Destroy();
    }

    [Fact]
    public void SharedMovementRetainsCorrectionsForBothObserversAndExpiresAtTheEndOfTheRound()
    {
        var game = new ServerGame();
        var source = game.WorldManager.DefaultWorld.Entities.Spawn(TestEntities.WideType.Create());
        var alice = Observe(game, "Alice", source);
        var bob = Observe(game, "Bob", source);
        source.Position = new(0.4, 0, 0);
        source.Field64 = 3;

        game.BeginPublication();
        var first = Assert.Single(alice.Publish().Deltas);
        var preview = Assert.Single(bob.Preview().Deltas);
        var second = Assert.Single(bob.Publish().Deltas);
        game.FinishPublication();
        Assert.True(first.Fields.Equals(second.Fields));
        Assert.False(preview.Fields.Equals(first.Fields));
        Assert.Equal(2, alice.Replica.Field64);
        Assert.Equal(2, bob.Replica.Field64);

        game.BeginPublication();
        var aliceCorrection = Assert.Single(alice.Publish().Deltas);
        var bobCorrection = Assert.Single(bob.Publish().Deltas);
        game.FinishPublication();
        Assert.True(aliceCorrection.Fields.Equals(bobCorrection.Fields));
        Assert.Equal(source.Position, alice.Replica.Position);
        Assert.Equal(source.Position, bob.Replica.Position);
        Assert.Equal(3, alice.Replica.Field64);
        Assert.Equal(3, bob.Replica.Field64);

        source.Position = new(50, 0, 0);
        game.BeginPublication();
        var jump = Assert.Single(alice.Publish().Deltas);
        var sharedJump = Assert.Single(bob.Publish().Deltas);
        game.FinishPublication();
        Assert.True(jump.ResetPosition);
        Assert.True(sharedJump.ResetPosition);
        Assert.True(jump.Fields.Equals(sharedJump.Fields));
        Assert.Equal(source.Position, bob.Replica.PreviousPosition);
        Assert.Empty(alice.Publish().Deltas);
        Assert.Empty(bob.Publish().Deltas);
        alice.World.Destroy();
        bob.World.Destroy();
        game.Destroy();
    }

    [Fact]
    public void QueuedUpdatesKeepDistinctFieldSlicesAcrossBufferGrowthAndLaterPublications()
    {
        var game = new ServerGame();
        var entities = game.WorldManager.DefaultWorld.Entities;
        var first = entities.Spawn(EntityManagerTests.ProbeType.Create());
        var second = entities.Spawn(EntityManagerTests.ProbeType.Create());
        var silent = entities.Spawn(BuiltinEntityTypes.Player.Create());
        var (player, connection) = MultiplayerGameTests.CreatePlayer(game, "Alice", out var initial);
        var firstUpdate = MultiplayerGameTests.Publish(player, connection);
        var added = entities.Spawn(EntityManagerTests.ProbeType.Create());
        var longLabel = new string('x', 4096);
        first.Number = 47;
        second.Label = longLabel;
        silent.Yaw = 45;
        silent.Yaw = 0;
        added.Label = "spawn";
        ServerEngine.PublishPlayUpdate(game, player);
        game.FinishPublication();
        first.Number = 30;
        second.Label = "next";
        added.Label = "changed";
        ServerEngine.PublishPlayUpdate(game, player);
        game.FinishPublication();

        var world = TestEntities.Open(initial);
        world.Apply(firstUpdate);

        EntityManagerTests.ProbeEntity Replica(Entity source)
        {
            Assert.True(world.Entities.TryGetEntity(source.NetworkId, out var replica));
            return Assert.IsType<EntityManagerTests.ProbeEntity>(replica);
        }

        Assert.Equal(42, Replica(first).Number);
        var queued = Assert.IsType<WorldUpdatePacket>(connection.WaitForPacket(TimeSpan.Zero));
        Assert.DoesNotContain(queued.Deltas, delta => delta.NetworkId == silent.NetworkId);
        world.Apply(queued);
        Assert.Equal(47, Replica(first).Number);
        Assert.Equal(longLabel, Replica(second).Label);
        Assert.Equal("spawn", Replica(added).Label);
        world.Apply(Assert.IsType<WorldUpdatePacket>(connection.WaitForPacket(TimeSpan.Zero)));
        Assert.Equal(30, Replica(first).Number);
        Assert.Equal("next", Replica(second).Label);
        Assert.Equal("changed", Replica(added).Label);
        world.Destroy();
        game.Destroy();
    }

    [Fact]
    public void UnchangedEntityStillReceivesItsCorrectionAndAnExactMoveCancelsTheOldOne()
    {
        var game = new ServerGame();
        var source = game.WorldManager.DefaultWorld.Entities.Spawn(EntityManagerTests.ProbeType.Create());
        var viewer = Observe(game, "Alice", source);
        source.Position = new(0.4, 0, 0);
        viewer.Publish();
        game.FinishPublication();
        Assert.Equal(6554d / 16384, viewer.Replica.Position.X);
        Assert.Equal(25, Assert.Single(viewer.Publish().Deltas).Fields.Length);
        game.FinishPublication();
        Assert.Equal(source.Position, viewer.Replica.Position);
        Assert.Empty(viewer.Publish().Deltas);
        game.FinishPublication();
        source.Position = new(0.8, 0, 0);
        viewer.Publish();
        game.FinishPublication();
        source.Position = new(1, 0, 0);
        viewer.Publish();
        game.FinishPublication();
        Assert.Equal(source.Position, viewer.Replica.Position);
        Assert.Empty(viewer.Publish().Deltas);
        viewer.World.Destroy();
        game.Destroy();
    }

    [Theory]
    [InlineData(0.1)]
    [InlineData(1d / 65536)]
    public void RepeatedSubGridAndNegativeMovesDoNotAccumulateError(double step)
    {
        var game = new ServerGame();
        var source = game.WorldManager.DefaultWorld.Entities.Spawn(BuiltinEntityTypes.Player.Create());
        var viewer = Observe(game, "Alice", source);
        for (var i = 1; i <= 1000; i++)
        {
            var x = (i <= 250 ? i : i <= 750 ? 500 - i : i - 1000) * step;
            source.Position = new(x, 0, 0);
            source.Yaw = 359 + i * 2.08;
            viewer.Publish();
            game.FinishPublication();
            Assert.InRange(Math.Abs(viewer.Replica.Position.X - x), 0d, 1d / 32768);
            var error = Math.Abs(viewer.Replica.Yaw - source.Yaw);
            Assert.InRange(Math.Min(error, 360 - error), 0d, 1d / 512);
        }

        Assert.Empty(viewer.Publish().Deltas);
        viewer.World.Destroy();
        game.Destroy();
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void InvalidInterpolationLimitsAreEntityErrors(double limit)
    {
        var game = new ServerGame();
        var source = game.WorldManager.DefaultWorld.Entities.Spawn(EntityManagerTests.ProbeType.Create());
        source.InterpolationDistance = limit;
        source.Position = new(1, 0, 0);
        Assert.Throws<InvalidOperationException>(() => EntityFieldData.CaptureDelta(source));
        game.Destroy();
    }

    [Theory]
    [InlineData(32, 32, 0, 0, false)]
    [InlineData(32, 32 + 1d / 65536, 0, 0, true)]
    [InlineData(32, 20, 20, 20, true)]
    [InlineData(13, 5, 12, 0, false)]
    [InlineData(32, 32, 1e-200, 0, true)]
    [InlineData(0, 1d / 65536, 0, 0, true)]
    [InlineData(128, 64, 0, 0, false)]
    public void InterpolationUsesExactThreeDimensionalDistance(double limit, double x, double y, double z, bool reset)
    {
        var game = new ServerGame();
        var source = game.WorldManager.DefaultWorld.Entities.Spawn(EntityManagerTests.ProbeType.Create());
        source.InterpolationDistance = limit;
        var viewer = Observe(game, "Alice", source);
        source.Position = new(x, y, z);
        var change = Assert.Single(viewer.Publish().Deltas);
        Assert.Equal(reset, change.ResetPosition);
        Assert.Equal(source.Position, viewer.Replica.Position);
        Assert.Equal(reset ? source.Position : default, viewer.Replica.PreviousPosition);
        viewer.World.Destroy();
        game.Destroy();
    }

    [Fact]
    public void CrossingTheYawBoundaryKeepsTheQuantizedBaselineAndDoesNotScheduleACorrection()
    {
        var game = new ServerGame();
        var source = BuiltinEntityTypes.Player.Create();
        source.Yaw = 179;
        game.WorldManager.DefaultWorld.Entities.Spawn(source);
        var viewer = Observe(game, "Alice", source);
        source.Yaw = 539;
        Assert.Empty(viewer.Publish().Deltas);
        source.Yaw = 179.999;
        viewer.Publish();
        game.FinishPublication();
        Assert.Equal(-180, viewer.Replica.Yaw);
        source.Yaw = 181.08;
        viewer.Publish();
        game.FinishPublication();
        Assert.Equal(-179 + 20d / 256, viewer.Replica.Yaw);
        Assert.Empty(viewer.Publish().Deltas);
        viewer.World.Destroy();
        game.Destroy();
    }

    [Fact]
    public void TiedRotationComponentsHaveOneWireRepresentationForBothSigns()
    {
        var first = TestEntities.EmptyType.Create();
        var second = TestEntities.EmptyType.Create();
        first.Rotation = new(-1, 1, 0, 0);
        second.Rotation = new(1, -1, 0, 0);
        var fields = EntitySpawn.Capture(first).Fields;
        Assert.Equal(new byte[] { 1, 1, 128, 0, 0, 0, 0 }, fields.Span[24..].ToArray());
        Assert.Equal(fields.ToArray(), EntitySpawn.Capture(second).Fields.ToArray());
    }

    [Theory]
    [InlineData(-4, 1, -2, 3, 1)]
    [InlineData(1, -4, 2, 3, 2)]
    [InlineData(1, 2, 4, -3, 3)]
    [InlineData(1, -2, 3, 4, 4)]
    [InlineData(1, 1, 1, 1, 1)]
    public void BodyRotationUsesTheLargestComponentAndSettlesWithoutCorrection(
        double x, double y, double z, double w, int omitted)
    {
        var game = new ServerGame();
        var source = game.WorldManager.DefaultWorld.Entities.Spawn(TestEntities.EmptyType.Create());
        var viewer = Observe(game, "Alice", source);
        var rotation = new Quaternion<double>(x, y, z, w);
        source.Rotation = rotation;
        var delta = Assert.Single(viewer.Publish().Deltas);
        Assert.Equal(8, delta.Fields.Length);
        Assert.Equal(omitted, delta.Fields.Span[1]);
        var copy = viewer.Replica.Rotation;
        Assert.Equal(1d, copy.LengthSquared(), 14);
        var error = Math.Min((source.Rotation - copy).Length(), (source.Rotation + copy).Length());
        Assert.InRange(error, 0d, 0.000038);
        game.FinishPublication();
        source.Rotation = -source.Rotation;
        source.Rotation = -rotation;
        Assert.Empty(viewer.Publish().Deltas);
        source.Rotation = -Quaternion<double>.Identity;
        Assert.Equal(new byte[] { 2, 0 }, Assert.Single(viewer.Publish().Deltas).Fields.ToArray());
        Assert.Equal(Quaternion<double>.Identity, viewer.Replica.Rotation);
        viewer.World.Destroy();
        game.Destroy();
    }

    [Fact]
    public void CustomFieldsSettleIndependentlyOfMovementAndEachOther()
    {
        var game = new ServerGame();
        var source = game.WorldManager.DefaultWorld.Entities.Spawn(TestEntities.WideType.Create());
        var viewer = Observe(game, "Alice", source);
        source.Position = new(0.4, 0, 0);
        source.Field3 = 5;
        source.Field64 = 1;
        viewer.Publish();
        game.FinishPublication();
        Assert.Equal(4, viewer.Replica.Field3);
        Assert.Equal(0, viewer.Replica.Field64);

        source.Position = new(0.8, 0, 0);
        source.Field3 = 6;
        source.Field3 = 5;
        source.Field64 = 3;
        viewer.Publish();
        game.FinishPublication();
        Assert.Equal(13107d / 16384, viewer.Replica.Position.X);
        Assert.Equal(5, viewer.Replica.Field3);
        Assert.Equal(2, viewer.Replica.Field64);

        var preview = Assert.Single(viewer.Preview().Deltas);
        var settled = Assert.Single(viewer.Publish().Deltas);
        game.FinishPublication();
        Assert.Equal(preview.Fields.ToArray(), settled.Fields.ToArray());
        Assert.False(settled.ResetPosition);
        Assert.Equal(25 + 3, settled.Fields.Length);
        Assert.Equal(source.Position, viewer.Replica.Position);
        Assert.Equal(3, viewer.Replica.Field64);
        Assert.Empty(viewer.Publish().Deltas);
        viewer.World.Destroy();
        game.Destroy();
    }

    [Fact]
    public void EachObserverOnlyCorrectsFieldsItReceivedAsLossyDeltas()
    {
        var game = new ServerGame();
        var source = game.WorldManager.DefaultWorld.Entities.Spawn(TestEntities.WideType.Create());
        var alice = Observe(game, "Alice", source);
        var carol = Observe(game, "Carol", source);
        source.Field3 = 3;
        source.Field64 = 11;

        game.BeginPublication();
        var change = Assert.Single(alice.Publish().Deltas);
        Assert.Equal(new byte[] { 7, 2, 0x80, 1, 11 }, change.Fields.ToArray());
        Assert.True(change.Fields.Equals(Assert.Single(carol.Publish().Deltas).Fields));
        game.FinishPublication();
        var bob = Observe(game, "Bob", source);
        Assert.Equal(2, alice.Replica.Field3);
        Assert.Equal(11, alice.Replica.Field64);
        Assert.Equal(3, bob.Replica.Field3);
        Assert.Equal(11, bob.Replica.Field64);
        Assert.Equal(2, carol.Replica.Field3);

        game.BeginPublication();
        var correction = Assert.Single(alice.Publish().Deltas);
        Assert.Equal(new byte[] { 6, 3 }, correction.Fields.ToArray());
        Assert.Empty(bob.Publish().Deltas);
        Assert.True(correction.Fields.Equals(Assert.Single(carol.Publish().Deltas).Fields));
        game.FinishPublication();
        Assert.Equal(3, alice.Replica.Field3);
        Assert.Equal(11, bob.Replica.Field64);
        Assert.Equal(3, carol.Replica.Field3);
        Assert.Equal(11, carol.Replica.Field64);

        source.Field3 = 4;
        source.Field3 = 3;
        game.BeginPublication();
        Assert.Empty(alice.Publish().Deltas);
        Assert.Empty(bob.Publish().Deltas);
        Assert.Empty(carol.Publish().Deltas);
        game.FinishPublication();
        alice.World.Destroy();
        bob.World.Destroy();
        carol.World.Destroy();
        game.Destroy();
    }

    [Fact]
    public void SharedDeltasKeepCorrectionsSeparateAcrossEntities()
    {
        var game = new ServerGame();
        var first = game.WorldManager.DefaultWorld.Entities.Spawn(TestEntities.WideType.Create());
        var second = game.WorldManager.DefaultWorld.Entities.Spawn(TestEntities.WideType.Create());
        var alice = Observe(game, "Alice", first);
        var bob = Observe(game, "Bob", second);
        first.Field3 = 3;
        second.Field64 = 5;
        game.BeginPublication();
        alice.Publish();
        bob.Publish();
        game.FinishPublication();

        game.BeginPublication();
        alice.Publish();
        var corrections = bob.Publish().Deltas;
        game.FinishPublication();
        Assert.Equal(new byte[] { 6, 3 }, corrections.Single(d => d.NetworkId == first.NetworkId).Fields.ToArray());
        Assert.Equal(new byte[] { 0x80, 1, 5 },
            corrections.Single(d => d.NetworkId == second.NetworkId).Fields.ToArray());
        alice.World.Destroy();
        bob.World.Destroy();
        game.Destroy();
    }

    [Fact]
    public void ExactDeltaAndFullFallbackBothCancelOlderCorrections()
    {
        var game = new ServerGame();
        var source = game.WorldManager.DefaultWorld.Entities.Spawn(TestEntities.WideType.Create());
        var viewer = Observe(game, "Alice", source);
        source.Field3 = 1;
        source.Field64 = 1;
        viewer.Publish();
        game.FinishPublication();
        source.Field3 = 4;
        source.Field64 = 13;
        Assert.Equal(new byte[] { 7, 4, 0x80, 1, 13 }, Assert.Single(viewer.Publish().Deltas).Fields.ToArray());
        game.FinishPublication();
        Assert.Equal(4, viewer.Replica.Field3);
        Assert.Equal(13, viewer.Replica.Field64);
        Assert.Empty(viewer.Publish().Deltas);
        viewer.World.Destroy();
        game.Destroy();
    }

    [Fact]
    public void TeleportPreservesCorrectionsForOtherFieldsAndEntities()
    {
        var game = new ServerGame();
        var source = game.WorldManager.DefaultWorld.Entities.Spawn(TestEntities.WideType.Create());
        var other = game.WorldManager.DefaultWorld.Entities.Spawn(TestEntities.WideType.Create());
        var viewer = Observe(game, "Alice", source);
        source.Position = new(0.4, 0, 0);
        source.Field64 = 3;
        other.Field3 = 5;
        viewer.Publish();
        game.FinishPublication();

        source.Teleport(source.Position);
        viewer.ReceiveTeleport();
        source.Teleport(new(2, 0, 0));
        viewer.ReceiveTeleport();
        var changes = viewer.Publish().Deltas;
        game.FinishPublication();
        Assert.Equal(new byte[] { 0x80, 1, 3 }, changes.Single(d => d.NetworkId == source.NetworkId).Fields.ToArray());
        Assert.Equal(new byte[] { 6, 5 }, changes.Single(d => d.NetworkId == other.NetworkId).Fields.ToArray());
        Assert.Equal(3, viewer.Replica.Field64);
        Assert.Equal(source.Position, viewer.Replica.Position);
        Assert.Empty(viewer.Publish().Deltas);
        viewer.World.Destroy();
        game.Destroy();
    }

    [Fact]
    public void TeleportToTheCurrentPositionImmediatelyResolvesAPendingCorrection()
    {
        var game = new ServerGame();
        var source = game.WorldManager.DefaultWorld.Entities.Spawn(EntityManagerTests.ProbeType.Create());
        var viewer = Observe(game, "Alice", source);
        source.Position = new(0.4, 0, 0);
        viewer.Publish();
        game.FinishPublication();
        Assert.NotEqual(source.Position, viewer.Replica.Position);
        var player = Assert.Single(game.PlayerManager.OnlinePlayers);
        Assert.False(player.PendingCorrections.IsEmpty);
        source.Teleport(source.Position);
        viewer.ReceiveTeleport();
        Assert.True(player.PendingCorrections.IsEmpty);
        Assert.Equal(source.Position, viewer.Replica.Position);
        Assert.Equal(source.Position, viewer.Replica.PreviousPosition);
        Assert.Empty(viewer.Publish().Deltas);
        viewer.World.Destroy();
        game.Destroy();
    }

    [Fact]
    public void LastTeleportReplacesPositionStartsForBothEstablishedObservers()
    {
        var game = new ServerGame();
        var source = game.WorldManager.DefaultWorld.Entities.Spawn(BuiltinEntityTypes.Player.Create());
        var alice = Observe(game, "Alice", source);
        source.Position = new(0.4, 0, 0);
        alice.Publish();
        game.FinishPublication();
        var bob = Observe(game, "Bob", source);
        source.Position = new(10, 0, 0);
        source.Yaw = 350;
        source.Teleport(new(25, 0, 0));
        source.Teleport(new(40, 0, 0));
        source.Position = new(41, 0, 0);
        source.Yaw = 361;
        foreach (var observer in new[] { alice, bob })
        {
            observer.ReceiveTeleport();
            observer.ReceiveTeleport();
            Assert.False(Assert.Single(observer.Publish().Deltas).ResetPosition);
            Assert.Equal(40, observer.Replica.PreviousPosition.X);
            Assert.Equal(41, observer.Replica.Position.X);
            Assert.Equal(1, observer.Replica.Yaw);
        }

        game.FinishPublication();
        Assert.Empty(alice.Publish().Deltas);
        Assert.Empty(bob.Publish().Deltas);
        alice.World.Destroy();
        bob.World.Destroy();
        game.Destroy();
    }

    [Fact]
    public void TeleportWithLookRebasesBothObserversWithoutLosingLaterChanges()
    {
        var game = new ServerGame();
        var source = game.WorldManager.DefaultWorld.Entities.Spawn(BuiltinEntityTypes.Player.Create());
        var alice = Observe(game, "Alice", source);
        source.Yaw = 30;
        source.Pitch = 10;
        var bob = Observe(game, "Bob", source);
        source.Rotation = new(1, 0, 0, 0);
        source.Teleport(new(25, 0, 0), 450, -20);
        source.Yaw = 91;
        source.Pitch = -19;
        source.Teleport(new(40, 0, 0));
        source.Position = new(41, 0, 0);

        foreach (var observer in new[] { alice, bob })
        {
            observer.ReceiveTeleport();
            Assert.Equal((90d, -20d), (observer.Replica.Yaw, observer.Replica.Pitch));
            observer.ReceiveTeleport();
            Assert.Equal((90d, -20d), (observer.Replica.Yaw, observer.Replica.Pitch));
            observer.Publish();
            Assert.Equal((91d, -19d), (observer.Replica.Yaw, observer.Replica.Pitch));
            Assert.Equal(41, observer.Replica.Position.X);
            Assert.Equal(new Quaternion<double>(1, 0, 0, 0), observer.Replica.Rotation);
            observer.World.Destroy();
        }

        game.Destroy();
    }

    [Fact]
    public void RemovingAnImpreciseReplicaClearsItsCorrectionBeforeReentry()
    {
        var game = new ServerGame();
        var source = game.WorldManager.DefaultWorld.Entities.Spawn(TestEntities.WideType.Create());
        var viewer = Observe(game, "Alice", source);
        source.Position = new(0.4, 0, 0);
        source.Field64 = 3;
        viewer.Publish();
        game.FinishPublication();
        Assert.Equal(2, viewer.Replica.Field64);
        source.Position = new(160, 0, 0);
        var departure = viewer.Publish();
        game.FinishPublication();
        Assert.Equal(source.NetworkId, Assert.Single(departure.Removed));
        Assert.Empty(departure.Deltas);
        Assert.False(viewer.Replica.IsInWorld);

        source.Position = new(0.8, 0, 0);
        var arrival = viewer.Publish();
        game.FinishPublication();
        Assert.Equal(source.NetworkId, Assert.Single(arrival.Spawned).NetworkId);
        Assert.Empty(arrival.Deltas);
        Assert.True(viewer.World.Entities.TryGetEntity(source.NetworkId, out var replacement));
        Assert.NotSame(viewer.Replica, replacement);
        Assert.Equal(source.Position, replacement!.Position);
        Assert.Equal(3, Assert.IsType<TestEntities.WideEntity>(replacement).Field64);
        Assert.Empty(viewer.Publish().Deltas);
        viewer.World.Destroy();
        game.Destroy();
    }

    [Fact]
    public void CustomFieldUsesFirstStartAndRebasesOnFullFallback()
    {
        var game = new ServerGame();
        var source = game.WorldManager.DefaultWorld.Entities.Spawn(EntityManagerTests.ProbeType.Create());
        var viewer = Observe(game, "Alice", source);
        viewer.Replica.Number = 100;
        source.Number = 45;
        source.Number = 47;
        Assert.Equal(new byte[] { 5, 10 }, Assert.Single(viewer.Publish().Deltas).Fields.ToArray());
        Assert.Equal(47, viewer.Replica.Number);
        game.FinishPublication();
        source.Number = int.MinValue;
        source.Label = "mixed";
        Assert.Equal(4, Assert.Single(viewer.Publish().Deltas).Fields.Span[0]);
        Assert.Equal(int.MinValue, viewer.Replica.Number);
        Assert.Equal(source.Label, viewer.Replica.Label);
        game.FinishPublication();
        source.Number = int.MaxValue;
        viewer.Publish();
        game.FinishPublication();
        source.Number--;
        Assert.Equal(new byte[] { 5, 1 }, Assert.Single(viewer.Publish().Deltas).Fields.ToArray());
        Assert.Equal(int.MaxValue - 1, viewer.Replica.Number);
        viewer.World.Destroy();
        game.Destroy();
    }

    private static Observer<TEntity> Observe<TEntity>(ServerGame game, string name, TEntity source)
        where TEntity : Entity => new(game, name, source);

    private sealed class Observer<TEntity> where TEntity : Entity
    {
        private readonly Player _player;
        private readonly InMemoryConnection _connection;

        internal Observer(ServerGame game, string name, TEntity source)
        {
            var (player, connection) = MultiplayerGameTests.CreatePlayer(game, name, out var initial);
            _player = player;
            _connection = connection;
            if (source.World != player.World)
            {
                game.RequestPlayerTransfer(player, (ServerWorld)source.World, player.Entity.Position, 0, 0);
                game.AdvanceTick();
                World = MultiplayerGameTests.PublishTransfer(player, connection).World;
                game.FinishPublication();
            }
            else
            {
                World = TestEntities.Open(initial);
                Publish();
            }

            Assert.True(World.Entities.TryGetEntity(source.NetworkId, out var entity));
            Replica = Assert.IsType<TEntity>(entity);
        }

        internal ClientWorld World { get; }
        internal TEntity Replica { get; }

        internal WorldUpdatePacket Preview() => _player.Game.CreateUpdate(_player);

        internal void ReceiveTeleport() =>
            World.ApplyTeleport(Assert.IsType<EntityTeleportPacket>(_connection.WaitForPacket(TimeSpan.Zero)));

        internal WorldUpdatePacket Publish()
        {
            ServerEngine.PublishPlayUpdate(_player.Game, _player);
            var packet = Assert.IsType<WorldUpdatePacket>(_connection.WaitForPacket(TimeSpan.Zero));
            World.Apply(packet);
            return packet;
        }
    }
}