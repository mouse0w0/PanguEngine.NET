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
                var game = ClientGameTests.CreateGame();
                var running = game.RunAsync("Alice", new NetworkAddress(endpoint.Address.ToString(), endpoint.Port),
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
                var game = new ClientGame(engine);
                var loading = new ClientGameTests.TestStatusDisplay();
                var running = game.RunAsync("Alice", new NetworkAddress(endpoint.Address.ToString(), endpoint.Port), [],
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

    [Fact]
    public void TcpTransferUsesTheLatestConfirmationInPausedAndFinalBatches()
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
            peer.ReadUpdate();
            var player = session.Player!;
            var home = player.World;
            var moon = game.WorldManager.Create(ResourceKey.Parse("example:moon"));
            player.Entity.Teleport(player.Entity.Position, 1, 2);
            var first = Assert.IsType<EntityTeleportPacket>(peer.Read(ConnectionPhase.Play));
            game.RequestPlayerTransfer(player, moon, player.Entity.Position, 10, 20);
            Round(paused: true);
            Assert.Same(home, player.World);
            Round();
            var entry = Assert.IsType<InitialWorldStatePacket>(peer.Read(ConnectionPhase.Play));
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
            Assert.Equal(tick, peer.ReadUpdate().Tick);

            peer.Send(ConnectionPhase.Play, new TeleportConfirmPacket(entry.TeleportId));
            peer.Send(ConnectionPhase.Play, input);
            Assert.True(SpinWait.SpinUntil(() => peer.Connection.IncomingCount == 2, TimeSpan.FromSeconds(5)));
            Round(paused: true);
            Assert.False(player.IsAwaitingTeleport);
            Assert.Equal((45d, 15d, 0d), (player.Entity.Yaw, player.Entity.Pitch, player.Entity.MoveForward));
            game.RequestPlayerTransfer(player, home, player.Entity.Position, 0, 0);
            Round();
            var returned = Assert.IsType<InitialWorldStatePacket>(peer.Read(ConnectionPhase.Play));
            Assert.Equal(home.Id, returned.WorldId);
            Assert.Equal(entry.TeleportId + 1, returned.TeleportId);
            peer.ReadUpdate();
            game.RequestPlayerTransfer(player, moon, default, 0, 0);
            peer.Send(ConnectionPhase.Play, input);
            peer.Send(ConnectionPhase.Play, new TeleportConfirmPacket(returned.TeleportId));
            peer.Send(ConnectionPhase.Play, input);
            Assert.True(SpinWait.SpinUntil(() => peer.Connection.IncomingCount == 3, TimeSpan.FromSeconds(5)));
            Round(shutdown: true);
            Assert.Same(home, player.World);
            Assert.Null(player.PendingTransfer);
            Assert.False(player.IsAwaitingTeleport);
            Assert.IsType<InteractionResultPacket>(peer.Read(ConnectionPhase.Play));
            Assert.Equal(returned.Tick, peer.ReadUpdate().Tick);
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
        Assert.Equal(new byte[] { 0x80, 1, 3 }, Assert.Single(game.CreateUpdate(player).Deltas).Fields.ToArray());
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
                Assert.IsType<LoginSuccessPacket>(Login(peer.Client, "Alice", peer.Token));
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

                Assert.IsType<LoginSuccessPacket>(Login(client, "Alice", deadline.Token));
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
            alice.ReadUpdate();
            observer.Apply(bob.ReadUpdate());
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
            first.Apply(alice.ReadUpdate());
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
            var second = TestEntities.Open(Assert.IsType<InitialWorldStatePacket>(bob.Read(ConnectionPhase.Play)));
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
            Assert.Empty(alice.ReadUpdate().Deltas);
            Assert.Empty(bob.ReadUpdate().Deltas);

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
            } while (packet is ChunkDataPacket or ChunkUnloadPacket or ClientboundHeartbeatPacket);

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
        try
        {
            first = ConnectPlayPeer(endpoint, "Alice", stop.Token);
            var firstGame = ClientGameTests.CreateGame();
            var initial = ClientGameTests.LoadInitialWorld(firstGame, first);
            firstWorld = firstGame.World;
            ReceiveChunksUntilUpdate(first, firstWorld);
            second = ConnectPlayPeer(endpoint, "Bob", stop.Token);
            var secondGame = ClientGameTests.CreateGame();
            var other = ClientGameTests.LoadInitialWorld(secondGame, second);
            secondWorld = secondGame.World;
            ReceiveChunksUntilUpdate(second, secondWorld);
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
                stop.Token.ThrowIfCancellationRequested();
                reply = first.WaitForPacket(TimeSpan.FromSeconds(5));
                if (reply is WorldUpdatePacket queued)
                    firstWorld.Apply(queued);
            } while (reply is WorldUpdatePacket);

            Assert.Equal(new TestPlayPackets.EchoReply("Alice", 42), Assert.IsType<TestPlayPackets.EchoReply>(reply));

            Assert.True(first.TrySend(new PlayerInputPacket(Look: PlayerLook.FromAngles(-90, 0),
                Action: InteractionAction.Attack)));
            ClientboundPacket response;
            do
            {
                response = first.WaitForPacket(TimeSpan.FromSeconds(5));
                if (response is WorldUpdatePacket queued)
                    firstWorld.Apply(queued);
            } while (response is WorldUpdatePacket);

            var sound = Assert.IsType<PlaySoundAtPacket>(response);
            Assert.Same(BuiltinSoundEvents.BlockBreak, sound.Sound);
            Assert.True(Assert.IsType<InteractionResultPacket>(first.WaitForPacket(TimeSpan.FromSeconds(5)))
                .Result.IsSuccess);
            var update = Assert.IsType<WorldUpdatePacket>(first.WaitForPacket(TimeSpan.FromSeconds(5)));
            firstWorld.Apply(update);
            ClientboundPacket otherResponse;
            do
            {
                otherResponse = second.WaitForPacket(TimeSpan.FromSeconds(5));
                if (otherResponse is WorldUpdatePacket queued)
                    secondWorld.Apply(queued);
            } while (otherResponse is WorldUpdatePacket);

            Assert.Equal(sound, Assert.IsType<PlaySoundAtPacket>(otherResponse));
            WorldUpdatePacket otherUpdate;
            do
            {
                otherUpdate = Assert.IsType<WorldUpdatePacket>(second.WaitForPacket(TimeSpan.FromSeconds(5)));
                secondWorld.Apply(otherUpdate);
            } while (otherUpdate.Tick < update.Tick);

            Assert.Equal(update.Tick, otherUpdate.Tick);
            Assert.Equal(Assert.Single(update.Changes), Assert.Single(otherUpdate.Changes));
            firstWorld.Apply(Assert.IsType<WorldUpdatePacket>(first.WaitForPacket(TimeSpan.FromSeconds(5))));

            var start = firstWorld.Player.Position;
            first.TrySend(new PlayerInputPacket(PlayerMove.FromAxes(1, 0)));
            do
            {
                update = Assert.IsType<WorldUpdatePacket>(first.WaitForPacket(TimeSpan.FromSeconds(5)));
                firstWorld.Apply(update);
            } while (firstWorld.Player.Position == start);

            Assert.True(firstWorld.Entities.TryGetEntity(other.Player.NetworkId, out var remote));
            Assert.Equal(secondWorld.Player.Position, remote!.Position);
            first.Close();
            first = null;
            do
            {
                update = Assert.IsType<WorldUpdatePacket>(second.WaitForPacket(TimeSpan.FromSeconds(5)));
                secondWorld.Apply(update);
            } while (secondWorld.Entities.Count != 1);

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
            Assert.IsType<LoginSuccessPacket>(Login(mismatched, "Charlie", stop.Token));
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
                stop.Token.ThrowIfCancellationRequested();
                update = Assert.IsType<WorldUpdatePacket>(second.WaitForPacket(TimeSpan.FromSeconds(5)));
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
            Assert.IsType<LoginSuccessPacket>(Login(client, username, cancellationToken));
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
            return new PlayPeer(new TcpConnection(client));
        }
        catch
        {
            client.Dispose();
            throw;
        }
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

    private static void ReceiveChunksUntilUpdate(IClientConnection connection, ClientWorld world)
    {
        while (true)
        {
            var packet = connection.WaitForPacket(TimeSpan.FromSeconds(5));
            if (packet is ClientboundHeartbeatPacket)
                continue;
            if (packet is ChunkDataPacket chunk)
                world.ApplyChunk(chunk);
            else
            {
                world.Apply(Assert.IsType<WorldUpdatePacket>(packet));
                return;
            }
        }
    }

    private sealed class RejectingWorldConnection(Type rejectedType) : IServerConnection
    {
        private bool _sendRejected;
        internal bool Reject { get; set; } = true;
        internal int ReceiveAttempts { get; private set; }
        internal ClientboundPacket? LastSendAttempt { get; private set; }

        public bool IsClosed { get; set; }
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
        private readonly CancellationTokenSource _stop = new(TimeSpan.FromSeconds(5));

        internal SessionPeer(TcpListener listener, PlayerNames playerNames)
        {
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
            Assert.IsType<LoginSuccessPacket>(Login(Client, username, Token));
            Send(ConnectionPhase.Configuration, new ClientModsPacket([]));
            Assert.IsType<ContentManifestPacket>(Read(ConnectionPhase.Configuration));
            Send(ConnectionPhase.Configuration, new ContentReadyPacket());
            Assert.IsType<PlayStartPacket>(Read(ConnectionPhase.Configuration));
            Assert.True(Session.Preparation.WaitAsync(Token).GetAwaiter().GetResult().IsReady);
            return new ServerEngine.DedicatedSession(Connection, Session);
        }

        internal WorldUpdatePacket ReadUpdate()
        {
            ClientboundPacket packet;
            do
            {
                packet = Read(ConnectionPhase.Play);
            } while (packet is InitialWorldStatePacket or ChunkDataPacket or ClientboundHeartbeatPacket);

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