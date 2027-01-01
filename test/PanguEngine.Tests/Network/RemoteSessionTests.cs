using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using PanguEngine.Audio;
using PanguEngine.Client.Game;
using PanguEngine.Client.World;
using PanguEngine.Modding;
using PanguEngine.Network;
using PanguEngine.Network.Packets;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.Network.Packets.Serverbound;
using PanguEngine.Registries;
using PanguEngine.Server;
using PanguEngine.Server.Game;
using PanguEngine.Tests.Client.Game;
using PanguEngine.Tests.Server;
using PanguEngine.Tests.World.Entities;
using PanguEngine.Versioning;
using PanguEngine.World.Blocks;
using PanguEngine.World.Chunking;
using PanguEngine.World.Entities;
using PanguEngine.World.Interaction;

namespace PanguEngine.Tests.Network;

[Collection("Network globals")]
public sealed class RemoteSessionTests
{
    [Fact]
    public async Task CancellingRemoteHandshakeClosesTheConnection()
    {
        await Task.Run(() => ClientGameTests.RunOnClientThread(async () =>
        {
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                var endpoint = (IPEndPoint)listener.LocalEndpoint;
                var game = ClientGameTests.CreateGame("Alice");
                var running = game.RunAsync(new NetworkAddress(endpoint.Address.ToString(), endpoint.Port),
                    []);
                using var accepted = await listener.AcceptTcpClientAsync(stop.Token);
                var prefix = new byte[NetworkLimits.MaxPrefixBytes];
                var frame = await TcpFraming.ReadAsync(accepted.GetStream(), prefix, stop.Token);
                Assert.NotNull(frame);
                Assert.Equal(new byte[] { 2, PacketCodec.ProtocolVersion }, frame!.Value.Body.ToArray());

                game.RequestClose();
                await running;

                Assert.Null(game.FailureReason);
                Assert.Null(await TcpFraming.ReadAsync(accepted.GetStream(), prefix, stop.Token));
            }
            finally
            {
                listener.Stop();
            }
        })).WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationOrInvalidMessageBeforeWorldMetadataDoesNotPublishGame(bool cancel)
    {
        await Task.Run(() => ClientGameTests.RunOnClientThread(async () =>
        {
            var manager = TestRegistryBootstrap.Manager;
            manager.AllocateIdTables();
            BlockStateIds.Build();
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                var endpoint = (IPEndPoint)listener.LocalEndpoint;
                var engine = ClientGameTests.CreateEngine();
                var game = new ClientGame(engine, "Alice");
                var loading = new ClientGameTests.TestStatusDisplay();
                var running = game.RunAsync(new NetworkAddress(endpoint.Address.ToString(), endpoint.Port), [],
                    loading);
                var connecting = loading.Text;
                var transport = new TcpConnection(await listener.AcceptTcpClientAsync(stop.Token));
                var server = new TcpServerConnection(transport);
                var preparing = server.PrepareAsync(new ContentManifestPacket(manager.ExportIdMappings()), [],
                    new PlayerNames());
                try
                {
                    Assert.True((await preparing.WaitAsync(stop.Token)).IsReady);
                    while (loading.Text == connecting)
                    {
                        stop.Token.ThrowIfCancellationRequested();
                        await Task.Yield();
                    }

                    await Task.Yield();
                    Assert.False(game.IsPlaying);
                    Assert.Null(engine.Game);
                    Assert.Throws<InvalidOperationException>(() => game.World);
                    if (cancel)
                        game.RequestClose();
                    else
                        Assert.True(server.TrySend(new WorldUpdatePacket(0, [], [], [], [])));
                    await running;
                    if (cancel)
                        Assert.Null(game.FailureReason);
                    else
                        Assert.Equal("Expected initial world metadata.", game.FailureReason);
                    Assert.Null(engine.Game);
                    Assert.Throws<InvalidOperationException>(() => game.World);
                    while (!transport.IsClosed)
                    {
                        stop.Token.ThrowIfCancellationRequested();
                        await Task.Yield();
                    }
                }
                finally
                {
                    await transport.DestroyAsync();
                }
            }
            finally
            {
                listener.Stop();
            }
        })).WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void ClosingInMemoryClientLeavesThePlayingSession()
    {
        TestRegistryBootstrap.Manager.AllocateIdTables();
        BlockStateIds.Build();
        var game = new ServerGame();
        var connection = new InMemoryConnection();
        var players = game.PlayerManager;
        var names = new PlayerNames();
        names.Reserve("Alice");
        try
        {
            var session = new RemoteSession(connection, "Alice", names);
            Player? player = null;
            Assert.Empty(ServerEngine.CollectPlayPackets(game, session, ref player));
            var initial = Assert.IsType<InitialWorldStatePacket>(connection.WaitForPacket(TimeSpan.Zero));
            var joinedPlayer = Assert.Single(players.OnlinePlayers);
            Assert.Equal((0, 0u, joinedPlayer.Entity.NetworkId),
                (initial.WorldId, initial.TeleportId, initial.Player.NetworkId));
            Assert.False(joinedPlayer.IsAwaitingTeleport);
            Assert.Equal(initial.Player.NetworkId, Assert.Single(joinedPlayer.KnownEntities));
            Assert.Same(player, joinedPlayer);
            Assert.Same(session, joinedPlayer.Session);

            connection.Close();
            Assert.Empty(ServerEngine.CollectPlayPackets(game, session, ref player));

            Assert.Null(player);
            Assert.Empty(players.OnlinePlayers);
            Assert.Same(session, joinedPlayer.Session);
            names.Reserve("ALICE");
        }
        finally
        {
            game.Destroy();
        }
    }

    [Fact]
    public void IncompatibleProtocolIsRejectedBeforeLogin()
    {
        TestRegistryBootstrap.Manager.AllocateIdTables();
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            using var peer = new SessionPeer(listener, new PlayerNames());
            peer.Send(ConnectionPhase.Handshake, new ClientHelloPacket(20));
            Assert.NotEmpty(Assert.IsType<DisconnectPacket>(peer.Read(ConnectionPhase.Handshake)).Reason);
            Assert.False(peer.Session.Preparation.WaitAsync(peer.Token).GetAwaiter().GetResult().IsReady);
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public void InMemoryRequestsKeepTheirOrderAndBatchBoundary()
    {
        var connection = new InMemoryConnection();
        var names = new PlayerNames();
        names.Reserve("Alice");
        var session = new RemoteSession(connection, "Alice", names);
        var place = new PlayerInputPacket(Action: InteractionAction.Use);
        var remove = new PlayerInputPacket(Action: InteractionAction.Attack);
        var input = new PlayerInputPacket(new PlayerMove());
        Assert.True(connection.TrySend(place));
        Assert.True(connection.TrySend(remove));
        Assert.True(session.TryReceiveBatch(out var first));
        Assert.True(connection.TrySend(input));
        Assert.True(session.TryReceiveBatch(out var second));

        Assert.Equal<ServerboundPacket>([place, remove], first);
        Assert.Same(input, Assert.Single(second));
    }

    [Theory]
    [InlineData(typeof(InitialWorldStatePacket))]
    [InlineData(typeof(ChunkDataPacket))]
    [InlineData(typeof(WorldUpdatePacket))]
    public void RejectedInitialWorldPacketDoesNotHandOffPlayInput(Type rejectedType)
    {
        TestRegistryBootstrap.Manager.AllocateIdTables();
        BlockStateIds.Build();
        var game = new ServerGame();
        try
        {
            if (rejectedType == typeof(WorldUpdatePacket))
            {
                var chunks = game.WorldManager.DefaultWorld.Chunks;
                foreach (var chunk in chunks.EnumerateChunks().ToArray())
                    chunks.RemoveChunk(chunk.Position);
            }

            var connection = new RejectingWorldConnection(rejectedType);
            var players = game.PlayerManager;
            var names = new PlayerNames();
            names.Reserve("Alice");
            var session = new RemoteSession(connection, "Alice", names);
            var initialEntityCount = game.WorldManager.DefaultWorld.Entities.Count;
            Player? player = null;

            Assert.Empty(ServerEngine.CollectPlayPackets(game, session, ref player));

            Assert.Equal(rejectedType, connection.LastSendAttempt?.GetType());
            Assert.Equal(0, connection.ReceiveAttempts);
            Assert.Null(player);
            Assert.Empty(players.OnlinePlayers);
            Assert.Equal(initialEntityCount, game.WorldManager.DefaultWorld.Entities.Count);
            Assert.False(session.TrySendCustom(new TestPlayPackets.EchoReply("Alice", 42)));
            Assert.True(session.IsClosing);
            Assert.Empty(ServerEngine.CollectPlayPackets(game, session, ref player));
            Assert.Throws<InvalidDataException>(() => names.Reserve("ALICE"));

            connection.IsClosed = true;
            Assert.Empty(ServerEngine.CollectPlayPackets(game, session, ref player));
            names.Reserve("ALICE");
        }
        finally
        {
            game.Destroy();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TcpTransferUsesTheLatestConfirmationInPausedAndFinalBatches(bool changeLook)
    {
        TestRegistryBootstrap.Manager.AllocateIdTables();
        BlockStateIds.Build();
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var game = new ServerGame();
        try
        {
            using var peer = new SessionPeer(listener, new PlayerNames());
            var session = peer.PreparePlay("Alice");
            long tick = 0;

            void Round(bool paused = false, bool shutdown = false) =>
                ServerEngine.RunDedicatedPlayRound(game, [session], paused, shutdown, ref tick);

            Round();
            Assert.IsType<InitialWorldStatePacket>(peer.Read(ConnectionPhase.Play));
            Assert.IsType<PlayerListAddPacket>(peer.ReadPlayPacket());
            var player = session.Player!;
            var home = player.World;
            var moon = game.WorldManager.Create(ResourceKey.Parse("example:moon"));
            player.Entity.Teleport(player.Entity.Position, 1, 2);
            var first = Assert.IsType<EntityTeleportPacket>(peer.Read(ConnectionPhase.Play));
            game.RequestPlayerTransfer(player, moon, player.Entity.Position, 10, 20);
            Round(paused: true);
            Assert.Same(home, player.World);
            Round();
            var entry = Assert.IsType<InitialWorldStatePacket>(peer.ReadPlayPacket());
            Assert.Equal(moon.Id, entry.WorldId);
            Assert.Equal(first.TeleportId + 1, entry.TeleportId);
            Assert.IsType<ChunkDataPacket>(peer.Read(ConnectionPhase.Play));
            Assert.Equal(tick, peer.ReadUpdate().Tick);
            var input = new PlayerInputPacket(PlayerMove.FromAxes(1, 0), PlayerLook.FromAngles(45, 15),
                InteractionAction.Pick);
            peer.Send(ConnectionPhase.Play, new TeleportConfirmPacket(first.TeleportId));
            peer.Send(ConnectionPhase.Play, input);
            Assert.True(SpinWait.SpinUntil(() => peer.Connection.IncomingCount == 2, TimeSpan.FromSeconds(5)));
            Round();
            Assert.True(player.IsAwaitingTeleport);
            Assert.Equal((10d, 20d, 0d), (player.Entity.Yaw, player.Entity.Pitch, player.Entity.MoveForward));

            peer.Send(ConnectionPhase.Play, new TeleportConfirmPacket(entry.TeleportId));
            peer.Send(ConnectionPhase.Play, input);
            Assert.True(SpinWait.SpinUntil(() => peer.Connection.IncomingCount == 2, TimeSpan.FromSeconds(5)));
            Round(paused: true);
            Assert.False(player.IsAwaitingTeleport);
            Assert.Equal((45d, 15d, 0d), (player.Entity.Yaw, player.Entity.Pitch, player.Entity.MoveForward));
            game.RequestPlayerTransfer(player, home, player.Entity.Position, 0, 0);
            Round();
            var returned = Assert.IsType<InitialWorldStatePacket>(peer.ReadPlayPacket());
            Assert.Equal(home.Id, returned.WorldId);
            Assert.Equal(entry.TeleportId + 1, returned.TeleportId);
            peer.ReadUpdate();
            Round(paused: true);
            var pause = Assert.IsType<WorldTimePacket>(peer.Read(ConnectionPhase.Play));
            Assert.Equal(WorldTimeAction.Pause, pause.Action);
            game.RequestPlayerTransfer(player, moon, default, 0, 0);
            peer.Send(ConnectionPhase.Play, input);
            peer.Send(ConnectionPhase.Play, new TeleportConfirmPacket(returned.TeleportId));
            peer.Send(ConnectionPhase.Play, changeLook ? input : input with { Look = null });
            Assert.True(SpinWait.SpinUntil(() => peer.Connection.IncomingCount == 3, TimeSpan.FromSeconds(5)));
            Round(shutdown: true);
            Assert.Same(home, player.World);
            Assert.Null(player.PendingTransfer);
            Assert.False(player.IsAwaitingTeleport);
            Assert.Equal(returned.Tick, tick);
            Assert.Equal(pause.TimeOfDay, home.TimeOfDay);
            Assert.IsType<InteractionResultPacket>(peer.Read(ConnectionPhase.Play));
            if (changeLook)
            {
                var final = Assert.IsType<WorldUpdatePacket>(peer.Read(ConnectionPhase.Play));
                Assert.Equal(returned.Tick, final.Tick);
                Assert.Equal(player.Entity.NetworkId, Assert.Single(final.Deltas).NetworkId);
            }

            Assert.IsType<DisconnectPacket>(peer.Read(ConnectionPhase.Play));
        }
        finally
        {
            listener.Stop();
            game.Destroy();
        }
    }

    [Theory]
    [InlineData(typeof(InitialWorldStatePacket))]
    [InlineData(typeof(ChunkDataPacket))]
    [InlineData(typeof(WorldUpdatePacket))]
    public void RejectedTransferStopsAtTheFailedPacketAndNeverRetries(Type rejectedType)
    {
        var game = new ServerGame();
        var connection = new RejectingWorldConnection(rejectedType) { Reject = false };
        var names = new PlayerNames();
        names.Reserve("Alice");
        var session = new RemoteSession(connection, "Alice", names);
        Player? player = null;
        ServerEngine.CollectPlayPackets(game, session, ref player);
        Assert.NotNull(player);
        var moon = game.WorldManager.Create(ResourceKey.Parse("example:moon"));
        var probe = moon.Entities.Spawn(EntityManagerTests.ProbeType.Create());
        probe.ServerTick = () => player.Entity.Position = new(9, 22, 24);
        game.RequestPlayerTransfer(player, moon, player.Entity.Position, 0, 0);
        game.AdvanceTick();
        connection.Reject = true;
        ServerEngine.PublishPlayUpdate(game, player);
        Assert.Equal(rejectedType, connection.LastSendAttempt?.GetType());
        Assert.True(session.IsClosing);
        var entered = rejectedType != typeof(InitialWorldStatePacket);
        Assert.Equal(entered, player.IsAwaitingTeleport);
        Assert.Equal(entered, player.KnownEntities.Contains(player.Entity.NetworkId));
        Assert.Equal(entered, player.JoiningStarts?.ContainsKey(player.Entity.NetworkId) == true);
        Assert.DoesNotContain(probe.NetworkId, player.KnownEntities);
        ServerEngine.PublishPlayUpdate(game, player);
        game.Destroy();
    }

    [Fact]
    public void ExcessiveRemoteFieldsRejectTheFirstUpdateAfterSuccessfulEntry()
    {
        var game = new ServerGame();
        var entity = game.WorldManager.DefaultWorld.Entities.Spawn(EntityManagerTests.ProbeType.Create());
        entity.Label = new string('x', NetworkLimits.MaxFrameBytes);
        var (player, connection) = MultiplayerGameTests.CreatePlayer(game, "Alice");
        Assert.Equal(player.Entity.NetworkId, Assert.Single(player.KnownEntities));
        ServerEngine.PublishPlayUpdate(game, player);
        Assert.IsType<DisconnectPacket>(connection.WaitForPacket(TimeSpan.Zero));
        Assert.DoesNotContain(entity.NetworkId, player.KnownEntities);
        Assert.True(player.Session.IsClosing);
        game.PlayerManager.Remove(player);
        Assert.Same(entity, Assert.Single(game.WorldManager.DefaultWorld.Entities));
        game.Destroy();
    }

    [Fact]
    public void RejectedWorldUpdateDoesNotCommitEntityOrChunkMembership()
    {
        var game = new ServerGame();
        var connection = new RejectingWorldConnection(typeof(WorldUpdatePacket)) { Reject = false };
        var names = new PlayerNames();
        names.Reserve("Alice");
        var session = new RemoteSession(connection, "Alice", names);
        var old = game.WorldManager.DefaultWorld.Entities.Spawn(EntityManagerTests.ProbeType.Create());
        old.Position = new(1, 0, 0);
        Player? joined = null;
        ServerEngine.CollectPlayPackets(game, session, ref joined);
        var player = Assert.Single(game.PlayerManager.OnlinePlayers);
        ServerEngine.PublishPlayUpdate(game, player);
        game.FinishPublication();
        connection.Reject = true;
        var target = new BlockPos(8, 16, 40);

        game.BeginTick();
        old.Destroy();
        var next = player.World.Entities.Spawn(EntityManagerTests.ProbeType.Create());
        player.Entity.Position = new(8.4, 22, 24);
        player.World.SetBlock(target, BuiltinBlocks.Stone.DefaultState);
        game.AdvanceTick();
        ServerEngine.PublishPlayUpdate(game, player);

        var update = Assert.IsType<WorldUpdatePacket>(connection.LastSendAttempt);
        Assert.Equal(target, Assert.Single(update.Changes).Position);
        Assert.Equal(old.NetworkId, Assert.Single(update.Removed));
        Assert.Equal(next.NetworkId, Assert.Single(update.Spawned).NetworkId);
        Assert.Contains(old.NetworkId, player.KnownEntities);
        Assert.DoesNotContain(next.NetworkId, player.KnownEntities);
        Assert.True(player.PendingCorrections.GetFields(player.Entity.NetworkId).IsEmpty);
        Assert.Null(player.JoiningStarts);
        Assert.DoesNotContain(target.ToChunkPos(), player.InterestChunks);
        Assert.True(session.IsClosing);
        ServerEngine.PublishPlayUpdate(game, player);
        game.Destroy();
    }

    [Fact]
    public void RejectedUpdateNeitherConsumesOldCorrectionsNorCommitsNewOnes()
    {
        var game = new ServerGame();
        var connection = new RejectingWorldConnection(typeof(WorldUpdatePacket)) { Reject = false };
        var names = new PlayerNames();
        names.Reserve("Alice");
        var session = new RemoteSession(connection, "Alice", names);
        var source = game.WorldManager.DefaultWorld.Entities.Spawn(TestEntities.WideType.Create());
        Player? joined = null;
        ServerEngine.CollectPlayPackets(game, session, ref joined);
        var player = Assert.Single(game.PlayerManager.OnlinePlayers);
        var (other, peer) = MultiplayerGameTests.CreatePlayer(game, "Bob", out var initial);
        var world = TestEntities.Open(initial);
        ServerEngine.PublishPlayUpdate(game, player);
        world.Apply(MultiplayerGameTests.Publish(other, peer));
        source.Field64 = 3;
        game.BeginPublication();
        ServerEngine.PublishPlayUpdate(game, player);
        ServerEngine.PublishPlayUpdate(game, other);
        game.FinishPublication();
        world.Apply(Assert.IsType<WorldUpdatePacket>(peer.WaitForPacket(TimeSpan.Zero)));

        connection.Reject = true;
        source.Field3 = 5;
        game.BeginPublication();
        ServerEngine.PublishPlayUpdate(game, player);
        ServerEngine.PublishPlayUpdate(game, other);
        game.FinishPublication();

        Assert.True(session.IsClosing);
        var rejected = Assert.IsType<WorldUpdatePacket>(connection.LastSendAttempt);
        Assert.Equal(new byte[] { 7, 4, 0x80, 1, 3 }, Assert.Single(rejected.Deltas).Fields.ToArray());
        Assert.Equal(new byte[] { 0x80, 1, 3 }, Assert.Single(game.CreateUpdate(player)!.Deltas).Fields.ToArray());
        var accepted = Assert.IsType<WorldUpdatePacket>(peer.WaitForPacket(TimeSpan.Zero));
        Assert.True(Assert.Single(rejected.Deltas).Fields.Equals(Assert.Single(accepted.Deltas).Fields));
        world.Apply(accepted);
        Assert.True(world.Entities.TryGetEntity(source.NetworkId, out var entity));
        var replica = Assert.IsType<TestEntities.WideEntity>(entity);
        Assert.Equal(3, replica.Field64);
        Assert.Equal(4, replica.Field3);
        ServerEngine.PublishPlayUpdate(game, other);
        world.Apply(Assert.IsType<WorldUpdatePacket>(peer.WaitForPacket(TimeSpan.Zero)));
        Assert.Equal(5, replica.Field3);
        world.Destroy();
        game.Destroy();
    }

    [Fact]
    public void RejectedControllingTeleportDoesNotStartWaitingOrApplyInFlightInput()
    {
        var game = new ServerGame();
        var connection = new RejectingWorldConnection(typeof(EntityTeleportPacket));
        var names = new PlayerNames();
        names.Reserve("Alice");
        var session = new RemoteSession(connection, "Alice", names);
        Player? player = null;
        ServerEngine.CollectPlayPackets(game, session, ref player);
        Assert.NotNull(player);

        var target = new BlockPos(10, 22, 22);
        player.World.SetBlock(target, BuiltinBlocks.Stone.DefaultState);
        game.BeginTick();
        game.Apply(player,
        [
            new ChatInputPacket("/tp 10.5 22.5 24.5 0 0"),
            new PlayerInputPacket(PlayerMove.FromAxes(1, 0), PlayerLook.FromAngles(-90, 0), InteractionAction.Attack)
        ]);

        var teleport = Assert.IsType<EntityTeleportPacket>(connection.LastSendAttempt);
        Assert.NotEqual(0u, teleport.TeleportId);
        Assert.True(session.IsClosing);
        Assert.False(player.IsAwaitingTeleport);
        Assert.Equal(teleport.Position, player.Entity.Position);
        Assert.Equal((0d, 0d, 0d), (player.Entity.Yaw, player.Entity.Pitch, player.Entity.MoveForward));
        Assert.Same(BuiltinBlocks.Stone.DefaultState, player.World.GetBlock(target));
        game.Destroy();
    }

    [Fact]
    public void RejectedTeleportClosesOnlyThatSessionAndDoesNotCommitItsNewBaseline()
    {
        var game = new ServerGame();
        var connection = new RejectingWorldConnection(typeof(EntityTeleportPacket));
        var names = new PlayerNames();
        names.Reserve("Alice");
        var session = new RemoteSession(connection, "Alice", names);
        var source = game.WorldManager.DefaultWorld.Entities.Spawn(BuiltinEntityTypes.Player.Create());
        source.Position = new(1, 0, 0);
        source.Yaw = 45;
        source.Pitch = 10;
        Player? player = null;
        ServerEngine.CollectPlayPackets(game, session, ref player);
        var (other, peer) = MultiplayerGameTests.CreatePlayer(game, "Bob", out var initial);
        var world = TestEntities.Open(initial);
        Assert.NotNull(player);
        ServerEngine.PublishPlayUpdate(game, player);
        world.Apply(MultiplayerGameTests.Publish(other, peer));
        game.FinishPublication();
        source.Position = new(1.4, 0, 0);
        ServerEngine.PublishPlayUpdate(game, player);
        world.Apply(MultiplayerGameTests.Publish(other, peer));
        game.FinishPublication();
        Assert.False(player.PendingCorrections.IsEmpty);

        source.Teleport(new(30, 0, 0), 90, -20);
        Assert.True(session.IsClosing);
        Assert.False(player.PendingCorrections.IsEmpty);
        Assert.True(other.PendingCorrections.IsEmpty);
        var teleport = Assert.IsType<EntityTeleportPacket>(peer.WaitForPacket(TimeSpan.Zero));
        Assert.Equal(0u, teleport.TeleportId);
        world.ApplyTeleport(teleport);
        source.Position = new(31, 0, 0);
        ServerEngine.PublishPlayUpdate(game, player);
        ServerEngine.PublishPlayUpdate(game, other);
        world.Apply(Assert.IsType<WorldUpdatePacket>(peer.WaitForPacket(TimeSpan.Zero)));
        Assert.True(world.Entities.TryGetEntity(source.NetworkId, out var replica));
        Assert.Equal(30, replica!.PreviousPosition.X);
        Assert.Equal(31, replica.Position.X);
        world.Destroy();
        game.Destroy();
    }

    [Fact]
    public async Task ClientSetupPreservesTheServerDisconnectReason()
    {
        TestRegistryBootstrap.Manager.AllocateIdTables();
        var timeout = TimeSpan.FromSeconds(5);
        using var stop = new CancellationTokenSource(timeout);
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var address = (IPEndPoint)listener.LocalEndpoint;
            var connecting = Task.Run(() =>
                TcpConnectionTests.ConnectToPlayAsync(address, "invalid name", TestRegistryBootstrap.Manager, []));
            var connection = new TcpConnection(await listener.AcceptTcpClientAsync(stop.Token));
            try
            {
                var endpoint = new TcpServerConnection(connection);
                var manifest = new ContentManifestPacket(TestRegistryBootstrap.Manager.ExportIdMappings());
                var preparation = endpoint.PrepareAsync(manifest, [], new PlayerNames());
                var error = await Assert.ThrowsAsync<ConnectionClosedException>(() => connecting.WaitAsync(timeout));
                Assert.Contains("Username", error.Message, StringComparison.Ordinal);
                Assert.False((await preparation.WaitAsync(timeout)).IsReady);
            }
            finally
            {
                connection.Destroy();
            }
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public void LoginOwnsNameAcrossConfigurationAndGameThreadHandoff()
    {
        TestRegistryBootstrap.Manager.AllocateIdTables();
        BlockStateIds.Build();
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var game = new ServerGame();
        var players = game.PlayerManager;
        var names = new PlayerNames();
        try
        {
            using var first = new SessionPeer(listener, names);
            Player? connectedPlayer = null;
            Assert.IsType<LoginSuccessPacket>(Login(first.Client, "Alice", first.Token));
            var ping = Assert.IsType<PingPacket>(first.Read(ConnectionPhase.Configuration));
            var receivedAt = Stopwatch.GetTimestamp();
            Assert.Null(first.Session.Ping);
            Assert.False(first.Session.Preparation.IsCompleted);
            Assert.Empty(ServerEngine.CollectPlayPackets(game, first.Session, ref connectedPlayer));
            Assert.Empty(players.OnlinePlayers);
            Assert.Throws<InvalidDataException>(() => names.Reserve("alice"));

            using (var duplicate = new SessionPeer(listener, names))
            {
                Assert.IsType<DisconnectPacket>(Login(duplicate.Client, "ALICE", duplicate.Token));
                duplicate.Session.Preparation.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
            }

            Assert.Throws<InvalidDataException>(() => names.Reserve("alice"));

            var delay = Stopwatch.GetElapsedTime(receivedAt);
            first.Send(ConnectionPhase.Configuration, new PongPacket(ping.Id));
            Assert.True(SpinWait.SpinUntil(() => first.Session.Ping.HasValue, TimeSpan.FromSeconds(2)));
            var initialPing = Assert.IsType<TimeSpan>(first.Session.Ping);
            Assert.True(initialPing >= delay);
            Assert.False(first.Session.Preparation.IsCompleted);
            first.Send(ConnectionPhase.Configuration, new ClientModsPacket([]));
            Assert.IsType<ContentManifestPacket>(first.Read(ConnectionPhase.Configuration));
            first.Send(ConnectionPhase.Configuration, new ContentReadyPacket());
            Assert.IsType<PlayStartPacket>(first.Read(ConnectionPhase.Configuration));
            var input = new PlayerInputPacket(PlayerMove.FromAxes(0.5, -1), PlayerLook.FromAngles(42.08, 12));
            first.Send(ConnectionPhase.Play, input);
            first.Session.Preparation.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
            first.Connection.WaitForFrame(TimeSpan.FromSeconds(5));
            Assert.Throws<InvalidDataException>(() => names.Reserve("alice"));
            Assert.Empty(players.OnlinePlayers);
            game.BeginTick();
            Assert.Equal(input,
                Assert.Single(ServerEngine.CollectPlayPackets(game, first.Session, ref connectedPlayer)));
            var player = Assert.Single(players.OnlinePlayers);
            Assert.Same(connectedPlayer, player);
            Assert.Equal(initialPing, player.Ping);
            Assert.True(players.TryGetPlayer("alice", out var found));
            Assert.Same(player, found);
            Assert.Same(first.Session, player.Session);
            var networkId = player.Entity.NetworkId;
            Assert.True(game.WorldManager.DefaultWorld.Entities.TryGetEntity(networkId, out var entity));
            Assert.Same(player.Entity, entity);
            Assert.Equal(player.Entity.NetworkId,
                Assert.IsType<InitialWorldStatePacket>(first.Read(ConnectionPhase.Play)).Player.NetworkId);
            Assert.Throws<InvalidDataException>(() => names.Reserve("alice"));
            game.AdvanceTick();

            first.Send(ConnectionPhase.Play, input);
            first.Send(ConnectionPhase.Play, new PlayerInputPacket(new PlayerMove(sbyte.MinValue, 0)));
            Assert.True(SpinWait.SpinUntil(() => first.Connection.IncomingCount == 2, TimeSpan.FromSeconds(5)));
            Assert.Empty(ServerEngine.CollectPlayPackets(game, first.Session, ref connectedPlayer));
            Assert.Null(connectedPlayer);
            Assert.Empty(players.OnlinePlayers);
            Assert.False(game.WorldManager.DefaultWorld.Entities.TryGetEntity(networkId, out _));
            Assert.False(player.Entity.IsInWorld);
            first.Connection.Close("The test stopped.");
            first.Session.ReleaseNameIfClosed();
            names.Reserve("alice");
            first.Session.ReleaseNameIfClosed();
            Assert.Throws<InvalidDataException>(() => names.Reserve("ALICE"));
        }
        finally
        {
            game.Destroy();
            listener.Stop();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConfigurationRejectsEarlyModsOrMismatchedPong(bool sendMods)
    {
        TestRegistryBootstrap.Manager.AllocateIdTables();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var peer = new SessionPeer(listener, new PlayerNames());
        Assert.IsType<LoginSuccessPacket>(Login(peer.Client, "Alice", peer.Token));
        var ping = Assert.IsType<PingPacket>(peer.Read(ConnectionPhase.Configuration));
        peer.Send(ConnectionPhase.Configuration, sendMods ? new ClientModsPacket([]) : new PongPacket(ping.Id + 1));

        Assert.IsType<DisconnectPacket>(peer.Read(ConnectionPhase.Configuration));
        Assert.False((await peer.Session.Preparation.WaitAsync(peer.Token)).IsReady);
        Assert.Null(peer.Session.Ping);
    }

    [Fact]
    public async Task MissingInitialPongTimesOutDuringTheHandshake()
    {
        TestRegistryBootstrap.Manager.AllocateIdTables();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var timeout = NetworkLimits.HandshakeTimeout + TimeSpan.FromSeconds(5);
        using var peer = new SessionPeer(listener, new PlayerNames(), timeout);
        Assert.IsType<LoginSuccessPacket>(Login(peer.Client, "Alice", peer.Token));
        Assert.IsType<PingPacket>(peer.Read(ConnectionPhase.Configuration));

        Assert.False((await peer.Session.Preparation.WaitAsync(peer.Token)).IsReady);
        Assert.True(Stopwatch.GetElapsedTime(peer.Connection.ConnectedAt) >=
                    NetworkLimits.HandshakeTimeout - TimeSpan.FromMilliseconds(100));
        Assert.IsType<DisconnectPacket>(peer.Read(ConnectionPhase.Configuration));
        Assert.Null(peer.Session.Ping);
    }

    [Fact]
    public void ClosingAfterConfigurationFailureReleasesTheUsername()
    {
        TestRegistryBootstrap.Manager.AllocateIdTables();
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var names = new PlayerNames();
        try
        {
            using (var peer = new SessionPeer(listener, names))
            {
                LoginAndReplyToPing(peer.Client, "Alice", peer.Token);
                peer.Send(ConnectionPhase.Configuration, new ContentReadyPacket());
                Assert.IsType<DisconnectPacket>(peer.Read(ConnectionPhase.Configuration));
                var (username, isReady) = peer.Session.Preparation.WaitAsync(peer.Token).GetAwaiter().GetResult();
                Assert.Equal("Alice", username);
                Assert.False(isReady);
            }

            names.Reserve("ALICE");
        }
        finally
        {
            listener.Stop();
        }
    }

    [Theory]
    [InlineData("1.2.3+build1", false, true)]
    [InlineData("1.2.3+build2", false, false)]
    [InlineData(null, false, false)]
    [InlineData("invalid", false, false)]
    [InlineData("1.2.3+build1", true, false)]
    public void ConfigurationChecksServerFullVersionsAndAllowsExtraClientMods(
        string? requiredVersion, bool duplicate, bool acceptedHello)
    {
        TestRegistryBootstrap.Manager.AllocateIdTables();
        BlockStateIds.Build();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            using var client = new TcpClient();
            client.ConnectAsync((IPEndPoint)listener.LocalEndpoint, deadline.Token).AsTask().GetAwaiter().GetResult();
            using var accepted = listener.AcceptTcpClientAsync(deadline.Token).AsTask().GetAwaiter().GetResult();
            var connection = new TcpConnection(accepted);
            ModInfo[] mods =
            [
                new("required", SemVersion.Parse("1.2.3+build1"), "TestMod.dll", "TestMod.Entry", [])
            ];
            var endpoint = new TcpServerConnection(connection);
            var manifest = new ContentManifestPacket(TestRegistryBootstrap.Manager.ExportIdMappings());
            var names = new PlayerNames();
            var session = new RemoteSession(endpoint, endpoint.PrepareAsync(manifest, mods, names), names);
            try
            {
                var clientMods = new List<ModVersionEntry> { new("extra", "9.0.0") };
                if (requiredVersion is not null)
                {
                    clientMods.Add(new ModVersionEntry("required", requiredVersion));
                    if (duplicate)
                        clientMods.Add(new ModVersionEntry("required", requiredVersion));
                }

                LoginAndReplyToPing(client, "Alice", deadline.Token);
                TcpFraming.WriteAsync(client.GetStream(),
                        TcpFraming.Encode(ConnectionPhase.Configuration, new ClientModsPacket(clientMods)),
                        deadline.Token)
                    .GetAwaiter().GetResult();
                var prefix = new byte[NetworkLimits.MaxPrefixBytes];
                var frame = TcpFraming.ReadAsync(client.GetStream(), prefix, deadline.Token).GetAwaiter().GetResult();
                var response = PacketCodec.ReadClientbound(ConnectionPhase.Configuration, frame!.Value.Body.Span);

                if (acceptedHello)
                    Assert.IsType<ContentManifestPacket>(response);
                else
                    Assert.NotEmpty(Assert.IsType<DisconnectPacket>(response).Reason);
            }
            finally
            {
                connection.Close("The test stopped.");
                session.Preparation.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
                session.ReleaseNameIfClosed();
                connection.Destroy();
            }
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public void ServerDisconnectBeforeHelloSendsOnlyFirstReason()
    {
        TestRegistryBootstrap.Manager.AllocateIdTables();
        BlockStateIds.Build();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            using var client = new TcpClient();
            client.ConnectAsync((IPEndPoint)listener.LocalEndpoint, deadline.Token).AsTask().GetAwaiter().GetResult();
            using var accepted = listener.AcceptTcpClientAsync(deadline.Token).AsTask().GetAwaiter().GetResult();
            var connection = new TcpConnection(accepted);
            var endpoint = new TcpServerConnection(connection);
            var manifest = new ContentManifestPacket(TestRegistryBootstrap.Manager.ExportIdMappings());
            var names = new PlayerNames();
            var session = new RemoteSession(endpoint, endpoint.PrepareAsync(manifest, [], names), names);
            try
            {
                var reason = "The server stopped before the handshake.";
                session.Disconnect(reason);
                endpoint.Disconnect("A later close reason.");

                var prefix = new byte[NetworkLimits.MaxPrefixBytes];
                var frame = TcpFraming.ReadAsync(client.GetStream(), prefix, deadline.Token).GetAwaiter().GetResult();
                var packet =
                    Assert.IsType<DisconnectPacket>(PacketCodec.ReadClientbound(ConnectionPhase.Handshake,
                        frame!.Value.Body.Span));
                Assert.Equal(reason, packet.Reason);
                Assert.Null(TcpFraming.ReadAsync(client.GetStream(), prefix, deadline.Token).GetAwaiter().GetResult());
            }
            finally
            {
                connection.Close("The test stopped.");
                session.Preparation.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
                connection.Destroy();
            }
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public void TruncatedPlayIdentifierDisconnectsBeforeTheNewPlayerIsAnnounced()
    {
        TestRegistryBootstrap.Manager.AllocateIdTables();
        BlockStateIds.Build();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var names = new PlayerNames();
        using var observer = new SessionPeer(listener, names);
        using var peer = new SessionPeer(listener, names);
        var game = new ServerGame();
        try
        {
            long tick = 0;
            var bob = observer.PreparePlay("Bob");
            ServerEngine.RunDedicatedPlayRound(game, [bob], true, false, ref tick);
            Assert.IsType<InitialWorldStatePacket>(observer.Read(ConnectionPhase.Play));
            Assert.Single(Assert.IsType<PlayerListAddPacket>(observer.ReadPlayPacket()).Players);

            var alice = peer.PreparePlay("Alice");
            peer.Client.GetStream().Write([1, 0x80]);
            peer.Connection.WaitForFrame(TimeSpan.FromSeconds(2));
            ServerEngine.RunDedicatedPlayRound(game, [bob, alice], false, false, ref tick);

            Assert.Null(alice.Player);
            Assert.IsType<InitialWorldStatePacket>(peer.Read(ConnectionPhase.Play));
            Assert.IsType<DisconnectPacket>(peer.ReadPlayPacket());
            var end = new TestPlayPackets.EchoReply("Bob", 42);
            Assert.True(observer.Session.TryPublish(end));
            Assert.Equal(end, observer.ReadPlayPacket());
        }
        finally
        {
            game.Destroy();
        }
    }

    [Fact]
    public async Task DuePingPrecedesQueuedWorldUpdatesOnASlowConnection()
    {
        TestRegistryBootstrap.Manager.AllocateIdTables();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var peer = new SessionPeer(listener, new PlayerNames(), TimeSpan.FromSeconds(20));
        peer.Client.ReceiveBufferSize = 64 * 1024;
        peer.PreparePlay("Alice");
        var update = TcpFraming.Encode(ConnectionPhase.Play,
            new WorldUpdatePacket(1, [], [], [new EntityDelta(1, false, new byte[256 * 1024])], []));
        const int count = 24;
        for (var i = 0; i < count; i++)
            Assert.True(peer.Connection.TrySend(update));
        var end = new TestPlayPackets.EchoReply("Alice", 42);
        Assert.True(peer.Session.TryPublish(end));

        await Task.Delay(NetworkLimits.PingInterval + TimeSpan.FromMilliseconds(100), peer.Token);
        var received = 0;
        ClientboundPacket packet;
        while ((packet = peer.Read(ConnectionPhase.Play)) is WorldUpdatePacket)
            received++;

        var ping = Assert.IsType<PingPacket>(packet);
        Assert.InRange(received, 1, count - 1);
        var before = peer.Connection.Statistics.ReceivedPackets;
        peer.Send(ConnectionPhase.Play, new PongPacket(ping.Id));
        Assert.True(SpinWait.SpinUntil(() => peer.Connection.Statistics.ReceivedPackets > before,
            TimeSpan.FromSeconds(2)));
        Assert.Equal(0, peer.Connection.IncomingCount);
        while ((packet = peer.Read(ConnectionPhase.Play)) is not TestPlayPackets.EchoReply)
        {
            if (packet is PingPacket next)
                peer.Send(ConnectionPhase.Play, new PongPacket(next.Id));
            else
            {
                Assert.IsType<WorldUpdatePacket>(packet);
                received++;
            }
        }

        Assert.Equal(count, received);
        Assert.Equal(end, packet);
    }

    [Fact]
    public async Task ProbeTrafficKeepsPlayAliveWithoutExtendingThePongDeadline()
    {
        var manager = TestRegistryBootstrap.Manager;
        manager.AllocateIdTables();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var endpoint = (IPEndPoint)listener.LocalEndpoint;
        var client = await TcpClientConnection.ConnectAsync(endpoint.Address.ToString(), endpoint.Port, stop.Token);
        var transport = new TcpConnection(await listener.AcceptTcpClientAsync(stop.Token));
        try
        {
            var server = new TcpServerConnection(transport);
            var preparing = server.PrepareAsync(new ContentManifestPacket(manager.ExportIdMappings()), [],
                new PlayerNames());
            await client.SetupAsync("Alice", manager, [], stop.Token);
            Assert.True((await preparing.WaitAsync(stop.Token)).IsReady);
            var before = transport.Statistics.ReceivedPackets;

            using var cancel = new CancellationTokenSource();
            var cancelled = client.WaitForPacketAsync(cancellationToken: cancel.Token).AsTask();
            cancel.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);

            var waiting = client.WaitForPacketAsync(cancellationToken: stop.Token).AsTask();
            using var delayed = new SessionPeer(listener, new PlayerNames(), TimeSpan.FromSeconds(45));
            delayed.PreparePlay("Bob");
            var initialPing = Assert.IsType<TimeSpan>(delayed.Session.Ping);
            var expired = Assert.IsType<PingPacket>(delayed.Read(ConnectionPhase.Play));
            var halfTimeout = NetworkLimits.FrameTimeout / 2;
            await Task.Delay(halfTimeout, stop.Token);
            delayed.Send(ConnectionPhase.Play, new PongPacket(long.MaxValue));
            await Task.Delay(halfTimeout + TimeSpan.FromSeconds(1), stop.Token);
            delayed.Send(ConnectionPhase.Play, new PongPacket(expired.Id));
            delayed.Send(ConnectionPhase.Play, new TeleportConfirmPacket(1));
            await delayed.Connection.WaitForFrameAsync(TimeSpan.FromSeconds(2), stop.Token);
            Assert.True(delayed.Session.TryReceiveBatch(out var batch));
            Assert.IsType<TeleportConfirmPacket>(Assert.Single(batch));
            Assert.Equal(initialPing, delayed.Session.Ping);

            Assert.True(transport.Statistics.ReceivedPackets > before);
            var reply = new TestPlayPackets.EchoReply("Alice", 42);
            Assert.True(server.TrySend(reply));
            Assert.Equal(reply, await waiting);
        }
        finally
        {
            await client.CloseAsync();
            await transport.DestroyAsync();
        }
    }

    [Fact]
    public void PausedPlayerListReportsTheLatestMatchedRoundTripTime()
    {
        TestRegistryBootstrap.Manager.AllocateIdTables();
        BlockStateIds.Build();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var names = new PlayerNames();
        using var peer = new SessionPeer(listener, names, TimeSpan.FromSeconds(25));
        var session = peer.PreparePlay("Alice");
        var game = new ServerGame();
        try
        {
            long tick = 0;
            var sessions = new List<ServerEngine.DedicatedSession> { session };
            void Round() => ServerEngine.RunDedicatedPlayRound(game, sessions, true, false, ref tick);
            Round();
            var player = session.Player!;
            Assert.IsType<InitialWorldStatePacket>(peer.Read(ConnectionPhase.Play));
            var initialPing = Assert.IsType<TimeSpan>(player.Ping);
            var local = Assert.Single(Assert.IsType<PlayerListAddPacket>(peer.ReadPlayPacket()).Players);
            Assert.Equal(TimeSpan.FromMilliseconds((int)initialPing.TotalMilliseconds), local.Ping);
            var started = Stopwatch.GetTimestamp();
            var first = Assert.IsType<PingPacket>(peer.Read(ConnectionPhase.Play));
            var second = Assert.IsType<PingPacket>(peer.Read(ConnectionPhase.Play));

            void Reply(long id)
            {
                peer.Send(ConnectionPhase.Play, new PongPacket(id));
                peer.Send(ConnectionPhase.Play, new TeleportConfirmPacket(1));
                peer.Connection.WaitForFrame(TimeSpan.FromSeconds(2));
                Assert.True(session.Session.TryReceiveBatch(out var packets));
                Assert.IsType<TeleportConfirmPacket>(Assert.Single(packets));
            }

            Reply(first.Id + 1);
            Assert.Equal(initialPing, player.Ping);
            Reply(first.Id);
            Assert.True(player.Ping >= NetworkLimits.PingInterval - TimeSpan.FromMilliseconds(100));
            Reply(second.Id);
            var measured = Assert.IsType<TimeSpan>(player.Ping);
            Assert.True(measured < NetworkLimits.PingInterval);
            Reply(second.Id);
            Assert.Equal(measured, player.Ping);

            using var bob = new SessionPeer(listener, names, TimeSpan.FromSeconds(15));
            var bobSession = bob.PreparePlay("Bob");
            sessions.Add(bobSession);
            Round();
            var bobId = bobSession.Player!.NetworkId;
            Assert.Equal(bobId,
                Assert.Single(Assert.IsType<PlayerListAddPacket>(peer.ReadPlayPacket()).Players).NetworkId);
            Assert.IsType<InitialWorldStatePacket>(bob.Read(ConnectionPhase.Play));
            Assert.Equal(2, Assert.IsType<PlayerListAddPacket>(bob.ReadPlayPacket()).Players.Count);

            var remaining = NetworkLimits.PlayerListPingInterval - Stopwatch.GetElapsedTime(started);
            if (remaining > TimeSpan.Zero)
                Thread.Sleep(remaining + TimeSpan.FromMilliseconds(20));
            bob.Connection.Close("Bob left.");
            using var carol = new SessionPeer(listener, names);
            var carolSession = carol.PreparePlay("Carol");
            sessions.Add(carolSession);
            Round();
            var end = new TestPlayPackets.EchoReply("end", 42);
            Assert.True(peer.Session.TryPublish(end));
            Assert.True(carol.Session.TryPublish(end));

            Assert.Equal(bobId, Assert.Single(Assert.IsType<PlayerListRemovePacket>(peer.ReadPlayPacket()).NetworkIds));
            var joined = Assert.Single(Assert.IsType<PlayerListAddPacket>(peer.ReadPlayPacket()).Players);
            Assert.Equal(carolSession.Player!.NetworkId, joined.NetworkId);
            var carolPing = Assert.IsType<TimeSpan>(carolSession.Player.Ping);
            Assert.Equal(TimeSpan.FromMilliseconds((int)carolPing.TotalMilliseconds), joined.Ping);
            var pings = Assert.IsType<PlayerListPingPacket>(peer.ReadPlayPacket()).Pings.ToDictionary(p => p.NetworkId);
            Assert.Equal(2, pings.Count);
            Assert.Equal(TimeSpan.FromMilliseconds((int)measured.TotalMilliseconds), pings[player.NetworkId].Ping);
            Assert.Equal(joined.Ping, pings[joined.NetworkId].Ping);
            Assert.Equal(end, peer.ReadPlayPacket());

            Assert.IsType<InitialWorldStatePacket>(carol.Read(ConnectionPhase.Play));
            var initial = Assert.IsType<PlayerListAddPacket>(carol.ReadPlayPacket()).Players;
            Assert.Equal(2, initial.Count);
            Assert.Contains(joined, initial);
            Assert.Contains(new PlayerInfo(player.NetworkId, "Alice", pings[player.NetworkId].Ping), initial);
            Assert.Equal(end, carol.ReadPlayPacket());
        }
        finally
        {
            game.Destroy();
        }
    }

    [Fact]
    public void PausedMembershipBatchesChangesAcrossWorldsAndRemovesBeforeSameNameRejoin()
    {
        TestRegistryBootstrap.Manager.AllocateIdTables();
        BlockStateIds.Build();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var game = new ServerGame();
        var names = new PlayerNames();
        try
        {
            using var alice = new SessionPeer(listener, names);
            using var bob = new SessionPeer(listener, names);
            using var carol = new SessionPeer(listener, names);
            var nextId = typeof(PlayerManager).GetField("_nextNetworkId",
                BindingFlags.Instance | BindingFlags.NonPublic)!;
            nextId.SetValue(game.PlayerManager, uint.MaxValue);
            var sessions = new List<ServerEngine.DedicatedSession> { alice.PreparePlay("Alice") };
            long tick = 0;
            void Round(bool paused) => ServerEngine.RunDedicatedPlayRound(game, sessions, paused, false, ref tick);

            Round(false);
            Assert.IsType<InitialWorldStatePacket>(alice.Read(ConnectionPhase.Play));
            var initial = Assert.Single(Assert.IsType<PlayerListAddPacket>(alice.ReadPlayPacket()).Players);
            Assert.Equal(uint.MaxValue, initial.NetworkId);
            var player = sessions[0].Player!;
            var moon = game.WorldManager.Create(ResourceKey.Parse("example:moon"));
            game.RequestPlayerTransfer(player, moon, player.Entity.Position, 10, 20);
            Round(false);
            Assert.IsType<InitialWorldStatePacket>(alice.Read(ConnectionPhase.Play));
            Assert.IsType<WorldUpdatePacket>(alice.ReadPlayPacket());
            Assert.Same(moon, player.World);
            Assert.Equal(initial.NetworkId, player.NetworkId);
            Assert.True(game.PlayerManager.TryGetPlayer(initial.NetworkId, out var transferred));
            Assert.Same(player, transferred);

            var bobSession = bob.PreparePlay("Bob");
            sessions.Add(bobSession);
            sessions.Add(carol.PreparePlay("Carol"));
            Round(true);
            Assert.Equal(0u, bobSession.Player!.NetworkId);
            var expected = game.PlayerManager.OnlinePlayers.ToDictionary(p => p.NetworkId, p => p.Username);
            Assert.Equal(3, expected.Count);
            foreach (var peer in new[] { bob, carol })
            {
                Assert.IsType<InitialWorldStatePacket>(peer.Read(ConnectionPhase.Play));
                var players = Assert.IsType<PlayerListAddPacket>(peer.ReadPlayPacket()).Players;
                Assert.Equal(expected, players.ToDictionary(p => p.NetworkId, p => p.Username));
            }

            expected.Remove(player.NetworkId);
            var added = Assert.IsType<PlayerListAddPacket>(alice.ReadPlayPacket()).Players;
            Assert.Equal(expected, added.ToDictionary(p => p.NetworkId, p => p.Username));

            bob.Connection.Close("Bob left.");
            ServerEngine.CollectPlayPackets(game, bob.Session, ref bobSession.Player);
            Assert.False(game.PlayerManager.TryGetPlayer(0u, out _));
            carol.Connection.Close("Carol left.");
            nextId.SetValue(game.PlayerManager, uint.MaxValue);
            using var returning = new SessionPeer(listener, names);
            sessions.Add(returning.PreparePlay("BOB"));
            Round(true);
            var removed = Assert.IsType<PlayerListRemovePacket>(alice.ReadPlayPacket()).NetworkIds;
            Assert.True(expected.Keys.ToHashSet().SetEquals(removed));
            var rejoined = Assert.Single(Assert.IsType<PlayerListAddPacket>(alice.ReadPlayPacket()).Players);
            Assert.Equal("BOB", rejoined.Username);
            Assert.Equal(2u, rejoined.NetworkId);
            Assert.IsType<InitialWorldStatePacket>(returning.Read(ConnectionPhase.Play));
            var roster = Assert.IsType<PlayerListAddPacket>(returning.ReadPlayPacket()).Players;
            Assert.Equal(2, roster.Count);
            Assert.Contains(rejoined, roster);
            Assert.Contains(initial, roster);
        }
        finally
        {
            game.Destroy();
        }
    }

    [Fact]
    public void DepartedIdsStayReservedWhilePausedUntilUpdatesAreQueuedOrAllObserversLeave()
    {
        TestRegistryBootstrap.Manager.AllocateIdTables();
        BlockStateIds.Build();
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var game = new ServerGame();
        var names = new PlayerNames();

        uint AllocateFrom(uint networkId)
        {
            typeof(EntityManager).GetField("_nextNetworkId", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(game.WorldManager.DefaultWorld.Entities, networkId);
            var probe = game.SpawnPlayerEntity();
            var allocated = probe.NetworkId;
            probe.Destroy();
            return allocated;
        }

        try
        {
            using var alice = new SessionPeer(listener, names);
            using var bob = new SessionPeer(listener, names);
            using var carol = new SessionPeer(listener, names);
            var sessions = new[] { alice.PreparePlay("Alice"), bob.PreparePlay("Bob"), carol.PreparePlay("Carol") };
            long tick = 0;
            ServerEngine.RunDedicatedPlayRound(game, sessions, paused: false, shutdown: false, ref tick);
            var aliceId = sessions[0].Player!.Entity.NetworkId;
            var bobId = sessions[1].Player!.Entity.NetworkId;
            foreach (var peer in new[] { bob, carol })
            {
                var initial = Assert.IsType<InitialWorldStatePacket>(peer.Read(ConnectionPhase.Play));
                Assert.NotEqual(aliceId, initial.Player.NetworkId);
                Assert.Contains(peer.ReadUpdate().Spawned, state => state.NetworkId == aliceId);
            }

            alice.Connection.Close("Alice left.");
            ServerEngine.RunDedicatedPlayRound(game, sessions, paused: true, shutdown: false, ref tick);
            Assert.Null(sessions[0].Player);
            Assert.NotEqual(aliceId, AllocateFrom(aliceId));

            ServerEngine.RunDedicatedPlayRound(game, sessions, paused: false, shutdown: false, ref tick);
            Assert.Equal(aliceId, AllocateFrom(aliceId));
            foreach (var update in new[] { bob.ReadUpdate(), carol.ReadUpdate() })
            {
                Assert.Equal(tick, update.Tick);
                Assert.Equal(aliceId, Assert.Single(update.Removed));
            }

            bob.Connection.Close("Bob left.");
            ServerEngine.RunDedicatedPlayRound(game, sessions, paused: true, shutdown: false, ref tick);
            Assert.Null(sessions[1].Player);
            Assert.NotEqual(bobId, AllocateFrom(bobId));
            carol.Connection.Close("Carol left.");
            ServerEngine.RunDedicatedPlayRound(game, sessions, paused: true, shutdown: false, ref tick);
            Assert.Empty(game.PlayerManager.OnlinePlayers);
            Assert.Equal(bobId, AllocateFrom(bobId));
        }
        finally
        {
            game.Destroy();
            listener.Stop();
        }
    }

    [Fact]
    public void DedicatedPauseProcessesLookInOrderAndLetsAnotherPlayerResumeTheNextRound()
    {
        TestRegistryBootstrap.Manager.AllocateIdTables();
        BlockStateIds.Build();
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var server = new ServerEngine(true);
        var game = new ServerGame(server);
        var names = new PlayerNames();
        try
        {
            using var alice = new SessionPeer(listener, names);
            using var bob = new SessionPeer(listener, names);
            var sessions = new[] { alice.PreparePlay("Alice"), bob.PreparePlay("Bob") };
            long tick = 0;
            void RunRound() => ServerEngine.RunDedicatedPlayRound(game, sessions, server.IsPaused, false, ref tick);

            RunRound();
            alice.ReadUpdate();
            var observer = TestEntities.Open(Assert.IsType<InitialWorldStatePacket>(bob.Read(ConnectionPhase.Play)));
            observer.Apply(bob.ReadUpdate());
            var player = sessions[0].Player!.Entity;
            var start = player.Position;
            player.Teleport(start, 120, -20);
            var teleport = Assert.IsType<EntityTeleportPacket>(alice.Read(ConnectionPhase.Play));
            observer.ApplyTeleport(Assert.IsType<EntityTeleportPacket>(bob.Read(ConnectionPhase.Play)));
            alice.Send(ConnectionPhase.Play, new ChatInputPacket("/pause"));
            alice.Connection.WaitForFrame(TimeSpan.FromSeconds(5));
            RunRound();
            Assert.True(server.IsPaused);
            Assert.IsType<ChatMessagePacket>(alice.Read(ConnectionPhase.Play));
            var pausedTick = tick;

            alice.Send(ConnectionPhase.Play, new PlayerInputPacket(PlayerMove.FromAxes(0, 1),
                PlayerLook.FromAngles(30, 10), InteractionAction.Use));
            alice.Send(ConnectionPhase.Play, new ChatInputPacket("/pause status"));
            alice.Send(ConnectionPhase.Play, new TeleportConfirmPacket(teleport.TeleportId));
            alice.Send(ConnectionPhase.Play, new PlayerInputPacket(PlayerMove.FromAxes(1, 0),
                PlayerLook.FromAngles(45, -10), InteractionAction.Attack));
            alice.Send(ConnectionPhase.Play, new ChatInputPacket("Hello"));
            alice.Send(ConnectionPhase.Play, new ChatInputPacket("/pause status"));
            alice.Send(ConnectionPhase.Play, new PlayerInputPacket(Look: PlayerLook.FromAngles(90, 15)));
            bob.Send(ConnectionPhase.Play, new ChatInputPacket("/pause"));
            bob.Send(ConnectionPhase.Play, new ChatInputPacket("/tp 1 2 3"));
            bob.Send(ConnectionPhase.Play, new ChatInputPacket("/pause status"));
            Assert.True(SpinWait.SpinUntil(() => alice.Connection.IncomingCount == 7 &&
                                                 bob.Connection.IncomingCount == 3, TimeSpan.FromSeconds(5)));
            RunRound();
            Assert.False(server.IsPaused);
            Assert.Equal(pausedTick, tick);
            var pause = Assert.IsType<WorldTimePacket>(alice.Read(ConnectionPhase.Play));
            Assert.Equal(WorldTimeAction.Pause, pause.Action);
            Assert.Equal(game.WorldManager.DefaultWorld.TimeOfDay, pause.TimeOfDay);
            Assert.Equal(pause, bob.Read(ConnectionPhase.Play));
            var beforeConfirm = Assert.IsType<ChatMessagePacket>(alice.Read(ConnectionPhase.Play)).Message.Text;
            Assert.Contains("Yaw: 120", beforeConfirm);
            Assert.Contains("Pitch: -20", beforeConfirm);
            var status = Assert.IsType<ChatMessagePacket>(alice.Read(ConnectionPhase.Play)).Message.Text;
            Assert.Contains("Yaw: 45", status);
            Assert.IsType<ChatMessagePacket>(bob.Read(ConnectionPhase.Play));
            var beforeResume = Assert.IsType<ChatMessagePacket>(bob.Read(ConnectionPhase.Play)).Message.Text;
            Assert.Contains("paused", beforeResume);
            Assert.Contains($"Tick: {pausedTick}", beforeResume);
            Assert.Equal((90d, 15d), (player.Yaw, player.Pitch));
            Assert.Equal((0d, 0d), (player.MoveForward, player.MoveRight));
            Assert.Equal(observer.Player.Position, sessions[1].Player!.Entity.Position);

            RunRound();
            Assert.Equal(pause with { Action = WorldTimeAction.Resume }, alice.Read(ConnectionPhase.Play));
            Assert.Equal(pausedTick + 1, alice.ReadUpdate().Tick);
            observer.Apply(bob.ReadUpdate());
            Assert.Equal(pausedTick + 1, observer.Tick);
            Assert.True(observer.Entities.TryGetEntity(player.NetworkId, out var replica));
            var other = Assert.IsType<PlayerEntity>(replica);
            Assert.Equal((start, 90d, 15d), (other.Position, other.Yaw, other.Pitch));
            observer.Destroy();
        }
        finally
        {
            listener.Stop();
            game.Destroy();
        }
    }

    [Fact]
    public void ChangesSurvivePauseAndSpawnForTheJoiningPeerOnResume()
    {
        TestRegistryBootstrap.Manager.AllocateIdTables();
        BlockStateIds.Build();
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var game = new ServerGame();
        var names = new PlayerNames();
        try
        {
            using var alice = new SessionPeer(listener, names);
            using var bob = new SessionPeer(listener, names);
            var sessions = new List<ServerEngine.DedicatedSession> { alice.PreparePlay("Alice") };
            long tick = 0;
            ServerEngine.RunDedicatedPlayRound(game, sessions, paused: false, shutdown: false, ref tick);
            var first = TestEntities.Open(Assert.IsType<InitialWorldStatePacket>(alice.Read(ConnectionPhase.Play)));
            var source = game.WorldManager.DefaultWorld.Entities.Spawn(EntityManagerTests.ProbeType.Create());
            ServerEngine.RunDedicatedPlayRound(game, sessions, paused: false, shutdown: false, ref tick);
            var created = alice.ReadUpdate();
            Assert.Equal(source.NetworkId, Assert.Single(created.Spawned).NetworkId);
            first.Apply(created);

            source.Number = 70;
            source.Rotation = new(0, 0, 1, 0);
            source.Position = new(20, 0, 0);
            sessions.Add(bob.PreparePlay("Bob"));
            ServerEngine.RunDedicatedPlayRound(game, sessions, paused: true, shutdown: false, ref tick);
            var joined = Assert.IsType<InitialWorldStatePacket>(bob.Read(ConnectionPhase.Play));
            Assert.True(joined.IsPaused);
            var second = TestEntities.Open(joined);
            Assert.Same(second.Player, Assert.Single(second.Entities));
            source.Position = default;
            source.Number = 5;
            ServerEngine.RunDedicatedPlayRound(game, sessions, paused: false, shutdown: false, ref tick);
            foreach (var (peer, world) in new[] { (alice, first), (bob, second) })
            {
                var update = peer.ReadUpdate();
                if (peer == alice)
                    Assert.Equal(source.NetworkId, Assert.Single(update.Deltas).NetworkId);
                else
                {
                    Assert.Empty(update.Deltas);
                    Assert.Contains(update.Spawned, spawn => spawn.NetworkId == source.NetworkId);
                }

                world.Apply(update);
                Assert.True(world.Entities.TryGetEntity(source.NetworkId, out var entity));
                var replica = Assert.IsType<EntityManagerTests.ProbeEntity>(entity);
                Assert.Equal(0, replica.Position.X);
                Assert.Equal(source.Rotation, replica.Rotation);
                Assert.Equal(5, replica.Number);
                world.Destroy();
            }

            ServerEngine.RunDedicatedPlayRound(game, sessions, paused: false, shutdown: false, ref tick);
            source.Destroy();
            ServerEngine.RunDedicatedPlayRound(game, sessions, paused: false, shutdown: false, ref tick);
            Assert.Equal(source.NetworkId, Assert.Single(alice.ReadUpdate().Removed));
            Assert.Equal(source.NetworkId, Assert.Single(bob.ReadUpdate().Removed));
        }
        finally
        {
            listener.Stop();
            game.Destroy();
        }
    }

    [Fact]
    public void OversizedWorldUpdateDisconnectsOnlyTheAffectedObserver()
    {
        TestRegistryBootstrap.Manager.AllocateIdTables();
        BlockStateIds.Build();
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var game = new ServerGame();
        var names = new PlayerNames();
        try
        {
            using var alice = new SessionPeer(listener, names);
            using var bob = new SessionPeer(listener, names);
            var sessions = new[] { alice.PreparePlay("Alice"), bob.PreparePlay("Bob") };
            long tick = 0;
            ServerEngine.RunDedicatedPlayRound(game, sessions, paused: false, shutdown: false, ref tick);
            alice.ReadUpdate();
            bob.ReadUpdate();
            sessions[0].Player!.Entity.Position = new(16, 22, 24);
            var source = game.WorldManager.DefaultWorld.Entities.Spawn(EntityManagerTests.ProbeType.Create());
            source.Position = new(80, 22, 24);
            source.Label = new string('x', NetworkLimits.MaxFrameBytes - 16);
            ServerEngine.RunDedicatedPlayRound(game, sessions, paused: false, shutdown: false, ref tick);
            ClientboundPacket packet;
            do
            {
                packet = alice.Read(ConnectionPhase.Play);
            } while (packet is ChunkDataPacket or ChunkUnloadPacket or PingPacket);

            Assert.IsType<DisconnectPacket>(packet);
            Assert.Empty(bob.ReadUpdate().Spawned);
            ServerEngine.RunDedicatedPlayRound(game, sessions, paused: false, shutdown: false, ref tick);
            Assert.Equal(tick, bob.ReadUpdate().Tick);
        }
        finally
        {
            listener.Stop();
            game.Destroy();
        }
    }

    [Fact]
    public void ProductionHandshakeBootstrapsTwoPlayersAndIsolatesDisconnect()
    {
        TestRegistryBootstrap.Manager.AllocateIdTables();
        BlockStateIds.Build();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var listener = new TcpConnectionListener(new IPEndPoint(IPAddress.Loopback, 0));
        var endpoint = listener.LocalEndpoint;
        var host = Task.Run(() =>
        {
            var game = new ServerGame();
            var sessions = new List<ServerEngine.DedicatedSession>();
            long tick = 0;
            game.WorldManager.DefaultWorld.SetBlock(new(8, 22, 22), BuiltinBlocks.Stone.DefaultState);
            var names = new PlayerNames();
            var accepted = new List<TcpConnection>();
            var manifest = new ContentManifestPacket(TestRegistryBootstrap.Manager.ExportIdMappings());
            ModInfo[] mods = [new("a", SemVersion.Parse("1.0.0"), "TestMod.dll", "TestMod.Entry", [])];
            while (!stop.IsCancellationRequested)
            {
                accepted.Clear();
                listener.DrainAccepted(accepted);
                foreach (var connection in accepted)
                {
                    var serverConnection = new TcpServerConnection(connection);
                    sessions.Add(new ServerEngine.DedicatedSession(connection, new RemoteSession(serverConnection,
                        serverConnection.PrepareAsync(manifest, mods, names), names)));
                }

                ServerEngine.RunDedicatedPlayRound(game, sessions, paused: false, shutdown: false, ref tick);
                ServerEngine.RemoveClosedDedicatedSessions(game, listener, sessions);
                Thread.Sleep(10);
            }

            listener.StopAccepting();
            foreach (var entry in sessions)
            {
                entry.Connection.Close("The test host stopped.");
                entry.Session.Preparation.GetAwaiter().GetResult();
            }

            ServerEngine.RemoveClosedDedicatedSessions(game, listener, sessions);
            game.Destroy();
        });
        PlayPeer? first = null;
        PlayPeer? second = null;
        ClientWorld? firstWorld = null;
        ClientWorld? secondWorld = null;

        ClientboundPacket Receive(PlayPeer peer)
        {
            ClientboundPacket packet;
            do
            {
                stop.Token.ThrowIfCancellationRequested();
                packet = peer.WaitForPacket(TimeSpan.FromSeconds(5));
            } while (packet is WorldTimePacket { Action: WorldTimeAction.Synchronize });

            return packet;
        }

        try
        {
            first = ConnectPlayPeer(endpoint, "Alice", stop.Token);
            var firstGame = ClientGameTests.CreateGame("Alice");
            var initial = ClientGameTests.LoadInitialWorld(firstGame, first);
            firstWorld = firstGame.World;
            ReceiveInitialChunksAndList(first, firstGame);
            var alice = Assert.Single(firstGame.OnlinePlayers);
            second = ConnectPlayPeer(endpoint, "Bob", stop.Token);
            var secondGame = ClientGameTests.CreateGame("Bob");
            var other = ClientGameTests.LoadInitialWorld(secondGame, second);
            secondWorld = secondGame.World;
            ReceiveInitialChunksAndList(second, secondGame);
            secondWorld.Apply(Assert.IsType<WorldUpdatePacket>(Receive(second)));
            Assert.Contains(secondGame.OnlinePlayers, player => player.NetworkId == alice.NetworkId);
            Assert.NotEqual(initial.Player.NetworkId, other.Player.NetworkId);
            Assert.Equal(2, secondWorld.Entities.Count);
            Assert.True(secondWorld.Entities.TryGetEntity(initial.Player.NetworkId, out _));
            Assert.True(firstWorld.Chunks.Count > 0);
            Assert.Equal(firstWorld.Chunks.Count, secondWorld.Chunks.Count);
            Assert.Same(BuiltinBlocks.Stone.DefaultState, firstWorld.GetBlock(new(8, 22, 22)));
            Assert.Same(BuiltinBlocks.Stone.DefaultState, secondWorld.GetBlock(new(8, 22, 22)));

            Assert.True(first.TrySend(new TestPlayPackets.EchoRequest(42)));
            ClientboundPacket reply;
            do
            {
                reply = Receive(first);
                if (reply is WorldUpdatePacket queued)
                    firstWorld.Apply(queued);
                else if (reply is PlayerListAddPacket)
                    reply.Type.Handle(firstGame, reply);
            } while (reply is WorldUpdatePacket or PlayerListAddPacket);

            Assert.Contains(firstGame.OnlinePlayers, player => player == secondGame.LocalPlayer);
            Assert.Equal(new TestPlayPackets.EchoReply("Alice", 42), Assert.IsType<TestPlayPackets.EchoReply>(reply));

            Assert.True(first.TrySend(new PlayerInputPacket(Look: PlayerLook.FromAngles(-90, 0),
                Action: InteractionAction.Attack)));
            var sound = Assert.IsType<PlaySoundAtPacket>(Receive(first));
            Assert.Same(BuiltinSoundEvents.BlockBreak, sound.Sound);
            Assert.True(Assert.IsType<InteractionResultPacket>(Receive(first)).Result.IsSuccess);
            var update = Assert.IsType<WorldUpdatePacket>(Receive(first));
            firstWorld.Apply(update);
            Assert.Equal(sound, Assert.IsType<PlaySoundAtPacket>(Receive(second)));
            var otherUpdate = Assert.IsType<WorldUpdatePacket>(Receive(second));
            secondWorld.Apply(otherUpdate);

            Assert.Equal(update.Tick, otherUpdate.Tick);
            Assert.Equal(Assert.Single(update.Changes), Assert.Single(otherUpdate.Changes));

            var start = firstWorld.Player.Position;
            Assert.True(first.TrySend(new PlayerInputPacket(PlayerMove.FromAxes(1, 0))));
            firstWorld.Apply(Assert.IsType<WorldUpdatePacket>(Receive(first)));
            Assert.NotEqual(start, firstWorld.Player.Position);

            Assert.True(firstWorld.Entities.TryGetEntity(other.Player.NetworkId, out var remote));
            Assert.Equal(secondWorld.Player.Position, remote!.Position);
            first.Close();
            first = null;
            do
            {
                var packet = Receive(second);
                if (packet is PlayerListRemovePacket)
                    packet.Type.Handle(secondGame, packet);
                else
                    secondWorld.Apply(Assert.IsType<WorldUpdatePacket>(packet));
            } while (secondWorld.Entities.Count != 1 || secondGame.OnlinePlayers.Count != 1);

            Assert.Equal(secondGame.LocalPlayer, Assert.Single(secondGame.OnlinePlayers));
            Assert.Same(secondWorld.Player, Assert.Single(secondWorld.Entities));
            using var invalid = new TcpClient();
            invalid.Connect(endpoint);
            TcpFraming.WriteAsync(invalid.GetStream(),
                    TcpFraming.Encode(ConnectionPhase.Play, new PlayerInputPacket(PlayerMove.FromAxes(1, 0))),
                    stop.Token)
                .GetAwaiter().GetResult();
            var prefix = new byte[NetworkLimits.MaxPrefixBytes];
            var frame = TcpFraming.ReadAsync(invalid.GetStream(), prefix, stop.Token).GetAwaiter().GetResult();
            Assert.IsType<DisconnectPacket>(PacketCodec.ReadClientbound(ConnectionPhase.Handshake,
                frame!.Value.Body.Span));
            using var mismatched = new TcpClient();
            mismatched.Connect(endpoint);
            LoginAndReplyToPing(mismatched, "Charlie", stop.Token);
            var version = "1.0.0+" + new string('a', NetworkLimits.MaxFrameBytes - 13);
            var clientMods =
                TcpFraming.Encode(ConnectionPhase.Configuration, new ClientModsPacket([new("a", version)]));
            Assert.Equal(NetworkLimits.MaxFrameBytes, clientMods.BodyLength);
            TcpFraming.WriteAsync(mismatched.GetStream(), clientMods, stop.Token).GetAwaiter().GetResult();
            frame = TcpFraming.ReadAsync(mismatched.GetStream(), prefix, stop.Token).GetAwaiter().GetResult();
            Assert.IsType<DisconnectPacket>(PacketCodec.ReadClientbound(ConnectionPhase.Configuration,
                frame!.Value.Body.Span));

            var look = PlayerLook.FromAngles(42, 12);
            Assert.True(second.TrySend(new PlayerInputPacket(Look: look)));
            do
            {
                update = Assert.IsType<WorldUpdatePacket>(Receive(second));
                secondWorld.Apply(update);
            } while (secondWorld.Player.Yaw != look.Yaw);

            Assert.Equal(look.Pitch, secondWorld.Player.Pitch);

            using var reconnected = ConnectPlayPeer(endpoint, "Alice", stop.Token);
            var rejoined = Assert.IsType<InitialWorldStatePacket>(reconnected.WaitForPacket(TimeSpan.FromSeconds(5)));
            Assert.NotEqual(initial.Player.NetworkId, rejoined.Player.NetworkId);
        }
        finally
        {
            first?.Close();
            second?.Close();
            stop.Cancel();
            host.GetAwaiter().GetResult();
            firstWorld?.Destroy();
            secondWorld?.Destroy();
        }
    }

    private static PlayPeer ConnectPlayPeer(IPEndPoint endpoint, string username, CancellationToken cancellationToken)
    {
        var client = new TcpClient();
        try
        {
            client.ConnectAsync(endpoint, cancellationToken).AsTask().GetAwaiter().GetResult();
            LoginAndReplyToPing(client, username, cancellationToken);
            var stream = client.GetStream();
            TcpFraming.WriteAsync(stream,
                    TcpFraming.Encode(ConnectionPhase.Configuration, new ClientModsPacket([new("a", "1.0.0")])),
                    cancellationToken)
                .GetAwaiter().GetResult();
            var prefix = new byte[NetworkLimits.MaxPrefixBytes];
            var frame = TcpFraming.ReadAsync(stream, prefix, cancellationToken).GetAwaiter().GetResult();
            Assert.IsType<ContentManifestPacket>(PacketCodec.ReadClientbound(ConnectionPhase.Configuration,
                frame!.Value.Body.Span));
            TcpFraming.WriteAsync(stream,
                    TcpFraming.Encode(ConnectionPhase.Configuration, new ContentReadyPacket()), cancellationToken)
                .GetAwaiter().GetResult();
            frame = TcpFraming.ReadAsync(stream, prefix, cancellationToken).GetAwaiter().GetResult();
            Assert.IsType<PlayStartPacket>(
                PacketCodec.ReadClientbound(ConnectionPhase.Configuration, frame!.Value.Body.Span));
            var connection = new TcpConnection(client);
            connection.BeginPlay(isServer: false);
            return new PlayPeer(connection);
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private static void LoginAndReplyToPing(TcpClient client, string username, CancellationToken cancellationToken)
    {
        Assert.IsType<LoginSuccessPacket>(Login(client, username, cancellationToken));
        var stream = client.GetStream();
        var frame = TcpFraming.ReadAsync(stream, new byte[NetworkLimits.MaxPrefixBytes], cancellationToken)
            .GetAwaiter().GetResult();
        var ping = Assert.IsType<PingPacket>(PacketCodec.ReadClientbound(ConnectionPhase.Configuration,
            frame!.Value.Body.Span));
        TcpFraming.WriteAsync(stream, TcpFraming.Encode(ConnectionPhase.Configuration, new PongPacket(ping.Id)),
            cancellationToken).GetAwaiter().GetResult();
    }

    private static ClientboundPacket Login(TcpClient client, string username, CancellationToken cancellationToken)
    {
        TcpFraming.WriteAsync(client.GetStream(),
                TcpFraming.Encode(ConnectionPhase.Handshake, new ClientHelloPacket(PacketCodec.ProtocolVersion)),
                cancellationToken)
            .GetAwaiter().GetResult();
        var prefix = new byte[NetworkLimits.MaxPrefixBytes];
        var frame = TcpFraming.ReadAsync(client.GetStream(), prefix, cancellationToken).GetAwaiter().GetResult();
        Assert.IsType<LoginStartPacket>(PacketCodec.ReadClientbound(ConnectionPhase.Handshake, frame!.Value.Body.Span));
        TcpFraming.WriteAsync(client.GetStream(),
                TcpFraming.Encode(ConnectionPhase.Login, new LoginRequestPacket(username)), cancellationToken)
            .GetAwaiter().GetResult();
        frame = TcpFraming.ReadAsync(client.GetStream(), prefix, cancellationToken).GetAwaiter().GetResult();
        return PacketCodec.ReadClientbound(ConnectionPhase.Login, frame!.Value.Body.Span);
    }

    private sealed class PlayPeer(TcpConnection connection) : IClientConnection, IDisposable
    {
        public bool IsClosed => connection.IsClosed;
        public ConnectionStatistics Statistics => connection.Statistics;

        public bool TrySend(ServerboundPacket packet) =>
            connection.TrySend(TcpFraming.Encode(ConnectionPhase.Play, packet));

        public bool TryReceive([NotNullWhen(true)] out ClientboundPacket? packet)
        {
            if (!connection.TryPeek(out var frame))
            {
                packet = null;
                return false;
            }

            packet = PacketCodec.ReadClientbound(ConnectionPhase.Play, frame.Span);
            connection.Consume();
            return true;
        }

        public ClientboundPacket WaitForPacket(TimeSpan? timeout = null)
        {
            connection.WaitForFrame(timeout ?? NetworkLimits.FrameTimeout);
            if (TryReceive(out var packet))
                return packet;
            throw new ConnectionClosedException("The test peer has no packet to read.");
        }

        public async ValueTask<ClientboundPacket> WaitForPacketAsync(TimeSpan? timeout = null,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await connection.WaitForFrameAsync(timeout ?? NetworkLimits.FrameTimeout, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (TryReceive(out var packet))
                return packet;
            throw new ConnectionClosedException("The test peer has no packet to read.");
        }

        public void Close() => connection.Destroy();

        public void Dispose() => Close();
    }

    private static void ReceiveInitialChunksAndList(IClientConnection connection, ClientGame game)
    {
        ClientboundPacket packet;
        while ((packet = connection.WaitForPacket(TimeSpan.FromSeconds(5))) is ChunkDataPacket chunk)
            game.World.ApplyChunk(chunk);
        Assert.IsType<PlayerListAddPacket>(packet);
        packet.Type.Handle(game, packet);
    }

    private sealed class RejectingWorldConnection(Type rejectedType) : IServerConnection
    {
        private bool _sendRejected;
        internal bool Reject { get; set; } = true;
        internal int ReceiveAttempts { get; private set; }
        internal ClientboundPacket? LastSendAttempt { get; private set; }

        public bool IsClosed { get; set; }
        public TimeSpan? Ping => null;
        public int IncomingCount => 1;

        public bool TryReceive([NotNullWhen(true)] out ServerboundPacket? packet)
        {
            ReceiveAttempts++;
            packet = new PlayerInputPacket(PlayerMove.FromAxes(1, 0));
            return true;
        }

        public bool TrySend(ClientboundPacket packet)
        {
            Assert.False(_sendRejected, "No packet should be sent after a world packet is rejected.");
            LastSendAttempt = packet;
            _sendRejected = Reject && packet.GetType() == rejectedType;
            return !_sendRejected;
        }

        public void Disconnect(string reason) => Assert.NotEmpty(reason);

        public void ThrowIfFaulted()
        {
        }
    }

    private sealed class SessionPeer : IDisposable
    {
        private readonly byte[] _prefix = new byte[NetworkLimits.MaxPrefixBytes];
        private readonly CancellationTokenSource _stop;

        internal SessionPeer(TcpListener listener, PlayerNames playerNames, TimeSpan? timeout = null)
        {
            _stop = new CancellationTokenSource(timeout ?? TimeSpan.FromSeconds(5));
            Client = new TcpClient();
            Client.Connect((IPEndPoint)listener.LocalEndpoint);
            Connection = new TcpConnection(listener.AcceptTcpClient());
            var endpoint = new TcpServerConnection(Connection);
            var manifest = new ContentManifestPacket(TestRegistryBootstrap.Manager.ExportIdMappings());
            Session = new RemoteSession(endpoint, endpoint.PrepareAsync(manifest, [], playerNames), playerNames);
        }

        internal TcpClient Client { get; }
        internal TcpConnection Connection { get; }
        internal RemoteSession Session { get; }
        internal CancellationToken Token => _stop.Token;

        internal ServerEngine.DedicatedSession PreparePlay(string username)
        {
            LoginAndReplyToPing(Client, username, Token);
            Send(ConnectionPhase.Configuration, new ClientModsPacket([]));
            Assert.IsType<ContentManifestPacket>(Read(ConnectionPhase.Configuration));
            Send(ConnectionPhase.Configuration, new ContentReadyPacket());
            Assert.IsType<PlayStartPacket>(Read(ConnectionPhase.Configuration));
            Assert.True(Session.Preparation.WaitAsync(Token).GetAwaiter().GetResult().IsReady);
            return new ServerEngine.DedicatedSession(Connection, Session);
        }

        internal ClientboundPacket ReadPlayPacket()
        {
            ClientboundPacket packet;
            do
            {
                packet = Read(ConnectionPhase.Play);
            } while (packet is ChunkDataPacket or PingPacket or WorldTimePacket);

            return packet;
        }

        internal WorldUpdatePacket ReadUpdate()
        {
            ClientboundPacket packet;
            do
            {
                packet = ReadPlayPacket();
            } while (packet is InitialWorldStatePacket or PlayerListAddPacket or PlayerListRemovePacket
                     or PlayerListPingPacket);

            return Assert.IsType<WorldUpdatePacket>(packet);
        }

        public void Dispose()
        {
            Connection.Close("The test peer stopped.");
            Session.Preparation.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
            Session.ReleaseNameIfClosed();
            Connection.Destroy();
            Client.Dispose();
            _stop.Dispose();
        }

        internal void Send(ConnectionPhase phase, ServerboundPacket packet) =>
            TcpFraming.WriteAsync(Client.GetStream(), TcpFraming.Encode(phase, packet), Token).GetAwaiter()
                .GetResult();

        internal ClientboundPacket Read(ConnectionPhase phase)
        {
            var frame = TcpFraming.ReadAsync(Client.GetStream(), _prefix, Token).GetAwaiter().GetResult();
            return PacketCodec.ReadClientbound(phase, frame!.Value.Body.Span);
        }
    }
}