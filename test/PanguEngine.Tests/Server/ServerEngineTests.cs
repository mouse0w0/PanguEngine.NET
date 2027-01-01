using System.Diagnostics;
using PanguEngine.Network;
using PanguEngine.Network.Packets;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.Network.Packets.Serverbound;
using PanguEngine.Registries;
using PanguEngine.Server;
using PanguEngine.Server.Game;
using PanguEngine.Tests.Client.Game;
using PanguEngine.Tests.Network;
using PanguEngine.World.Blocks;
using PanguEngine.World.Chunking;
using PanguEngine.World.Interaction;
using Silk.NET.Maths;

namespace PanguEngine.Tests.Server;

[Collection("Network globals")]
public sealed class ServerEngineTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    [Fact]
    public void InvalidLocalUsernameDoesNotConsumeTheConnectionSlot()
    {
        var server = new ServerEngine(false);
        Assert.Throws<InvalidDataException>(() => server.ConnectInMemory("invalid name"));
        server.ConnectInMemory();
    }

    [Fact]
    public async Task PausedShutdownDoesNotApplyPendingInput()
    {
        var server = new ServerEngine(false);
        var connection = server.ConnectInMemory();
        server.IsPaused = true;
        Assert.True(connection.TrySend(new PlayerInputPacket(Look: PlayerLook.FromAngles(42, 12),
            Action: InteractionAction.Attack)));
        server.RequestShutdown();
        server.IsPaused = false;
        server.Start();
        InitialWorldStatePacket initial;
        try
        {
            Assert.Same(TestRegistryBootstrap.CustomIdValue, TestRegistryBootstrap.CustomIdTable.Get(0));
            Assert.Same(BuiltinBlocks.Stone,
                BuiltinIdTables.Block.Get(BuiltinIdTables.Block.GetId(BuiltinBlocks.Stone)));
            initial = await Task.Run(() => ReceiveInitial(connection)).WaitAsync(Timeout);
        }
        finally
        {
            await Task.Run(server.Destroy).WaitAsync(Timeout);
        }

        Assert.True(connection.IsClosed);
        var closed = Assert.IsType<DisconnectPacket>(ReceiveNonChunkPacket(connection));
        Assert.NotEmpty(closed.Reason);
        Assert.Throws<ConnectionClosedException>(() => connection.WaitForPacket(TimeSpan.Zero));
        Assert.Throws<ConnectionClosedException>(() => connection.TryReceive(out _));
        Assert.Equal(initial.Tick, server.Tick);
        Assert.Same(TestRegistryBootstrap.CustomIdValue, TestRegistryBootstrap.CustomIdTable.Get(0));
    }

    [Fact]
    public async Task RuntimeFailureIsRethrownByReceiverAndShutdown()
    {
        var server = new ServerEngine(false);
        var connection = server.ConnectInMemory();
        server.Start();
        ArgumentOutOfRangeException actual;
        ArgumentOutOfRangeException shutdownError;
        using var stop = new CancellationTokenSource(Timeout);
        try
        {
            await Task.Run(() => ReceiveInitial(connection)).WaitAsync(Timeout);
            connection.TrySend(new PlayerInputPacket(Look: new PlayerLook(0, 90 << 24)));

            actual = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () =>
            {
                while (true)
                    await connection.WaitForPacketAsync(cancellationToken: stop.Token);
            });
        }
        finally
        {
            shutdownError = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
                server.DestroyAsync().WaitAsync(Timeout));
        }

        Assert.Same(actual, shutdownError);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ShutdownDrainsAcceptedInputWithoutExtraSimulation(bool pauseAfterShutdown)
    {
        var server = new ServerEngine(false);
        var connection = server.ConnectInMemory();
        var look = PlayerLook.FromAngles(42, 12);
        Assert.True(connection.TrySend(new PlayerInputPacket(PlayerMove.FromAxes(1, 0), look)));
        Assert.True(connection.TrySend(new PlayerInputPacket(Action: InteractionAction.Attack)));
        server.RequestShutdown();
        if (pauseAfterShutdown)
            server.IsPaused = true;
        server.Start();
        try
        {
            var initial = await Task.Run(() => ReceiveInitial(connection)).WaitAsync(Timeout);
            var result =
                Assert.IsType<InteractionResultPacket>(await Task.Run(() => ReceiveNonChunkPacket(connection))
                    .WaitAsync(Timeout));
            var final = Assert.IsType<WorldUpdatePacket>(await Task.Run(() => ReceiveNonChunkPacket(connection))
                .WaitAsync(Timeout));
            var closed =
                Assert.IsType<DisconnectPacket>(await Task.Run(() => ReceiveNonChunkPacket(connection))
                    .WaitAsync(Timeout));

            var world = TestEntities.Open(initial);
            var position = world.Player.Position;
            world.Apply(final);
            Assert.Equal((look.Yaw, look.Pitch), (world.Player.Yaw, world.Player.Pitch));
            Assert.Equal(position, world.Player.Position);
            world.Destroy();
            Assert.Equal(initial.Tick, final.Tick);
            Assert.Equal(InteractionAction.Attack, result.Action);
            Assert.NotEmpty(closed.Reason);
        }
        finally
        {
            await Task.Run(server.Destroy).WaitAsync(Timeout);
        }
    }

    [Fact]
    public void IdleWorldPublishesClockCorrectionsWithoutEntityUpdates()
    {
        var game = new ServerGame();
        var (player, connection) = MultiplayerGameTests.CreatePlayer(game, "Alice");
        for (var i = 0; i < 100; i++)
        {
            game.BeginTick();
            game.AdvanceTick();
            ServerEngine.PublishPlayUpdate(game, player);
            game.FinishPublication();
        }

        Assert.Equal(new WorldTimePacket(new TimeOnly(8, 5), WorldTimeAction.Synchronize),
            connection.WaitForPacket(TimeSpan.Zero));
        Assert.False(connection.TryReceive(out _));
        game.Destroy();
    }

    [Fact]
    public void IdleRoundsSkipWorldUpdatesUntilMovementAndAfterTheStopCorrection()
    {
        var game = new ServerGame();
        var (player, connection) = MultiplayerGameTests.CreatePlayer(game, "Alice", out var initial);
        var world = TestEntities.Open(initial);

        void Round(params ServerboundPacket[] input)
        {
            game.BeginTick();
            game.Apply(player, input);
            game.AdvanceTick();
            ServerEngine.PublishPlayUpdate(game, player);
            game.FinishPublication();
        }

        Round();
        Round();
        Assert.False(connection.TryReceive(out _));

        Round(new PlayerInputPacket(PlayerMove.FromAxes(1, 0), PlayerLook.FromAngles(0, 0)));
        world.Apply(Assert.IsType<WorldUpdatePacket>(connection.WaitForPacket(TimeSpan.Zero)));
        Assert.Equal(initial.Tick + 3, world.Tick);
        Assert.NotEqual(player.Entity.Position, world.Player.Position);

        Round(new PlayerInputPacket(default(PlayerMove)));
        world.Apply(Assert.IsType<WorldUpdatePacket>(connection.WaitForPacket(TimeSpan.Zero)));
        Assert.Equal(player.Entity.Position, world.Player.Position);
        Round();
        Assert.False(connection.TryReceive(out _));
        world.Destroy();
        game.Destroy();
    }

    [Fact]
    public async Task PausedRoundKeepsLookAndMovementRequiresNewInputOnResume()
    {
        var server = new ServerEngine(false);
        var connection = server.ConnectInMemory();
        var serverEndpoint = (IServerConnection)connection;
        server.IsPaused = true;
        var move = new PlayerInputPacket(PlayerMove.FromAxes(1, 0), PlayerLook.FromAngles(-90, 0));
        Assert.True(connection.TrySend(move));
        server.IsPaused = false;
        server.Start();
        try
        {
            var initial = await Task.Run(() => ReceiveInitial(connection)).WaitAsync(Timeout);
            var moving =
                Assert.IsType<WorldUpdatePacket>(await Task.Run(() => ReceiveNonChunkPacket(connection))
                    .WaitAsync(Timeout));
            var updates = new List<WorldUpdatePacket> { moving };
            server.IsPaused = true;
            Assert.True(connection.TrySend(new PlayerInputPacket(PlayerMove.FromAxes(-1, 0),
                PlayerLook.FromAngles(42, 12), InteractionAction.Attack)));
            using var deadline = new CancellationTokenSource(Timeout);
            while (serverEndpoint.IncomingCount != 0)
                await Task.Delay(1, deadline.Token);

            WorldTimePacket pause;
            while (true)
            {
                var packet = await connection.WaitForPacketAsync(cancellationToken: deadline.Token);
                if (packet is WorldTimePacket time)
                {
                    pause = time;
                    break;
                }

                var queued = Assert.IsType<WorldUpdatePacket>(packet);
                Assert.Equal(updates[^1].Tick + 1, queued.Tick);
                updates.Add(queued);
            }

            Assert.Equal(WorldTimeAction.Pause, pause.Action);
            server.IsPaused = false;
            Assert.Equal(pause with { Action = WorldTimeAction.Resume }, ReceiveNonChunkPacket(connection));
            var update =
                Assert.IsType<WorldUpdatePacket>(await Task.Run(() => ReceiveNonChunkPacket(connection))
                    .WaitAsync(Timeout));
            Assert.Equal(updates[^1].Tick + 1, update.Tick);
            var resumedTick = update.Tick;
            updates.Add(update);

            Assert.True(connection.TrySend(new PlayerInputPacket(Look: PlayerLook.FromAngles(90, 0),
                Action: InteractionAction.Pick)));
            var response = await connection.WaitForPacketAsync(cancellationToken: deadline.Token);
            Assert.Equal(InteractionAction.Pick, Assert.IsType<InteractionResultPacket>(response).Action);
            var looking = Assert.IsType<WorldUpdatePacket>(
                await connection.WaitForPacketAsync(cancellationToken: deadline.Token));

            Assert.True(connection.TrySend(new PlayerInputPacket(PlayerMove.FromAxes(1, 0), new PlayerLook())));
            update = Assert.IsType<WorldUpdatePacket>(await Task.Run(() => ReceiveNonChunkPacket(connection))
                .WaitAsync(Timeout));

            var world = TestEntities.Open(initial);
            var start = world.Player.Position;
            foreach (var queued in updates)
            {
                world.Apply(queued);
                Assert.Equal(queued.Tick < resumedTick ? (-90d, 0d) : (42d, 12d),
                    (world.Player.Yaw, world.Player.Pitch));
            }

            var stopped = world.Player.Position;
            Assert.NotEqual(start, stopped);
            Assert.InRange(Math.Abs(stopped.Z - world.Player.PreviousPosition.Z), 0d, 1d / 32768);
            world.Apply(looking);
            Assert.Equal(90, world.Player.Yaw);
            Assert.Equal(stopped, world.Player.Position);
            world.Apply(update);
            Assert.True(world.Player.Position.X > stopped.X);
            Assert.InRange(Math.Abs(stopped.Z - world.Player.Position.Z), 0d, 1d / 32768);
            world.Destroy();
        }
        finally
        {
            await Task.Run(server.Destroy).WaitAsync(Timeout);
        }
    }

    [Fact]
    public void PauseCommandSurvivesHostPauseChangesAndReportsTheCurrentViewWithoutAdvancingTime()
    {
        var server = new ServerEngine(false);
        var connection = server.ConnectInMemory();
        Assert.True(connection.TrySend(new ChatInputPacket("/pause")));
        Assert.True(connection.TrySend(new ChatInputPacket("/pause status")));
        server.Start();
        try
        {
            var initial = ReceiveInitial(connection);
            Assert.IsType<ChatMessagePacket>(ReceiveNonChunkPacket(connection));
            var beforePause = Assert.IsType<ChatMessagePacket>(ReceiveNonChunkPacket(connection)).Message.Text;
            Assert.Contains("running", beforePause);
            Assert.Contains($"Tick: {initial.Tick}", beforePause);
            Assert.True(server.IsPaused);
            server.IsPaused = true;
            server.IsPaused = false;
            Assert.True(server.IsPaused);

            Assert.True(connection.TrySend(new ChatInputPacket("/pause invalid")));
            var pause = Assert.IsType<WorldTimePacket>(ReceiveNonChunkPacket(connection));
            Assert.Equal(WorldTimeAction.Pause, pause.Action);
            var usage = Assert.IsType<ChatMessagePacket>(ReceiveNonChunkPacket(connection));
            Assert.Contains("/pause", usage.Message.Text);
            var pausedTick = initial.Tick + 1;
            Assert.Equal(pausedTick, server.Tick);
            Assert.True(connection.TrySend(new PlayerInputPacket(Look: PlayerLook.FromAngles(45, -12))));
            Assert.True(connection.TrySend(new ChatInputPacket("/pangu:pause status")));
            var status = Assert.IsType<ChatMessagePacket>(ReceiveNonChunkPacket(connection)).Message.Text;
            Assert.Contains("paused", status);
            Assert.Contains($"Tick: {pausedTick}", status);
            Assert.Contains("Yaw: 45", status);
            Assert.Contains("Pitch: -12", status);
            Assert.Equal(pausedTick, server.Tick);

            Assert.True(connection.TrySend(new ChatInputPacket("/pause")));
            Assert.IsType<ChatMessagePacket>(ReceiveNonChunkPacket(connection));
            Assert.Equal(pause with { Action = WorldTimeAction.Resume }, ReceiveNonChunkPacket(connection));
            var resumed = Assert.IsType<WorldUpdatePacket>(ReceiveNonChunkPacket(connection));
            Assert.False(server.IsPaused);
            Assert.Equal(pausedTick + 1, resumed.Tick);
        }
        finally
        {
            server.Destroy();
        }
    }

    [Fact]
    public async Task InMemoryClientLoadsWorldAndPlaysWithoutAHandshake()
    {
        var server = new ServerEngine(false) { IsPaused = true };
        server.Start();
        var connection = server.ConnectInMemory();
        try
        {
            await Task.Run(() => ClientGameTests.RunOnClientThread(async () =>
            {
                var game = ClientGameTests.CreateGame();
                var initial = await ClientGameTests.LoadInitialWorldAsync(game, connection);
                var world = game.World;
                using var stopReceiving = new CancellationTokenSource();
                Task? receiving = null;
                try
                {
                    Assert.Equal(0L, initial.Tick);
                    Assert.True(initial.IsPaused);
                    Assert.Throws<InvalidOperationException>(() => server.ConnectInMemory("AnotherPlayer"));
                    server.IsPaused = false;
                    Assert.True(connection.TrySend(new PlayerInputPacket(Look: PlayerLook.FromAngles(42, 12))));
                    receiving = game.ReceivePlayPacketsAsync(stopReceiving.Token);

                    var started = Stopwatch.GetTimestamp();
                    while (world.Player.Yaw != 42 && Stopwatch.GetElapsedTime(started) < Timeout)
                    {
                        await Task.Yield();
                    }

                    Assert.Equal((42d, 12d), (world.Player.Yaw, world.Player.Pitch));
                    var local = Assert.Single(game.OnlinePlayers);
                    Assert.Equal(local, game.LocalPlayer);
                    Assert.Null(local.Ping);
                }
                finally
                {
                    stopReceiving.Cancel();
                    if (receiving is not null)
                        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => receiving);
                    world.Destroy();
                }
            })).WaitAsync(Timeout);
        }
        finally
        {
            await Task.Run(server.Destroy).WaitAsync(Timeout);
            connection.Close();
        }
    }

    [Fact]
    public async Task InitialWorldSendsOnlyExistingChunksInTheInterestArea()
    {
        var server = new ServerEngine(false);
        var connection = server.ConnectInMemory();
        server.Start();
        try
        {
            await Task.Run(() => ReceiveInitial(connection)).WaitAsync(Timeout);
            var chunks = new List<ChunkDataPacket>();
            ClientboundPacket packet;
            do
            {
                packet = await Task.Run(() => connection.WaitForPacket(Timeout)).WaitAsync(Timeout);
                if (packet is ChunkDataPacket chunk)
                    chunks.Add(chunk);
            } while (packet is ChunkDataPacket);

            Assert.IsType<PlayerListAddPacket>(packet);
            Assert.Equal(new ChunkPos(0, 0, 1), chunks[0].Position);
            Assert.Contains(chunks, chunk => chunk.Position == new ChunkPos(0, 0, -3));
            Assert.DoesNotContain(chunks, chunk => chunk.Position.Z == -4);
        }
        finally
        {
            await Task.Run(server.Destroy).WaitAsync(Timeout);
            connection.Close();
        }
    }

    [Fact]
    public void JoiningAnEmptyInterestAreaWhilePausedPublishesAnEmptyUpdateWithoutAdvancingTime()
    {
        var game = new ServerGame();
        var chunks = game.WorldManager.DefaultWorld.Chunks;
        foreach (var position in chunks.EnumerateChunks().Select(chunk => chunk.Position).ToArray())
            chunks.RemoveChunk(position);
        var names = new PlayerNames();
        names.Reserve("Player");
        var connection = new InMemoryConnection();
        var session = new RemoteSession(connection, "Player", names);
        Player? player = null;

        game.BeginTick(paused: true);
        ServerEngine.CollectPlayPackets(game, session, ref player);

        var initial = Assert.IsType<InitialWorldStatePacket>(connection.WaitForPacket(TimeSpan.Zero));
        Assert.True(initial.IsPaused);
        var update = Assert.IsType<WorldUpdatePacket>(connection.WaitForPacket(TimeSpan.Zero));
        Assert.Equal(initial.Tick, update.Tick);
        Assert.Equal(0, game.Tick);
        Assert.Empty(update.Spawned);
        Assert.Empty(update.Changes);
        Assert.False(connection.TryReceive(out _));
        game.Destroy();
    }

    [Fact]
    public void PublishingCrossChunkUpdateSendsUnloadLoadAndUpdateInOrder()
    {
        var game = new ServerGame();
        var names = new PlayerNames();
        names.Reserve("Player");
        var connection = new InMemoryConnection();
        var session = new RemoteSession(connection, "Player", names);
        session.EnableCustomPackets();
        var player = game.PlayerManager.Add("Player", game.SpawnPlayerEntity(), session);
        game.InitializeInterest(player);
        var target = new BlockPos(0, 0, 96);
        player.World.SetBlock(target, BuiltinBlocks.Stone.DefaultState);
        player.World.SetBlock(new BlockPos(-16, 0, 96), BuiltinBlocks.Stone.DefaultState);
        player.World.SetBlock(new BlockPos(0, 16, 96), BuiltinBlocks.Stone.DefaultState);
        var moved = new Vector3D<double>(8, 22, 96);
        player.Entity.Position = moved;

        game.BeginTick();
        player.World.SetBlock(target, BuiltinBlocks.Dirt.DefaultState);
        game.AdvanceTick(advance: false);
        ServerEngine.PublishPlayUpdate(game, player);

        var unload = Assert.IsType<ChunkUnloadPacket>(connection.WaitForPacket(TimeSpan.Zero));
        var loads = new List<ChunkPos>();
        while (loads.Count < 3)
            loads.Add(Assert.IsType<ChunkDataPacket>(connection.WaitForPacket(TimeSpan.Zero)).Position);
        var update = Assert.IsType<WorldUpdatePacket>(connection.WaitForPacket(TimeSpan.Zero));
        Assert.Contains(new ChunkPos(0, 0, 0), unload.Positions);
        Assert.Equal([new ChunkPos(0, 1, 6), new ChunkPos(0, 0, 6), new ChunkPos(-1, 0, 6)], loads);
        Assert.Equal(target, Assert.Single(update.Changes).Position);
        game.Destroy();
    }

    [Fact]
    public async Task InMemoryInteractionsReplyInOrderBeforeWorldUpdate()
    {
        var server = new ServerEngine(false);
        var connection = server.ConnectInMemory();
        Assert.True(connection.TrySend(new PlayerInputPacket(PlayerMove.FromAxes(1, 0), new PlayerLook(),
            InteractionAction.Use)));
        Assert.True(connection.TrySend(new PlayerInputPacket(Action: InteractionAction.Attack)));
        server.Start();
        try
        {
            await Task.Run(() =>
            {
                ReceiveInitial(connection);
                var first = Assert.IsType<InteractionResultPacket>(ReceiveNonChunkPacket(connection));
                var second = Assert.IsType<InteractionResultPacket>(ReceiveNonChunkPacket(connection));
                Assert.Equal(InteractionAction.Use, first.Action);
                Assert.Equal(InteractionAction.Attack, second.Action);
                var update = Assert.IsType<WorldUpdatePacket>(ReceiveNonChunkPacket(connection));
                var next = Assert.IsType<WorldUpdatePacket>(ReceiveNonChunkPacket(connection));
                Assert.Equal(update.Tick + 1, next.Tick);
            }).WaitAsync(Timeout);
        }
        finally
        {
            await Task.Run(server.Destroy).WaitAsync(Timeout);
            connection.Close();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ShutdownSkipsWorldUpdateWithoutVisibleChanges(bool move)
    {
        var server = new ServerEngine(false);
        var connection = server.ConnectInMemory();
        Assert.True(connection.TrySend(new TestPlayPackets.EchoRequest(42)));
        Assert.True(connection.TrySend(new TeleportConfirmPacket(1)));
        if (move)
            Assert.True(connection.TrySend(new PlayerInputPacket(PlayerMove.FromAxes(1, 0))));
        server.RequestShutdown();
        server.Start();
        try
        {
            ReceiveInitial(connection);
            Assert.IsType<DisconnectPacket>(ReceiveNonChunkPacket(connection));
        }
        finally
        {
            server.Destroy();
            connection.Close();
        }
    }

    [Fact]
    public void InMemoryPlayDispatchesCustomRequestToTheSendingPlayer()
    {
        var server = new ServerEngine(false);
        var connection = server.ConnectInMemory("Alice");
        server.Start();
        try
        {
            ReceiveInitial(connection);
            Assert.True(connection.TrySend(new TestPlayPackets.EchoRequest(42)));

            var packet = ReceiveNonChunkPacket(connection);
            Assert.Equal(new TestPlayPackets.EchoReply("Alice", 42), Assert.IsType<TestPlayPackets.EchoReply>(packet));
        }
        finally
        {
            server.Destroy();
            connection.Close();
        }
    }

    private static InitialWorldStatePacket ReceiveInitial(IClientConnection connection) =>
        Assert.IsType<InitialWorldStatePacket>(connection.WaitForPacket(Timeout));

    private static ClientboundPacket ReceiveNonChunkPacket(IClientConnection connection)
    {
        ClientboundPacket packet;
        do
        {
            packet = connection.WaitForPacket(Timeout);
        } while (packet is ChunkDataPacket or ChunkUnloadPacket or PlayerListAddPacket);

        return packet;
    }
}