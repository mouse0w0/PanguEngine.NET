using System.Reflection;
using PanguEngine.Chat;
using PanguEngine.Client;
using PanguEngine.Client.Game;
using PanguEngine.Client.UI;
using PanguEngine.Client.World;
using PanguEngine.Network;
using PanguEngine.Network.Packets;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.Network.Packets.Serverbound;
using PanguEngine.Tests.Network;
using PanguEngine.Threading;
using PanguEngine.World.Blocks;
using PanguEngine.World.Chunking;
using PanguEngine.World.Entities;
using PanguEngine.World.Items;
using Silk.NET.Maths;

namespace PanguEngine.Tests.Client.Game;

public sealed class ClientGameTests
{
    [Fact]
    public void TeleportResetsInterpolationForKnownPlayersBeforeNormalUpdates()
    {
        RunOnClientThread(async () =>
        {
            var game = CreateGame();
            var connection = new InMemoryConnection();
            connection.Publish(TestEntities.Initial(TestEntities.Player(1, new(1, 2, 3), 45, 10)));
            await LoadInitialWorldAsync(game, connection);
            connection.Publish(new WorldUpdatePacket(0, [], [TestEntities.Player(2, new(4, 5, 6))], [], []));
            var camera = game.Camera;
            var target = new Vector3D<double>(100, 30, -200);
            var otherTarget = new Vector3D<double>(50, 60, 70);
            var next = target + new Vector3D<double>(1, 0, 0);

            connection.Publish(new EntityTeleportPacket(1, target, PlayerLook.FromAngles(135, -15), 7));
            connection.Publish(new EntityTeleportPacket(2, otherTarget, PlayerLook.FromAngles(90, -30), 9));
            connection.Publish(new EntityTeleportPacket(3, otherTarget, PlayerLook.FromAngles(120, 30), 8));
            var delta = TestEntities.ChangePlayer(1, player =>
            {
                player.Teleport(target, 135, -15);
                player.Position = next;
                player.Yaw = 136;
                player.Pitch = -14;
            });
            connection.Publish(new WorldUpdatePacket(1, [], [TestEntities.Player(3, otherTarget)], [delta], []));
            connection.Publish(new DisconnectPacket("finished"));

            await Assert.ThrowsAsync<ConnectionClosedException>(() => game.ReceivePlayPacketsAsync(default));
            Assert.Equal(target, game.World.Player.PreviousPosition);
            Assert.Equal(next, game.World.Player.Position);
            Assert.Equal((136d, -14d), (game.World.Player.Yaw, game.World.Player.Pitch));
            Assert.Equal((135d, -15d), (camera.Yaw, camera.Pitch));
            Assert.True(((IServerConnection)connection).TryReceive(out var confirmation));
            Assert.Equal(new TeleportConfirmPacket(7), confirmation);
            Assert.Equal(0, connection.IncomingCount);
            Assert.True(game.World.Entities.TryGetEntity(2, out var remote));
            var other = Assert.IsType<PlayerEntity>(remote);
            Assert.Equal(otherTarget, other.PreviousPosition);
            Assert.Equal((90d, -30d), (other.Yaw, other.Pitch));
            Assert.True(game.World.Entities.TryGetEntity(3, out var newReplica));
            Assert.Equal(otherTarget, newReplica!.PreviousPosition);
            game.World.Destroy();
        });
    }

    [Fact]
    public void ChatMessagesAndFiltersSurviveReplacingTheWorld()
    {
        RunOnClientThread(async () =>
        {
            var game = CreateGame();
            var connection = new InMemoryConnection();
            connection.Publish(TestEntities.Initial(TestEntities.Player(1)));
            await LoadInitialWorldAsync(game, connection);
            var message = new ChatMessage(BuiltinMessageCategories.Public, "Alice: Hello");
            connection.Publish(new ChatMessagePacket(message));
            connection.Publish(TestEntities.Initial(TestEntities.Player(2), 1, teleportId: 1));
            var initial = await game.ReceivePlayPacketsAsync(default);
            game.Chat.SetEnabled(BuiltinMessageCategories.Public, false);
            game.InitializeWorld(initial);

            Assert.Empty(game.Chat.VisibleMessages);
            game.Chat.SetEnabled(BuiltinMessageCategories.Public, true);
            Assert.Equal(message, Assert.Single(game.Chat.VisibleMessages));
            game.World.Destroy();
        });
    }

    internal sealed class TestStatusDisplay : IStatusDisplay
    {
        public string Text { get; set; } = string.Empty;
    }

    internal static InitialWorldStatePacket LoadInitialWorld(ClientGame game, IClientConnection connection)
    {
        InitialWorldStatePacket? initial = null;
        RunOnClientThread(async () => initial = await LoadInitialWorldAsync(game, connection));
        return initial!;
    }

    internal static async Task<InitialWorldStatePacket> LoadInitialWorldAsync(ClientGame game,
        IClientConnection connection, CancellationToken cancellationToken = default)
    {
        AttachConnection(game, connection);
        var initial = await game.WaitForWorldAsync(cancellationToken);
        game.InitializeWorld(initial);
        return initial;
    }

    internal static void RunOnClientThread(Func<Task> operation)
        => RunOnClientThread(_ => operation());

    internal static void RunOnClientThread(Func<EngineWorkQueue, Task> operation)
    {
        var previous = SynchronizationContext.Current;
        var queue = new EngineWorkQueue();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        SynchronizationContext.SetSynchronizationContext(new EngineSynchronizationContext(queue));
        try
        {
            var task = operation(queue);
            while (!task.IsCompleted)
            {
                timeout.Token.ThrowIfCancellationRequested();
                queue.RunPending();
                Thread.Sleep(1);
            }

            task.GetAwaiter().GetResult();
        }
        finally
        {
            queue.Destroy();
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    /// <summary>Creates a game for initial packet loading without starting the client engine.</summary>
    /// <remarks>Use only for packet loading and session processing without client resources.</remarks>
    internal static ClientGame CreateGame(string username = "Player")
        => new(CreateEngine(), username);

    /// <summary>Creates a client without starting its platform services or main loop.</summary>
    /// <param name="options">The launch options, or null for the default options.</param>
    /// <returns>The unstarted client.</returns>
    internal static ClientEngine CreateEngine(LaunchOptions? options = null)
    {
        var constructor = typeof(ClientEngine).GetConstructor(
            BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null,
            types: [typeof(LaunchOptions)],
            modifiers: null)!;
        return (ClientEngine)constructor.Invoke([options ?? LaunchOptions.Empty]);
    }

    /// <summary>Associates a packet connection independently of the current world.</summary>
    internal static void AttachConnection(ClientGame game, IClientConnection connection)
    {
        typeof(ClientGame).GetField("_connection", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(game, connection);
    }

    internal static ClientWorld? GetWorld(ClientGame game) =>
        (ClientWorld?)typeof(ClientGame).GetField("_world", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(game);

    internal static IClientConnection? GetConnection(ClientGame game) =>
        (IClientConnection?)typeof(ClientGame).GetField("_connection", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(game);

    internal static Task CloseGameAsync(ClientGame game)
    {
        var close = typeof(ClientGame).GetMethod("CloseAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        return (Task)close.Invoke(game, [null])!;
    }

    [Fact]
    public async Task ClosingBeforeRunDoesNotCreateAConnectionOrWorld()
    {
        var game = CreateGame();
        Assert.Throws<InvalidOperationException>(() => game.World);
        game.RequestClose();

        await game.RunAsync(null, []);

        Assert.Null(GetConnection(game));
        Assert.Throws<InvalidOperationException>(() => game.World);
        Assert.Null(game.FailureReason);
        Assert.False(game.IsPlaying);
        game.RequestClose();
    }

    [Fact]
    public void ClosingDestroysAndClearsTheCurrentWorld()
    {
        RunOnClientThread(async () =>
        {
            var game = CreateGame();
            game.InitializeWorld(TestEntities.Initial(TestEntities.Player(1)));
            var player = game.World.Player;

            await CloseGameAsync(game);

            Assert.False(player.IsInWorld);
            Assert.Throws<InvalidOperationException>(() => game.World);
        });
    }

    [Fact]
    public void InitialWorldIsReadyWhenMetadataArrivesWithoutAnyChunks()
    {
        RunOnClientThread(async () =>
        {
            var connection = new InMemoryConnection();
            var game = CreateGame();
            var loading = LoadInitialWorldAsync(game, connection);
            Assert.False(loading.IsCompleted);
            var initial = TestEntities.Initial(TestEntities.Player(1));
            connection.Publish(initial);
            Assert.Same(initial, await loading);
            Assert.NotNull(game.World.Player);
            Assert.Equal(0, game.World.Chunks.Count);
            game.World.Destroy();
        });
    }

    [Fact]
    public void EntryWaitsForTheFirstSnapshotAndReselectsAfterAnUnloadUsingTheUpdatedPosition()
    {
        var game = CreateGame();
        game.InitializeWorld(TestEntities.Initial(TestEntities.Player(1, new(8, 8, 8)), tick: 7),
            new TestStatusDisplay());
        Assert.False(game.HasEntryData);
        var first = new ChunkPos(0, 0, 0);
        var far = new ChunkPos(4, 0, 0);
        foreach (var pos in new[] { first, new ChunkPos(1, 0, 0), far })
        {
            var packet = ChunkDataPacket.Capture(new Chunk(pos));
            packet.Type.Handle(game, packet);
        }

        Assert.True(game.HasEntryData);
        Assert.Equal(first, game.EntryChunk);
        var unload = new ChunkUnloadPacket([first]);
        unload.Type.Handle(game, unload);
        var moved = TestEntities.ChangePlayer(1, player => player.Position = new(72, 8, 8), game.World.Player.Position);
        game.ApplyWorldUpdate(new WorldUpdatePacket(8, [], [], [moved], []), 0);
        Assert.Equal(far, game.EntryChunk);
        game.World.Destroy();
    }

    [Fact]
    public void FirstUpdateWithBlockChangesSelectsAnExistingChunkRatherThanAnEmptyRegion()
    {
        var game = CreateGame();
        game.InitializeWorld(TestEntities.Initial(TestEntities.Player(1, new(8, 8, 8))),
            new TestStatusDisplay());
        var stone = BuiltinBlocks.Stone.DefaultState;
        var update = new WorldUpdatePacket(1, [], [], [], [new(new(48, 0, 0), stone), new(new(0, 0, 0), stone)]);
        update.Type.Handle(game, update);
        Assert.Equal(new ChunkPos(0, 0, 0), game.EntryChunk);
        game.RequestClose();
        Assert.Null(game.EntryChunk);
        Assert.False(game.HasEntryData);
        game.World.Destroy();
    }

    [Fact]
    public void EmptyEntryRequiresAnUpdateEvenWhenItsTickMatchesAndClosingCancelsTheWait()
    {
        var game = CreateGame();
        game.InitializeWorld(TestEntities.Initial(TestEntities.Player(1), tick: 6),
            new TestStatusDisplay());
        game.ApplyChunk(ChunkDataPacket.Capture(new Chunk(default)));
        Assert.NotNull(game.EntryChunk);
        game.InitializeWorld(TestEntities.Initial(TestEntities.Player(1), 1, 7, 3),
            new TestStatusDisplay());
        Assert.True(game.IsEnteringWorld);
        Assert.False(game.HasEntryData);
        game.ApplyWorldUpdate(new WorldUpdatePacket(7, [], [], [], []), 0);
        Assert.True(game.HasEntryData);
        Assert.Null(game.EntryChunk);
        game.RequestClose();
        Assert.False(game.IsEnteringWorld);
        game.World.Destroy();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CancellationBeforeClientContinuationDoesNotApplyReceivedPacket(bool playing)
    {
        RunOnClientThread(async queue =>
        {
            var connection = new InMemoryConnection();
            var game = CreateGame();
            using var stop = new CancellationTokenSource();
            if (playing)
            {
                var initial = TestEntities.Initial(TestEntities.Player(1));
                connection.Publish(initial);
                await LoadInitialWorldAsync(game, connection);
            }

            using var wake = new ManualResetEventSlim();
            queue.SetWakeCallback(wake.Set);
            Task receiving;
            if (playing)
            {
                receiving = game.ReceivePlayPacketsAsync(stop.Token);
                connection.Publish(new WorldUpdatePacket(1, [], [], [], []));
            }
            else
            {
                receiving = LoadInitialWorldAsync(game, connection, stop.Token);
                connection.Publish(TestEntities.Initial(TestEntities.Player(1), tick: 1));
            }

            Assert.True(wake.Wait(TimeSpan.FromSeconds(5)));
            stop.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => receiving);
            if (playing)
                Assert.Equal(0L, game.World.Tick);
            else
                Assert.Throws<InvalidOperationException>(() => game.World);
            GetWorld(game)?.Destroy();
        });
    }

    [Fact]
    public void ChunkSnapshotsCanRepeatAndInterleaveWithOtherPlayPackets()
    {
        var connection = new InMemoryConnection();
        var game = CreateGame();
        connection.Publish(TestEntities.Initial(TestEntities.Player(1)));
        LoadInitialWorld(game, connection);
        var source = new Chunk(default);
        source.SetBlock(default, BuiltinBlocks.Stone.DefaultState);
        connection.Publish(ChunkDataPacket.Capture(source));
        connection.Publish(new WorldUpdatePacket(1, [], [], [],
            [new(default, BuiltinBlocks.Dirt.DefaultState)]));
        connection.Publish(new TestPlayPackets.EchoReply("Alice", 42));
        source.SetBlock(default, BuiltinBlocks.Grass.DefaultState);
        var replacement = ChunkDataPacket.Capture(source);
        connection.Publish(replacement);
        connection.Publish(replacement);
        var changed = new BlockPos(1, 0, 0);
        connection.Publish(new WorldUpdatePacket(2, [], [], [],
            [new(changed, BuiltinBlocks.Stone.DefaultState)]));
        var later = new ChunkPos(1, 0, 0);
        connection.Publish(ChunkDataPacket.Capture(new Chunk(later)));
        connection.Publish(new DisconnectPacket("finished"));
        RunOnClientThread(async () =>
        {
            var error = await Assert.ThrowsAsync<ConnectionClosedException>(() =>
                game.ReceivePlayPacketsAsync(default));
            Assert.Equal("finished", error.Message);
        });

        Assert.Equal(2, game.World.Chunks.Count);
        Assert.Same(BuiltinBlocks.Grass.DefaultState, game.World.GetBlock(default));
        Assert.Same(BuiltinBlocks.Stone.DefaultState, game.World.GetBlock(changed));
        Assert.Equal(2L, game.World.Tick);
        game.World.Destroy();
    }

    [Theory]
    [InlineData(0u, 128u)]
    [InlineData(128u, 0u)]
    public void PlayerListTracksOnlineIdsAcrossWorldChangesAndReconnections(uint localId, uint otherId)
    {
        RunOnClientThread(async () =>
        {
            var game = CreateGame("Alice");
            var connection = new InMemoryConnection();
            connection.Publish(TestEntities.Initial(TestEntities.Player(1)));
            await LoadInitialWorldAsync(game, connection);
            Assert.Null(game.LocalPlayer);
            Assert.Empty(game.OnlinePlayers);

            var local = new PlayerInfo(localId, "Alice", null);
            var other = new PlayerInfo(otherId, "Bob", TimeSpan.Zero);
            connection.Publish(new PlayerListAddPacket([other, local]));
            connection.Publish(TestEntities.Initial(TestEntities.Player(2), 1, teleportId: 1));
            game.InitializeWorld(await game.ReceivePlayPacketsAsync(default));
            Assert.Equal(local, game.LocalPlayer);
            var initial = game.OnlinePlayers;

            var measured = local with { Ping = TimeSpan.FromMilliseconds(28) };
            var reconnected = new PlayerInfo(2, "BOB", null);
            connection.Publish(new PlayerListRemovePacket([other.NetworkId]));
            connection.Publish(new PlayerListAddPacket([reconnected]));
            connection.Publish(new PlayerListPingPacket([
                new(localId, measured.Ping), new(reconnected.NetworkId, null)
            ]));
            connection.Publish(new DisconnectPacket("finished"));
            var error = await Assert.ThrowsAsync<ConnectionClosedException>(() =>
                game.ReceivePlayPacketsAsync(default));
            Assert.Equal("finished", error.Message);
            Assert.Equal(measured, game.LocalPlayer);
            Assert.Equal(2, game.OnlinePlayers.Count);
            Assert.Contains(measured, game.OnlinePlayers);
            Assert.Contains(reconnected, game.OnlinePlayers);
            Assert.Contains(local, initial);
            Assert.Contains(other, initial);
            game.World.Destroy();
        });
    }

    [Fact]
    public void PlayerListReusesSnapshotsForUnchangedPingsRegardlessOfPacketOrder()
    {
        var game = CreateGame("Alice");
        game.PlayerList.Add([new(0, "Alice", null), new(1, "Bob", TimeSpan.Zero)]);
        var original = game.OnlinePlayers;
        game.PlayerList.UpdatePings([new(1, TimeSpan.Zero), new(0, null)]);
        Assert.Same(original, game.OnlinePlayers);

        var measured = TimeSpan.FromMilliseconds(28);
        game.PlayerList.UpdatePings([new(1, TimeSpan.Zero), new(0, measured)]);
        var updated = game.OnlinePlayers;
        Assert.NotSame(original, updated);
        Assert.Null(Assert.Single(original, player => player.NetworkId == 0).Ping);
        Assert.Equal(measured, game.LocalPlayer?.Ping);
        Assert.Equal(TimeSpan.Zero, Assert.Single(updated, player => player.NetworkId == 1).Ping);

        game.PlayerList.UpdatePings([new(0, measured), new(1, TimeSpan.Zero)]);
        Assert.Same(updated, game.OnlinePlayers);
    }

    [Fact]
    public void InvalidPlayerListChangesNeverPublishPartialResults()
    {
        RunOnClientThread(async () =>
        {
            var local = new PlayerInfo(0, "Alice", null);
            var other = new PlayerInfo(2, "Bob", null);

            async Task Reject(ClientboundPacket invalid, bool first = false)
            {
                var game = CreateGame("Alice");
                var connection = new InMemoryConnection();
                connection.Publish(TestEntities.Initial(TestEntities.Player(1)));
                await LoadInitialWorldAsync(game, connection);
                if (!first)
                    connection.Publish(new PlayerListAddPacket([local, other]));
                connection.Publish(invalid);
                connection.Publish(TestEntities.Initial(TestEntities.Player(2), 1, teleportId: 1));
                await Assert.ThrowsAsync<ConnectionClosedException>(() => game.ReceivePlayPacketsAsync(default));
                if (first)
                {
                    Assert.Null(game.LocalPlayer);
                    Assert.Empty(game.OnlinePlayers);
                }
                else
                {
                    Assert.Equal(local, game.LocalPlayer);
                    Assert.Equal(2, game.OnlinePlayers.Count);
                    Assert.Contains(local, game.OnlinePlayers);
                    Assert.Contains(other, game.OnlinePlayers);
                }

                game.World.Destroy();
            }

            await Reject(new PlayerListAddPacket([new(0, "Bob", null)]), first: true);
            await Reject(new PlayerListAddPacket([new(3, "Carol", null), new(2, "Dave", null)]));
            await Reject(new PlayerListAddPacket([new(3, "BOB", null)]));
            await Reject(new PlayerListAddPacket(Enumerable.Range(3, NetworkLimits.MaxConnections - 1)
                .Select(id => new PlayerInfo((uint)id, $"P{id}", null)).ToArray()));
            await Reject(new PlayerListRemovePacket([2, local.NetworkId]));
            await Reject(new PlayerListRemovePacket([2, 3]));
            await Reject(new PlayerListPingPacket([new(local.NetworkId, TimeSpan.Zero)]));
            await Reject(new PlayerListPingPacket([new(local.NetworkId, TimeSpan.Zero), new(3, null)]));
        });
    }

    [Fact]
    public void InitialWorldLoadingLeavesLaterPlayPacketsQueued()
    {
        var connection = new InMemoryConnection();
        var game = CreateGame();
        var initial = TestEntities.Initial(TestEntities.Player(1));
        connection.Publish(initial);
        var update = new WorldUpdatePacket(1, [], [], [], []);
        connection.Publish(update);

        Assert.Same(initial, LoadInitialWorld(game, connection));
        Assert.True(connection.TryReceive(out var pending));
        Assert.Same(update, pending);
        game.World.Destroy();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DisconnectPreservesReasonBeforeOrAfterInitialMetadata(bool receivedMetadata)
    {
        var connection = new InMemoryConnection();
        var game = CreateGame();
        if (receivedMetadata)
        {
            var playerNetworkId = 1u;
            connection.Publish(
                TestEntities.Initial(TestEntities.Player(playerNetworkId)));
        }

        var reason = "Initial world loading was stopped.";
        connection.Publish(new DisconnectPacket(reason));

        RunOnClientThread(async () =>
        {
            if (receivedMetadata)
                await LoadInitialWorldAsync(game, connection);
            var error = await Assert.ThrowsAsync<ConnectionClosedException>(() => receivedMetadata
                ? game.ReceivePlayPacketsAsync(default)
                : LoadInitialWorldAsync(game, connection));
            Assert.Equal(reason, error.Message);
        });
        GetWorld(game)?.Destroy();
    }

    [Fact]
    public void WorldUpdateResetsInterpolationClock()
    {
        var game = CreateGame();
        var id = 1u;
        var initial = TestEntities.Initial(TestEntities.Player(id));
        game.InitializeWorld(initial);
        var world = game.World;
        game.ResetWorldTiming(initial.StepSeconds, 0);
        game.Camera.Yaw = -30;
        game.Camera.Pitch = 15;
        var position = new Vector3D<double>(1, 0, 0);
        var change = TestEntities.ChangePlayer(id, p =>
        {
            p.Position = position;
            p.Rotation = new(0, 1, 0, 0);
            p.Yaw = 45;
            p.Pitch = -10;
        });
        var update = new WorldUpdatePacket(1, [], [], [change], []);

        game.ApplyWorldUpdate(update, 10);

        Assert.Equal(position, world.Player.Position);
        Assert.Equal((45d, -10d), (world.Player.Yaw, world.Player.Pitch));
        Assert.Equal(new Quaternion<double>(0, 1, 0, 0), world.Player.Rotation);
        Assert.Equal((-30d, 15d), (game.Camera.Yaw, game.Camera.Pitch));
        Assert.Equal(0, game.GetInterpolationAlpha(9));
        Assert.Equal(0.5, game.GetInterpolationAlpha(10.025), 8);
        Assert.Equal(1, game.GetInterpolationAlpha(11));
        var destination = new Vector3D<double>(2, 0, 0);
        var next = TestEntities.ChangePlayer(id, p => p.Position = destination, position);
        game.ApplyWorldUpdate(new WorldUpdatePacket(201, [], [], [next], []), 20);
        Assert.Equal(201, world.Tick);
        Assert.Equal(position, world.Player.PreviousPosition);
        Assert.Equal(0.5, game.GetInterpolationAlpha(20.025), 8);
        game.ApplyWorldUpdate(new WorldUpdatePacket(202, [], [], [], []), 20.05);
        Assert.Equal(destination, world.Player.PreviousPosition);
        Assert.Throws<ConnectionClosedException>(() =>
            game.ApplyWorldUpdate(new WorldUpdatePacket(203, [id], [], [], []), 21));
        Assert.True(world.Player.IsInWorld);
        world.Destroy();
    }

    [Fact]
    public void DisplayTimeAdvancesWithoutUpdatesAndCorrectsAcrossMidnightByTheShortPath()
    {
        var world = TestEntities.Open(TestEntities.Initial(TestEntities.Player(1)) with
        {
            TimeOfDay = new TimeOnly(23, 58, 55)
        });
        world.ApplyTime(new WorldTimePacket(new TimeOnly(0, 0, 5), WorldTimeAction.Synchronize), 1);
        Assert.Equal(new TimeOnly(23, 59, 55), world.TimeOfDay);
        world.UpdateTime(1.5);
        Assert.Equal(new TimeOnly(0, 0, 30), world.TimeOfDay);
        world.UpdateTime(2);
        Assert.Equal(new TimeOnly(0, 1, 5), world.TimeOfDay);
        Assert.Equal(0, world.Tick);
        world.Destroy();
    }

    [Fact]
    public void TimePacketsApplyImmediatelyWithoutChangingInterpolationAndResumeFromThePausedClock()
    {
        var game = CreateGame();
        game.InitializeWorld(TestEntities.Initial(TestEntities.Player(1)) with { DayLengthTicks = 14_400 });
        game.ResetWorldTiming(0.05, 10);
        var set = new WorldTimePacket(new TimeOnly(18, 30), WorldTimeAction.Set);
        set.Type.Handle(game, set);
        Assert.Equal(set.TimeOfDay, game.World.TimeOfDay);
        Assert.Equal(0.5, game.GetInterpolationAlpha(10.025), 8);

        var pause = new WorldTimePacket(new TimeOnly(18, 32), WorldTimeAction.Pause);
        game.World.ApplyTime(pause, 1);
        game.World.UpdateTime(90);
        Assert.Equal(pause.TimeOfDay, game.World.TimeOfDay);
        game.World.ApplyTime(pause with { Action = WorldTimeAction.Resume }, 90);
        game.World.UpdateTime(91);
        Assert.Equal(new TimeOnly(18, 34), game.World.TimeOfDay);
        game.World.Destroy();
    }

    [Fact]
    public void TeleportOnlySnapsAnExistingReplicaWithoutWaitingForAWorldUpdate()
    {
        var game = CreateGame();
        game.InitializeWorld(TestEntities.Initial(TestEntities.Player(0)));
        var target = new Vector3D<double>(42, 16, 30);
        var packet = new EntityTeleportPacket(0, target);
        packet.Type.Handle(game, packet with { NetworkId = 1 });
        Assert.Single(game.World.Entities);
        Assert.Equal(Vector3D<double>.Zero, game.World.Player.Position);

        packet.Type.Handle(game, packet);
        var player = game.World.Player;
        Assert.Equal(target, player.Position);
        Assert.Equal(target, player.PreviousPosition);
        packet.Type.Handle(game, packet with { Look = PlayerLook.FromAngles(45, -20) });
        Assert.Equal((45d, -20d), (player.Yaw, player.Pitch));
        Assert.Equal((0d, 0d), (game.Camera.Yaw, game.Camera.Pitch));
        game.World.Destroy();
    }

    [Fact]
    public void EntryChecksWorldAndConfirmationBeforeDestroyingTheCurrentReplica()
    {
        var game = CreateGame();
        var initial = TestEntities.Initial(TestEntities.Player(0), 3);
        Assert.Throws<ConnectionClosedException>(() => game.EnterWorld(initial with { TeleportId = 1 }));
        game.InitializeWorld(initial);
        var original = game.World.Player;
        Assert.Throws<ConnectionClosedException>(() => game.EnterWorld(initial with { TeleportId = 2 }));
        Assert.Throws<ConnectionClosedException>(() => game.EnterWorld(initial with { WorldId = 4 }));
        Assert.True(original.IsInWorld);
        game.World.Destroy();
    }

    [Fact]
    public void ReplacingWorldKeepsConnectionAndCameraAndAppliesLaterPacketsToTheNewWorld()
    {
        RunOnClientThread(async () =>
        {
            var connection = new InMemoryConnection();
            var game = CreateGame();
            connection.Publish(TestEntities.Initial(TestEntities.Player(1)));
            await LoadInitialWorldAsync(game, connection);
            var firstWorld = game.World;
            var firstPlayer = firstWorld.Player;
            var camera = game.Camera;
            camera.FieldOfView = 85;
            Assert.Same(BuiltinItems.Stone, firstPlayer.HeldItem);
            Assert.Same(connection, GetConnection(game));
            var position = new Vector3D<double>(8, 6, 24);
            var next = new InitialWorldStatePacket(4, 10, 0.1, 7200, new TimeOnly(1, 30), true, 3,
                TestEntities.Player(2, position, 90, -15, BuiltinItems.Dirt));
            connection.Publish(next);
            Assert.Same(next, await game.ReceivePlayPacketsAsync(default));
            game.InitializeWorld(next);
            Assert.Same(connection, GetConnection(game));
            Assert.Same(camera, game.Camera);
            Assert.Equal(85d, camera.FieldOfView);
            Assert.Equal((position, 90d, -15d), (camera.Position, camera.Yaw, camera.Pitch));
            Assert.NotSame(firstWorld, game.World);
            Assert.Equal(4, game.World.Id);
            game.World.UpdateTime(game.DisplayTimeSeconds + 10);
            Assert.Equal(next.TimeOfDay, game.World.TimeOfDay);
            Assert.False(firstPlayer.IsInWorld);
            Assert.Equal(2u, game.World.Player.NetworkId);
            Assert.Same(BuiltinItems.Dirt, game.World.Player.HeldItem);
            Assert.Equal(0, game.World.Chunks.Count);

            var firstChunk = ChunkDataPacket.Capture(new Chunk(default));
            connection.Publish(new WorldUpdatePacket(11, [], [],
                [TestEntities.ChangePlayer(2, p => p.HeldItem = BuiltinItems.Grass)], []));
            connection.Publish(firstChunk);
            var laterChunk = ChunkDataPacket.Capture(new Chunk(new ChunkPos(1, 0, 0)));
            connection.Publish(laterChunk);
            connection.Publish(new WorldUpdatePacket(11, [], [], [], []));
            connection.Publish(new DisconnectPacket("finished"));
            var error = await Assert.ThrowsAsync<ConnectionClosedException>(() =>
                game.ReceivePlayPacketsAsync(default));
            Assert.Equal("finished", error.Message);
            Assert.Equal(2, game.World.Chunks.Count);
            Assert.Equal(11L, game.World.Tick);
            Assert.Same(BuiltinItems.Grass, game.World.Player.HeldItem);
            Assert.Same(BuiltinItems.Stone, firstPlayer.HeldItem);
            Assert.Equal(0L, firstWorld.Tick);
            game.World.Destroy();
        });
    }
}