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
using PanguEngine.World.Entities;
using PanguEngine.World.Entities.Components;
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
        Assert.True(connection.TrySend(new InputStatePacket(0, 0, 42, 12)));
        Assert.True(connection.TrySend(new InteractionPacket(InteractionAction.Attack, 0, 0)));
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
            connection.TrySend(new InteractionPacket(InteractionAction.Attack, double.NaN, 0));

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
        var input = new InputStatePacket(0, 0, 42, 12);
        Assert.True(connection.TrySend(input));
        Assert.True(connection.TrySend(new InteractionPacket(InteractionAction.Attack, 0, 0)));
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

            var player = Assert.Single(final.Players).Pose;
            Assert.Equal((input.Yaw, input.Pitch), (player.Yaw, player.Pitch));
            Assert.Equal(initial.Player.Position, player.Position);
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
    public async Task PausedRoundDiscardsInputAndMovementRequiresNewInputOnResume()
    {
        var server = new ServerEngine(false);
        var connection = server.ConnectInMemory();
        var serverEndpoint = (IServerConnection)connection;
        server.IsPaused = true;
        Assert.True(connection.TrySend(new InputStatePacket(1, 0, -90, 0)));
        server.IsPaused = false;
        server.Start();
        try
        {
            var initial = await Task.Run(() => ReceiveInitial(connection)).WaitAsync(Timeout);
            var moving =
                Assert.IsType<WorldUpdatePacket>(await Task.Run(() => ReceiveNonChunkPacket(connection))
                    .WaitAsync(Timeout));
            var movingPose = Assert.Single(moving.Players).Pose;
            Assert.NotEqual(initial.Player.Position, movingPose.Position);
            Assert.Equal((-90d, 0d), (movingPose.Yaw, movingPose.Pitch));
            server.IsPaused = true;
            Assert.True(connection.TrySend(new InputStatePacket(-1, 0, 42, 12)));
            Assert.True(connection.TrySend(new InteractionPacket(InteractionAction.Attack, double.NaN, 0)));
            using var deadline = new CancellationTokenSource(Timeout);
            while (serverEndpoint.IncomingCount != 0)
                await Task.Delay(1, deadline.Token);

            var lastRunningUpdate = moving;
            while (connection.TryReceive(out var packet))
            {
                var queued = Assert.IsType<WorldUpdatePacket>(packet);
                Assert.Equal(lastRunningUpdate.Tick + 1, queued.Tick);
                var pose = Assert.Single(queued.Players).Pose;
                Assert.Equal((-90d, 0d), (pose.Yaw, pose.Pitch));
                lastRunningUpdate = queued;
            }

            var lastPose = Assert.Single(lastRunningUpdate.Players).Pose;

            server.IsPaused = false;
            var update =
                Assert.IsType<WorldUpdatePacket>(await Task.Run(() => ReceiveNonChunkPacket(connection))
                    .WaitAsync(Timeout));
            Assert.Equal(lastRunningUpdate.Tick + 1, update.Tick);
            Assert.Equal(lastPose, Assert.Single(update.Players).Pose);

            Assert.True(connection.TrySend(new InputStatePacket(1, 0, -90, 0)));
            var started = Stopwatch.GetTimestamp();
            while (Assert.Single(update.Players).Pose.Position == lastPose.Position &&
                   Stopwatch.GetElapsedTime(started) < Timeout)
                update = Assert.IsType<WorldUpdatePacket>(await Task.Run(() => ReceiveNonChunkPacket(connection))
                    .WaitAsync(Timeout));
            Assert.NotEqual(lastPose.Position, Assert.Single(update.Players).Pose.Position);
        }
        finally
        {
            await Task.Run(server.Destroy).WaitAsync(Timeout);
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
                    Assert.Throws<InvalidOperationException>(() => server.ConnectInMemory("AnotherPlayer"));
                    server.IsPaused = false;
                    Assert.True(connection.TrySend(new InputStatePacket(0, 0, 42, 12)));
                    receiving = game.ReceivePlayPacketsAsync(stopReceiving.Token);

                    var started = Stopwatch.GetTimestamp();
                    while (world.Player.Rotation.Yaw != 42 && Stopwatch.GetElapsedTime(started) < Timeout)
                    {
                        await Task.Yield();
                    }

                    Assert.Equal((42d, 12d), (world.Player.Rotation.Yaw, world.Player.Rotation.Pitch));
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

            Assert.IsType<WorldUpdatePacket>(packet);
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
        game.World.SetBlock(target, BuiltinBlocks.Stone.DefaultState);
        var moved = new Vector3D<double>(8, 22, 96);
        game.World.Entities.SetComponent(player.Entity.Handle, BuiltinEntityComponents.Position,
            new PositionComponent(moved, moved));

        game.BeginTick();
        game.World.SetBlock(target, BuiltinBlocks.Dirt.DefaultState);
        game.AdvanceTick(advance: false);
        ServerEngine.PublishPlayUpdate(game, player);

        var unload = Assert.IsType<ChunkUnloadPacket>(connection.WaitForPacket(TimeSpan.Zero));
        var load = Assert.IsType<ChunkDataPacket>(connection.WaitForPacket(TimeSpan.Zero));
        var update = Assert.IsType<WorldUpdatePacket>(connection.WaitForPacket(TimeSpan.Zero));
        Assert.Contains(new ChunkPos(0, 0, 0), unload.Positions);
        Assert.Equal(new ChunkPos(0, 0, 6), load.Position);
        Assert.Equal(target, Assert.Single(update.Changes).Position);
        game.Destroy();
    }

    [Fact]
    public async Task InMemoryInteractionsReplyInOrderBeforeWorldUpdate()
    {
        var server = new ServerEngine(false);
        var connection = server.ConnectInMemory();
        Assert.True(connection.TrySend(new InteractionPacket(InteractionAction.Use, 0, 0)));
        Assert.True(connection.TrySend(new InteractionPacket(InteractionAction.Attack, 0, 0)));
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

    [Fact]
    public void ShutdownWithOnlyCustomInputDoesNotPublishAFinalUpdate()
    {
        var server = new ServerEngine(false);
        var connection = server.ConnectInMemory();
        Assert.True(connection.TrySend(new TestPlayPackets.EchoRequest(42)));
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

            var started = Stopwatch.GetTimestamp();
            ClientboundPacket packet;
            do
            {
                var remaining = Timeout - Stopwatch.GetElapsedTime(started);
                Assert.True(remaining > TimeSpan.Zero);
                packet = connection.WaitForPacket(remaining);
            } while (packet is WorldUpdatePacket or ChunkDataPacket);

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
        } while (packet is ChunkDataPacket or ChunkUnloadPacket);

        return packet;
    }
}