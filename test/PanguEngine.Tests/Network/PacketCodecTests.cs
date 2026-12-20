using System.Buffers;
using System.Net;
using System.Net.Sockets;
using PanguEngine.Audio;
using PanguEngine.Chat;
using PanguEngine.Network;
using PanguEngine.Network.Packets;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.Network.Packets.Serverbound;
using PanguEngine.Network.Serialization;
using PanguEngine.Registries;
using PanguEngine.Server;
using PanguEngine.Tests.Client.Game;
using PanguEngine.World.Blocks;
using PanguEngine.World.Chunking;
using PanguEngine.World.Interaction;
using PanguEngine.World.Items;

namespace PanguEngine.Tests.Network;

[Collection("Network globals")]
public sealed class PacketCodecTests
{
    [Fact]
    public void ChatInputAndMessageRoundTripThroughPlayRegistrations()
    {
        var input = new ChatInputPacket(new string('你', 340) + "abcd");
        Assert.Equal(input, PacketCodec.ReadServerbound(ConnectionPhase.Play,
            PacketCodec.Encode(ConnectionPhase.Play, input).Span));
        var message = new ChatMessagePacket(new(BuiltinMessageCategories.Public, $"Alice: {input.Text}"));
        Assert.Equal(message, PacketCodec.ReadClientbound(ConnectionPhase.Play,
            PacketCodec.Encode(ConnectionPhase.Play, message).Span));
        var result = new ChatMessagePacket(new(BuiltinMessageCategories.Command, "Teleported."));
        Assert.Equal(result, PacketCodec.ReadClientbound(ConnectionPhase.Play,
            PacketCodec.Encode(ConnectionPhase.Play, result).Span));
        var custom = new ChatMessagePacket(new(TestRegistryBootstrap.CustomMessageCategory, "Custom message"));
        Assert.Equal(custom, PacketCodec.ReadClientbound(ConnectionPhase.Play,
            PacketCodec.Encode(ConnectionPhase.Play, custom).Span));
    }

    [Fact]
    public void ChatInputRejectsTextExceedingUtf8ByteLimit()
    {
        var encoded = PacketCodec.Encode(ConnectionPhase.Play, new ChatInputPacket(new string('你', 342)));
        Assert.Throws<InvalidDataException>(() => PacketCodec.ReadServerbound(ConnectionPhase.Play, encoded.Span));
    }

    [Fact]
    public void ChatMessageRejectsTextExceedingUtf8ByteLimit()
    {
        var packet = new ChatMessagePacket(new(BuiltinMessageCategories.Public, new string('你', 683)));
        var encoded = PacketCodec.Encode(ConnectionPhase.Play, packet);

        Assert.Throws<InvalidDataException>(() => PacketCodec.ReadClientbound(ConnectionPhase.Play, encoded.Span));
    }

    [Theory]
    [InlineData("Invalid\n")]
    [InlineData("Invalid\0")]
    public void ChatMessageRejectsControlCharacters(string text)
    {
        var packet = new ChatMessagePacket(new(BuiltinMessageCategories.Public, text));
        var encoded = PacketCodec.Encode(ConnectionPhase.Play, packet);

        Assert.Throws<InvalidDataException>(() => PacketCodec.ReadClientbound(ConnectionPhase.Play, encoded.Span));
    }

    [Fact]
    public void ChatMessageRejectsUnknownCategory()
    {
        var buffer = new ArrayBufferWriter<byte>();
        var writer = new Writer(buffer);
        writer.WriteCount(BuiltinIdTables.ClientboundPacket.GetId(BuiltinPackets.ChatMessage));
        writer.WriteCount(BuiltinIdTables.MessageCategory.Count);
        writer.WriteString("Invalid");
        Assert.Throws<InvalidDataException>(() =>
            PacketCodec.ReadClientbound(ConnectionPhase.Play, buffer.WrittenSpan));
    }

    [Fact]
    public void EntityTeleportRoundTripsNetworkIdAndPosition()
    {
        var packet = new EntityTeleportPacket(uint.MaxValue, new(1.5, 30, -2));
        Assert.Equal(packet, PacketCodec.ReadClientbound(ConnectionPhase.Play,
            PacketCodec.Encode(ConnectionPhase.Play, packet).Span));
    }

    [Fact]
    public void EntityTeleportRejectsNonFiniteCoordinates()
    {
        var packet = new EntityTeleportPacket(0, new(1, 2, double.NaN));
        var encoded = PacketCodec.Encode(ConnectionPhase.Play, packet);
        Assert.Throws<InvalidDataException>(() => PacketCodec.ReadClientbound(ConnectionPhase.Play, encoded.Span));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void InteractionRequestRoundTrips(int action)
    {
        var packet = new InteractionPacket((InteractionAction)action, 45, 10);
        Assert.Equal(packet, PacketCodec.ReadServerbound(ConnectionPhase.Play,
            PacketCodec.Encode(ConnectionPhase.Play, packet).Span));
    }

    [Fact]
    public void InteractionRequestRejectsUnknownAction()
    {
        var packet = new InteractionPacket((InteractionAction)3, 45, 10);
        var encoded = PacketCodec.Encode(ConnectionPhase.Play, packet);

        Assert.Throws<InvalidDataException>(() => PacketCodec.ReadServerbound(ConnectionPhase.Play, encoded.Span));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PlayerStateRejectsUnknownHeldItemIdIncludingEmptyMapping(bool emptyMapping)
    {
        var ids = BuiltinIdTables.Item;
        var original = ids.ExportMapping();
        try
        {
            if (emptyMapping)
                ids.Bind(new RegistryIdMapping(ids.Key, []));
            var update = new WorldUpdatePacket(0, [new(1, default, ids.Count)], []);
            var encoded = PacketCodec.Encode(ConnectionPhase.Play, update);
            Assert.Throws<InvalidDataException>(() => PacketCodec.ReadClientbound(ConnectionPhase.Play, encoded.Span));
        }
        finally
        {
            ids.Bind(original);
        }
    }

    [Fact]
    public async Task InvalidUsernameEncodingClosesTheEstablishedConnection()
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var endpoint = (IPEndPoint)listener.LocalEndpoint;
            var connecting = Task.Run(() =>
            {
                var game = ClientGameTests.CreateGame();
                ClientGameTests.RunOnClientThread(() =>
                    game.RunAsync("\uD800", new NetworkAddress(endpoint.Address.ToString(), endpoint.Port), []));
                return game;
            });
            using var server = await listener.AcceptTcpClientAsync(stop.Token);
            var stream = server.GetStream();
            var frame = await TcpFraming.ReadAsync(stream, stop.Token);
            Assert.IsType<ClientHelloPacket>(PacketCodec.ReadServerbound(ConnectionPhase.Handshake, frame!.Value.Span));
            await TcpFraming.WriteAsync(stream, PacketCodec.Encode(ConnectionPhase.Handshake, new LoginStartPacket()),
                stop.Token);

            var failed = await connecting.WaitAsync(stop.Token);
            Assert.NotNull(failed.FailureReason);
            Assert.False(failed.IsPlaying);
            Assert.Null(ClientGameTests.GetConnection(failed));
            Assert.Throws<InvalidOperationException>(() => failed.World);
            Assert.Null(await TcpFraming.ReadAsync(stream, stop.Token));
        }
        finally
        {
            listener.Stop();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClientStaysInConfigurationUntilServerConfirmsPlay(bool rejectAfterReady)
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var endpoint = (IPEndPoint)listener.LocalEndpoint;
            var connecting = Task.Run(() =>
                TcpConnectionTests.ConnectToPlayAsync(endpoint, "Alice", TestRegistryBootstrap.Manager, []));
            using var server = await listener.AcceptTcpClientAsync(stop.Token);
            var stream = server.GetStream();
            var frame = await TcpFraming.ReadAsync(stream, stop.Token);
            Assert.IsType<ClientHelloPacket>(PacketCodec.ReadServerbound(ConnectionPhase.Handshake, frame!.Value.Span));
            await TcpFraming.WriteAsync(stream, PacketCodec.Encode(ConnectionPhase.Handshake, new LoginStartPacket()),
                stop.Token);
            frame = await TcpFraming.ReadAsync(stream, stop.Token);
            Assert.IsType<LoginRequestPacket>(PacketCodec.ReadServerbound(ConnectionPhase.Login, frame!.Value.Span));
            await TcpFraming.WriteAsync(stream, PacketCodec.Encode(ConnectionPhase.Login, new LoginSuccessPacket()),
                stop.Token);
            frame = await TcpFraming.ReadAsync(stream, stop.Token);
            Assert.IsType<ClientModsPacket>(PacketCodec.ReadServerbound(ConnectionPhase.Configuration,
                frame!.Value.Span));
            const string rejected = "Configuration was not accepted.";
            if (rejectAfterReady)
            {
                var manager = TestRegistryBootstrap.Manager;
                manager.AllocateIdTables();
                await TcpFraming.WriteAsync(stream, PacketCodec.Encode(ConnectionPhase.Configuration,
                    new ContentManifestPacket(manager.ExportIdMappings())), stop.Token);
                frame = await TcpFraming.ReadAsync(stream, stop.Token);
                Assert.IsType<ContentReadyPacket>(PacketCodec.ReadServerbound(ConnectionPhase.Configuration,
                    frame!.Value.Span));
                await TcpFraming.WriteAsync(stream,
                    PacketCodec.Encode(ConnectionPhase.Configuration, new DisconnectPacket(rejected)), stop.Token);
            }
            else
            {
                await TcpFraming.WriteAsync(stream,
                    PacketCodec.Encode(ConnectionPhase.Play, new ClientboundHeartbeatPacket()), stop.Token);
            }

            var error = await Assert.ThrowsAsync<ConnectionClosedException>(() => connecting.WaitAsync(stop.Token));
            if (rejectAfterReady)
                Assert.Equal(rejected, error.Message);
            Assert.Null(await TcpFraming.ReadAsync(stream, stop.Token));
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public void PacketIdsAreScopedToTheCurrentPhaseAndDirection()
    {
        var start = PacketCodec.Encode(ConnectionPhase.Handshake, new LoginStartPacket());
        var success = PacketCodec.Encode(ConnectionPhase.Login, new LoginSuccessPacket());
        Assert.Equal(new byte[] { 2 }, start.ToArray());
        Assert.Equal(start.ToArray(), success.ToArray());
        Assert.IsType<LoginStartPacket>(PacketCodec.ReadClientbound(ConnectionPhase.Handshake, start.Span));
        Assert.IsType<LoginSuccessPacket>(PacketCodec.ReadClientbound(ConnectionPhase.Login, start.Span));

        var ready = PacketCodec.Encode(ConnectionPhase.Configuration, new ContentReadyPacket());
        Assert.Equal(new byte[] { 3 }, ready.ToArray());
        Assert.IsType<ContentReadyPacket>(PacketCodec.ReadServerbound(ConnectionPhase.Configuration, ready.Span));
        Assert.Throws<InvalidDataException>(() => PacketCodec.ReadServerbound(ConnectionPhase.Login, ready.Span));
        var input = new InputStatePacket(0, 0, 0, 0);
        Assert.Throws<InvalidOperationException>(() => PacketCodec.Encode(ConnectionPhase.Configuration, input));
        Assert.Throws<InvalidOperationException>(() =>
            PacketCodec.Encode(ConnectionPhase.Login, new LoginStartPacket()));
    }

    [Theory]
    [InlineData(0u, 1)]
    [InlineData(128u, 2)]
    [InlineData(uint.MaxValue, 5)]
    public void PlayerNetworkIdsRoundTripUsingVariableLengthEncoding(uint networkId, int byteCount)
    {
        var state = new PlayerState(networkId, new PlayerPose(new(1, 2, 3), 45, 10),
            BuiltinIdTables.Item.GetId(BuiltinItems.Dirt));
        var initial = new InitialWorldStatePacket(7, networkId, 0.05, [state]);
        var encodedInitial = PacketCodec.Encode(ConnectionPhase.Play, initial);
        var decodedInitial =
            Assert.IsType<InitialWorldStatePacket>(PacketCodec.ReadClientbound(ConnectionPhase.Play,
                encodedInitial.Span));

        Assert.Equal(networkId, decodedInitial.PlayerNetworkId);
        Assert.Equal(state, Assert.Single(decodedInitial.Players));
        Assert.Equal(1 + 8 + byteCount + 8 + 1 + byteCount + 40 + 1, encodedInitial.Length);

        var update = new WorldUpdatePacket(8, [state], []);
        var encodedUpdate = PacketCodec.Encode(ConnectionPhase.Play, update);
        var decodedUpdate =
            Assert.IsType<WorldUpdatePacket>(PacketCodec.ReadClientbound(ConnectionPhase.Play, encodedUpdate.Span));

        Assert.Equal(state, Assert.Single(decodedUpdate.Players));
        Assert.Equal(1 + 8 + 1 + byteCount + 40 + 1 + 1, encodedUpdate.Length);
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(uint.MaxValue)]
    public void InitialWorldRejectsMissingControlledPlayer(uint networkId)
    {
        var initial = PacketCodec.Encode(ConnectionPhase.Play,
            new InitialWorldStatePacket(0, networkId, 0.05, [new(1, default, 0)]));

        Assert.Throws<InvalidDataException>(() => PacketCodec.ReadClientbound(ConnectionPhase.Play, initial.Span));
    }

    [Fact]
    public void PlayerListRejectsDuplicateNetworkIds()
    {
        var update = PacketCodec.Encode(ConnectionPhase.Play,
            new WorldUpdatePacket(0, [new(0, default, 0), new(0, default, 0)], []));

        Assert.Throws<InvalidDataException>(() => PacketCodec.ReadClientbound(ConnectionPhase.Play, update.Span));
    }

    [Theory]
    [InlineData(double.NaN, 0, 0)]
    [InlineData(0, double.PositiveInfinity, 0)]
    [InlineData(0, 0, double.NaN)]
    [InlineData(0, 0, -89.5)]
    [InlineData(0, 0, 89.5)]
    public void PlayerSnapshotRejectsInvalidPoseOnDecode(double x, double yaw, double pitch)
    {
        var pose = new PlayerPose(new(x, 0, 0), yaw, pitch);
        var update = new WorldUpdatePacket(1, [new(0, pose, 0)], []);
        var encoded = PacketCodec.Encode(ConnectionPhase.Play, update);

        Assert.Throws<InvalidDataException>(() => PacketCodec.ReadClientbound(ConnectionPhase.Play, encoded.Span));
    }

    [Fact]
    public void PlayDisconnectUsesItsAllocatedIdRatherThanTheConfigurationId()
    {
        var ids = BuiltinIdTables.ClientboundPacket;
        var original = ids.ExportMapping();
        var keys = original.Keys.Reverse().ToArray();
        try
        {
            ids.Bind(new RegistryIdMapping(ids.Key, keys));
            var packet = new DisconnectPacket("服务端主动断开连接。");
            var encoded = PacketCodec.Encode(ConnectionPhase.Play, packet);

            var id = new Reader(encoded.Span).ReadVarUInt32();
            Assert.Equal((uint)Array.IndexOf(keys, ResourceKey.Parse("pangu:disconnect")), id);
            Assert.NotEqual(1u, id);
            var decoded =
                Assert.IsType<DisconnectPacket>(PacketCodec.ReadClientbound(ConnectionPhase.Play, encoded.Span));
            Assert.Equal(packet, decoded);
            Assert.Same(BuiltinPackets.Disconnect, decoded.Type);
            Assert.Same(decoded.Type, ids.Get((int)id));
            var configuration = PacketCodec.Encode(ConnectionPhase.Configuration, packet);
            Assert.Equal(1u, new Reader(configuration.Span).ReadVarUInt32());
            Assert.Equal(packet, PacketCodec.ReadClientbound(ConnectionPhase.Configuration, configuration.Span));
            Assert.Throws<InvalidDataException>(() =>
                PacketCodec.ReadClientbound(ConnectionPhase.Play,
                    new byte[] { 0xff, 0xff, 0xff, 0xff, 0x0f }));
        }
        finally
        {
            ids.Bind(original);
        }
    }

    [Fact]
    public void RegisteredInputRejectsTrailingData()
    {
        var input = new InputStatePacket(1, -1, 45, 20);
        var encoded = PacketCodec.Encode(ConnectionPhase.Play, input);
        Assert.Equal(input, PacketCodec.ReadServerbound(ConnectionPhase.Play, encoded.Span));
        var extra = encoded.ToArray().Concat(new byte[] { 0 }).ToArray();
        Assert.Throws<InvalidDataException>(() => PacketCodec.ReadServerbound(ConnectionPhase.Play, extra));
    }

    [Fact]
    public void ChunkUnloadRoundTripsAndRejectsTrailingData()
    {
        var packet = new ChunkUnloadPacket(
        [
            new ChunkPos(-3, 2, 7),
            new ChunkPos(1, 0, -2)
        ]);
        var encoded = PacketCodec.Encode(ConnectionPhase.Play, packet);
        var decoded = Assert.IsType<ChunkUnloadPacket>(
            PacketCodec.ReadClientbound(ConnectionPhase.Play, encoded.Span));

        Assert.Equal(packet.Positions, decoded.Positions);
        Assert.Same(BuiltinPackets.ChunkUnload, decoded.Type);

        var extra = encoded.ToArray().Concat(new byte[] { 0 }).ToArray();
        Assert.Throws<InvalidDataException>(() => PacketCodec.ReadClientbound(ConnectionPhase.Play, extra));
    }

    [Fact]
    public void ChunkRoundTripUsesBoundCanonicalStates()
    {
        TestRegistryBootstrap.Manager.AllocateIdTables();
        BlockStateIds.Build();
        var source = new Chunk(new ChunkPos(-2, 1, 3));
        var state = TestRegistryBootstrap.StatefulBlock.StateDefinition.States[^1];
        source.SetBlock(new BlockPos(5, 0, 2), state);
        var chunk = ChunkDataPacket.Capture(source);
        var decoded = Assert.IsType<ChunkDataPacket>(PacketCodec.ReadClientbound(ConnectionPhase.Play,
            PacketCodec.Encode(ConnectionPhase.Play, chunk).Span));
        Assert.Equal(chunk.Position, decoded.Position);
        Assert.Same(state, decoded.GetBlock(37));
        Assert.Same(BuiltinBlocks.Air.DefaultState, decoded.GetBlock(38));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(17)]
    [InlineData(129)]
    [InlineData(257)]
    public void ChunkRoundTripPreservesStoredEncoding(int count)
    {
        TestRegistryBootstrap.Manager.AllocateIdTables();
        BlockStateIds.Build();
        var states = TestRegistryBootstrap.PaletteBlock.StateDefinition.States;
        var storage = new BlockStateStorage(states[0]);
        for (var i = 0; i < Chunk.Volume; i++)
            storage.Set(i, states[i % count]);
        var source = new ChunkDataPacket(default, storage.Capture());

        var decoded = Assert.IsType<ChunkDataPacket>(PacketCodec.ReadClientbound(ConnectionPhase.Play,
            PacketCodec.Encode(ConnectionPhase.Play, source).Span));

        Assert.Equal(source.Blocks.Bits, decoded.Blocks.Bits);
        Assert.Equal(source.Blocks.EntryCount, decoded.Blocks.EntryCount);
        Assert.Same(states[0], decoded.GetBlock(0));
        Assert.Same(states[(Chunk.Volume - 1) % count], decoded.GetBlock(Chunk.Volume - 1));
    }

    [Fact]
    public void ChunkRoundTripAllowsFewEntriesAfterGrowthCompaction()
    {
        TestRegistryBootstrap.Manager.AllocateIdTables();
        BlockStateIds.Build();
        var states = TestRegistryBootstrap.PaletteBlock.StateDefinition.States;
        var storage = new BlockStateStorage(states[0]);
        for (var i = 1; i <= 16; i++)
            storage.Set(0, states[i]);
        var packet = new ChunkDataPacket(default, storage.Capture());

        var decoded = Assert.IsType<ChunkDataPacket>(PacketCodec.ReadClientbound(ConnectionPhase.Play,
            PacketCodec.Encode(ConnectionPhase.Play, packet).Span));

        Assert.Equal(5, decoded.Blocks.Bits);
        Assert.Equal(3, decoded.Blocks.EntryCount);
        Assert.Same(states[16], decoded.GetBlock(0));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(9)]
    [InlineData(32)]
    public void ChunkRejectsUnsupportedOrMismatchedBitWidths(byte bits)
    {
        TestRegistryBootstrap.Manager.AllocateIdTables();
        BlockStateIds.Build();
        var buffer = new ArrayBufferWriter<byte>();
        var writer = new Writer(buffer);
        WriteChunkHeader(ref writer, bits);

        Assert.Throws<InvalidDataException>(() =>
            PacketCodec.ReadClientbound(ConnectionPhase.Play, buffer.WrittenSpan));
    }

    [Fact]
    public void ChunkRejectsInvalidPaletteAndIndices()
    {
        TestRegistryBootstrap.Manager.AllocateIdTables();
        BlockStateIds.Build();
        var air = BlockStateIds.GetId(BuiltinBlocks.Air.DefaultState);
        var stone = BlockStateIds.GetId(BuiltinBlocks.Stone.DefaultState);

        Assert.Throws<InvalidDataException>(() =>
            PacketCodec.ReadClientbound(ConnectionPhase.Play, LocalChunkFrame([], 0)));
        Assert.Throws<InvalidDataException>(() =>
            PacketCodec.ReadClientbound(ConnectionPhase.Play, LocalChunkFrame(Enumerable.Range(0, 17).ToArray(), 0)));
        Assert.Throws<InvalidDataException>(() =>
            PacketCodec.ReadClientbound(ConnectionPhase.Play, LocalChunkFrame([air, air], 0)));
        Assert.Throws<InvalidDataException>(() =>
            PacketCodec.ReadClientbound(ConnectionPhase.Play, LocalChunkFrame([BlockStateIds.Count], 0)));
        Assert.Throws<InvalidDataException>(() =>
            PacketCodec.ReadClientbound(ConnectionPhase.Play, LocalChunkFrame([air, stone], 2)));
        var valid = LocalChunkFrame([air, stone], 0);
        Assert.Throws<EndOfStreamException>(() =>
            PacketCodec.ReadClientbound(ConnectionPhase.Play, valid.AsSpan(0, valid.Length - 1)));

        var buffer = new ArrayBufferWriter<byte>();
        var writer = new Writer(buffer);
        WriteChunkHeader(ref writer, (byte)BlockStateIds.Bits);
        for (var i = 0; i < PackedBlockStates.WordCount(BlockStateIds.Bits); i++)
            writer.WriteUInt64(i == 0 ? (ulong)BlockStateIds.Count : 0);
        Assert.Throws<InvalidDataException>(() =>
            PacketCodec.ReadClientbound(ConnectionPhase.Play, buffer.WrittenSpan));
    }

    private static byte[] LocalChunkFrame(int[] ids, ulong firstWord)
    {
        var buffer = new ArrayBufferWriter<byte>();
        var writer = new Writer(buffer);
        WriteChunkHeader(ref writer, 4);
        writer.WriteCount(ids.Length);
        foreach (var id in ids)
            writer.WriteCount(id);
        for (var i = 0; i < PackedBlockStates.WordCount(4); i++)
            writer.WriteUInt64(i == 0 ? firstWord : 0);
        return buffer.WrittenSpan.ToArray();
    }

    private static void WriteChunkHeader(ref Writer writer, byte bits)
    {
        writer.WriteVarUInt32(PlayId("chunk_data"));
        writer.WriteInt32(0);
        writer.WriteInt32(0);
        writer.WriteInt32(0);
        writer.WriteByte(bits);
    }

    [Fact]
    public void RemoteHandshakeBindsServerOrderAndDerivesOnlyPublishedBlockStates()
    {
        var manager = TestRegistryBootstrap.Manager;
        manager.AllocateIdTables();
        BlockStateIds.Build();
        var table = BuiltinIdTables.Block;
        ResourceKey[] keys =
        [
            table.GetKey(TestRegistryBootstrap.StatefulBlock),
            table.GetKey(BuiltinBlocks.Stone),
            table.GetKey(BuiltinBlocks.Air)
        ];
        var requestKey = ResourceKey.Parse("test:echo_request");
        var replyKey = ResourceKey.Parse("test:echo_reply");
        var unusedKey = ResourceKey.Parse("test:unused_request");
        var tables = manager.ExportIdMappings().Tables.Select(mapping =>
            mapping.RegistryKey == table.Key ? new RegistryIdMapping(table.Key, keys) :
            mapping.RegistryKey == RegistryKeys.ServerboundPacket ? new RegistryIdMapping(mapping.RegistryKey,
                [requestKey, .. mapping.Keys.Where(key => key != requestKey && key != unusedKey)]) :
            mapping.RegistryKey == RegistryKeys.ClientboundPacket ? new RegistryIdMapping(mapping.RegistryKey,
                [replyKey, .. mapping.Keys.Where(key => key != replyKey)]) : mapping).ToArray();
        var manifest = new ContentManifestPacket(new RegistryIdMappings(tables));
        using var deadline = new CancellationTokenSource(NetworkLimits.HandshakeTimeout);
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var endpoint = (IPEndPoint)listener.LocalEndpoint;
        var connecting = Task.Run(() => TcpConnectionTests.ConnectToPlayAsync(endpoint, "Alice", manager, []));
        try
        {
            using var accepted = listener.AcceptTcpClientAsync(deadline.Token).AsTask().GetAwaiter().GetResult();
            var connection = new TcpConnection(accepted);
            var serverConnection = new TcpServerConnection(connection);
            var preparation = serverConnection.PrepareAsync(manifest, [], new PlayerNames());
            try
            {
                var client = connecting.WaitAsync(deadline.Token).GetAwaiter().GetResult();
                Assert.True(preparation.WaitAsync(deadline.Token).GetAwaiter().GetResult().IsReady);
                Assert.Same(TestRegistryBootstrap.CustomIdValue, TestRegistryBootstrap.CustomIdTable.Get(0));
                var states = TestRegistryBootstrap.StatefulBlock.StateDefinition.States;
                for (var i = 0; i < states.Count; i++)
                {
                    Assert.Equal(i, BlockStateIds.GetId(states[i]));
                    Assert.Same(states[i], BlockStateIds.Get(i));
                }

                Assert.Equal(states.Count, BlockStateIds.GetId(BuiltinBlocks.Stone.DefaultState));
                Assert.Equal(states.Count + 1, BlockStateIds.GetId(BuiltinBlocks.Air.DefaultState));
                Assert.Throws<KeyNotFoundException>(() => BlockStateIds.GetId(BuiltinBlocks.Grass.DefaultState));

                var request = new TestPlayPackets.EchoRequest(42);
                Assert.False(PacketCodec.HasPlayId(new TestPlayPackets.UnusedRequest()));
                Assert.True(client.TrySend(request));
                connection.WaitForFrameAsync(TimeSpan.FromSeconds(5)).WaitAsync(deadline.Token).GetAwaiter()
                    .GetResult();
                Assert.True(connection.TryPeek(out var requestFrame));
                Assert.Equal(0u, new Reader(requestFrame.Span).ReadVarUInt32());
                Assert.True(serverConnection.TryReceive(out var received));
                Assert.Equal(request, Assert.IsType<TestPlayPackets.EchoRequest>(received));
                var reply = new TestPlayPackets.EchoReply("Alice", 42);
                Assert.True(serverConnection.TrySend(reply));
                Assert.Equal(reply, Assert.IsType<TestPlayPackets.EchoReply>(client.WaitForPacket()));
                var buffer = new ArrayBufferWriter<byte>();
                var writer = new Writer(buffer);
                writer.WriteVarUInt32(0);
                writer.WriteString(reply.Username);
                writer.WriteInt32(reply.Value);
                Assert.Equal(buffer.WrittenSpan.ToArray(), PacketCodec.Encode(ConnectionPhase.Play, reply).ToArray());
                Assert.True(connection.TrySend(buffer.WrittenMemory));
                Assert.Equal(reply, Assert.IsType<TestPlayPackets.EchoReply>(client.WaitForPacket()));

                var heartbeatWait = 2 * NetworkLimits.HeartbeatInterval;
                connection.WaitForFrameAsync(heartbeatWait).WaitAsync(deadline.Token).GetAwaiter().GetResult();
                Assert.True(serverConnection.TryReceive(out var serverboundHeartbeat));
                Assert.IsType<ServerboundHeartbeatPacket>(serverboundHeartbeat);
                Assert.IsType<ClientboundHeartbeatPacket>(client.WaitForPacket(heartbeatWait));
            }
            finally
            {
                connection.Close("The test stopped.");
                try
                {
                    preparation.GetAwaiter().GetResult();
                }
                finally
                {
                    connection.Destroy();
                }
            }
        }
        finally
        {
            listener.Stop();
            try
            {
                CloseClientWhenConnectedAsync(connecting).GetAwaiter().GetResult();
            }
            finally
            {
                manager.AllocateIdTables();
                BlockStateIds.Build();
            }
        }
    }

    [Fact]
    public async Task RemoteHandshakeRejectsAnIncompatibleMappingAsAConnectionFailure()
    {
        var manager = new RegistryManager();
        var registry = new Registry<object>(ResourceKey.Parse("test:content"));
        manager.Register(registry);
        manager.RegisterIdTable(new RegistryIdTable<object>(registry));
        manager.FreezeAll();
        await AssertRemoteMappingFailure(manager, new RegistryIdMappings([]), localFailure: false);
    }

    [Fact]
    public async Task RemoteHandshakeRejectsMissingRequiredPlayPacketBeforeReady()
    {
        var manager = TestRegistryBootstrap.Manager;
        manager.AllocateIdTables();
        var missingKey = ResourceKey.Parse("test:missing_play_packet");
        var tables = manager.ExportIdMappings().Tables.Select(mapping =>
            mapping.RegistryKey == RegistryKeys.ServerboundPacket
                ? new RegistryIdMapping(mapping.RegistryKey, [.. mapping.Keys, missingKey])
                : mapping).ToArray();
        try
        {
            await AssertRemoteMappingFailure(manager, new RegistryIdMappings(tables), localFailure: false,
                missingKey.ToString());
        }
        finally
        {
            manager.AllocateIdTables();
            BlockStateIds.Build();
        }
    }

    [Fact]
    public async Task RemoteHandshakeRejectsOmittedMandatoryClientPacketBeforeReady()
    {
        var manager = TestRegistryBootstrap.Manager;
        manager.AllocateIdTables();
        var heartbeatKey = BuiltinIdTables.ServerboundPacket.GetKey(BuiltinPackets.ServerboundHeartbeat);
        var tables = manager.ExportIdMappings().Tables.Select(mapping =>
            mapping.RegistryKey == RegistryKeys.ServerboundPacket
                ? new RegistryIdMapping(mapping.RegistryKey, [.. mapping.Keys.Where(key => key != heartbeatKey)])
                : mapping).ToArray();
        try
        {
            await AssertRemoteMappingFailure(manager, new RegistryIdMappings(tables), localFailure: false,
                "required client packet");
        }
        finally
        {
            manager.AllocateIdTables();
            BlockStateIds.Build();
        }
    }

    [Fact]
    public async Task RemoteHandshakeDoesNotWrapAnUnfrozenLocalRegistryAsAConnectionFailure()
    {
        var manager = new RegistryManager();
        var registry = new Registry<object>(ResourceKey.Parse("test:content"));
        manager.Register(registry);
        manager.RegisterIdTable(new RegistryIdTable<object>(registry));
        await AssertRemoteMappingFailure(manager, new RegistryIdMappings([new(registry.Key, [])]), localFailure: true);
    }

    private static async Task AssertRemoteMappingFailure(RegistryManager manager, RegistryIdMappings mappings,
        bool localFailure,
        string reason = "Mapping registries do not match")
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var address = (IPEndPoint)listener.LocalEndpoint;
        var connecting = Task.Run(() => TcpConnectionTests.ConnectToPlayAsync(address, "Alice", manager, []));
        try
        {
            var connection = new TcpConnection(await listener.AcceptTcpClientAsync(deadline.Token));
            var endpoint = new TcpServerConnection(connection);
            var preparing = endpoint.PrepareAsync(new ContentManifestPacket(mappings), [], new PlayerNames());
            try
            {
                if (localFailure)
                {
                    var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                        connecting.WaitAsync(deadline.Token));
                    Assert.Contains("must be frozen", error.Message, StringComparison.Ordinal);
                    connection.Close("The test server stopped.");
                }
                else
                {
                    var error = await Assert.ThrowsAsync<ConnectionClosedException>(() =>
                        connecting.WaitAsync(deadline.Token));
                    Assert.Contains(reason, error.Message, StringComparison.Ordinal);
                }

                var (username, isReady) = await preparing.WaitAsync(deadline.Token);
                Assert.Equal("Alice", username);
                Assert.False(isReady);
            }
            finally
            {
                connection.Close("The test stopped.");
                try
                {
                    await preparing;
                }
                finally
                {
                    connection.Destroy();
                }
            }
        }
        finally
        {
            listener.Stop();
            await CloseClientWhenConnectedAsync(connecting);
        }
    }

    private static async Task CloseClientWhenConnectedAsync(Task<TcpClientConnection> connecting)
    {
        await Task.WhenAny(connecting).ConfigureAwait(false);
        if (connecting.IsCompletedSuccessfully)
            (await connecting.ConfigureAwait(false)).Close();
    }

    [Fact]
    public void WorldUpdateUsesSingleStateIdsAndRejectsUnknownStates()
    {
        TestRegistryBootstrap.Manager.AllocateIdTables();
        BlockStateIds.Build();
        var states = TestRegistryBootstrap.StatefulBlock.StateDefinition.States;
        var update = new WorldUpdatePacket(1, [],
        [
            new(new BlockPos(0, 0, 0), states[1]), new(new BlockPos(1, 0, 0), states[2]),
            new(new BlockPos(2, 0, 0), states[3])
        ]);

        var encoded = PacketCodec.Encode(ConnectionPhase.Play, update);
        var decoded = Assert.IsType<WorldUpdatePacket>(PacketCodec.ReadClientbound(ConnectionPhase.Play, encoded.Span));

        Assert.Equal(1 + 8 + 1 + 1 + 3 * 13, encoded.Length);
        Assert.Equal<WorldUpdatePacket.BlockChange>(update.Changes, decoded.Changes);
        var buffer = new ArrayBufferWriter<byte>();
        var writer = new Writer(buffer);
        writer.WriteVarUInt32(PlayId("world_update"));
        writer.WriteInt64(1);
        writer.WriteCount(0);
        writer.WriteCount(1);
        PacketData.WritePosition(ref writer, default);
        writer.WriteCount(BlockStateIds.Count);
        Assert.Throws<InvalidDataException>(() =>
            PacketCodec.ReadClientbound(ConnectionPhase.Play, buffer.WrittenSpan));
    }

    [Theory]
    [InlineData(0, 0, true)]
    [InlineData(1, 0, true)]
    [InlineData(1, 0, false)]
    [InlineData(1, 1, false)]
    [InlineData(1, 2, true)]
    [InlineData(2, 0, true)]
    [InlineData(2, 3, true)]
    [InlineData(1, 4, false)]
    public void InteractionResultRoundTripsThroughItsRegisteredPacket(int action, int status, bool hasPosition)
    {
        var packet = new InteractionResultPacket((InteractionAction)action,
            new InteractionResult((InteractionStatus)status, hasPosition ? new BlockPos(-1, 64, 2) : null));

        var encoded = PacketCodec.Encode(ConnectionPhase.Play, packet);
        var decoded =
            Assert.IsType<InteractionResultPacket>(PacketCodec.ReadClientbound(ConnectionPhase.Play,
                encoded.Span));

        Assert.Equal(packet, decoded);
        Assert.Same(BuiltinPackets.InteractionResult, decoded.Type);
    }

    [Theory]
    [InlineData(3, 0)]
    [InlineData(0, 5)]
    public void InteractionResultRejectsUnknownActionOrStatus(int action, int status)
    {
        var packet = new InteractionResultPacket((InteractionAction)action,
            new InteractionResult((InteractionStatus)status));
        var encoded = PacketCodec.Encode(ConnectionPhase.Play, packet);

        Assert.Throws<InvalidDataException>(() => PacketCodec.ReadClientbound(ConnectionPhase.Play, encoded.Span));
    }

    [Fact]
    public void InteractionResultPreservesTheWorldOriginAsAPosition()
    {
        var packet = new InteractionResultPacket(InteractionAction.Use,
            new InteractionResult(InteractionStatus.Success, new BlockPos(0, 0, 0)));

        var decoded = Assert.IsType<InteractionResultPacket>(PacketCodec.ReadClientbound(ConnectionPhase.Play,
            PacketCodec.Encode(ConnectionPhase.Play, packet).Span));

        Assert.Equal(new BlockPos(0, 0, 0), decoded.Result.Position);
    }

    [Fact]
    public void RegisteredSoundRoundTripsWithItsWorldPosition()
    {
        var packet = new PlaySoundAtPacket(
            TestRegistryBootstrap.ItemUseSound, new(1.25, -2.5, 3.75), 0.4f, 1.5f, long.MinValue);
        var decoded = Assert.IsType<PlaySoundAtPacket>(PacketCodec.ReadClientbound(ConnectionPhase.Play,
            PacketCodec.Encode(ConnectionPhase.Play, packet).Span));

        Assert.Equal(packet, decoded);
        Assert.Same(BuiltinPackets.PlaySoundAt, decoded.Type);
    }

    [Fact]
    public void RegisteredNonSpatialSoundRoundTripsWithPlaybackParameters()
    {
        var packet = new PlaySoundPacket(BuiltinSoundEvents.BlockPlace, 0.4f, 1.5f, long.MinValue);
        var decoded = Assert.IsType<PlaySoundPacket>(PacketCodec.ReadClientbound(ConnectionPhase.Play,
            PacketCodec.Encode(ConnectionPhase.Play, packet).Span));

        Assert.Equal(packet, decoded);
        Assert.Same(BuiltinPackets.PlaySound, decoded.Type);
    }

    [Theory]
    [InlineData("play_sound", false)]
    [InlineData("play_sound", true)]
    [InlineData("play_sound_at", false)]
    [InlineData("play_sound_at", true)]
    public void SoundPacketRejectsUnknownSoundIdIncludingEmptyMapping(string packetName, bool emptyMapping)
    {
        var ids = BuiltinIdTables.SoundEvent;
        var original = ids.ExportMapping();
        try
        {
            if (emptyMapping)
                ids.Bind(new RegistryIdMapping(ids.Key, []));
            var buffer = new ArrayBufferWriter<byte>();
            var writer = new Writer(buffer);
            writer.WriteVarUInt32(PlayId(packetName));
            writer.WriteCount(ids.Count);
            if (packetName == "play_sound_at")
            {
                writer.WriteDouble(1);
                writer.WriteDouble(2);
                writer.WriteDouble(3);
            }

            writer.WriteSingle(1);
            writer.WriteSingle(1);
            writer.WriteInt64(0);

            Assert.Throws<InvalidDataException>(() =>
                PacketCodec.ReadClientbound(ConnectionPhase.Play, buffer.WrittenSpan));
        }
        finally
        {
            ids.Bind(original);
        }
    }

    [Theory]
    [InlineData(double.NaN, 0, 0)]
    [InlineData(0, double.PositiveInfinity, 0)]
    [InlineData(0, 0, double.NegativeInfinity)]
    public void SoundPacketRejectsNonFinitePosition(double x, double y, double z)
    {
        var packet = new PlaySoundAtPacket(BuiltinSoundEvents.BlockPlace, new(x, y, z), 1, 1, 0);
        var encoded = PacketCodec.Encode(ConnectionPhase.Play, packet);

        Assert.Throws<InvalidDataException>(() => PacketCodec.ReadClientbound(ConnectionPhase.Play, encoded.Span));
    }

    [Theory]
    [InlineData(false, float.NaN, 1)]
    [InlineData(false, -1, 1)]
    [InlineData(false, 1, float.PositiveInfinity)]
    [InlineData(false, 1, 0)]
    [InlineData(true, float.NaN, 1)]
    [InlineData(true, -1, 1)]
    [InlineData(true, 1, float.PositiveInfinity)]
    [InlineData(true, 1, 0)]
    public void SoundPacketsRejectInvalidPlaybackParameters(bool spatial, float volume, float pitch)
    {
        ClientboundPacket packet = spatial
            ? new PlaySoundAtPacket(BuiltinSoundEvents.BlockPlace, new(0, 0, 0), volume, pitch, 0)
            : new PlaySoundPacket(BuiltinSoundEvents.BlockPlace, volume, pitch, 0);
        var encoded = PacketCodec.Encode(ConnectionPhase.Play, packet);

        Assert.Throws<InvalidDataException>(() => PacketCodec.ReadClientbound(ConnectionPhase.Play, encoded.Span));
    }

    private static uint PlayId(string name) =>
        (uint)BuiltinIdTables.ClientboundPacket.GetId(ResourceKey.Create("pangu", name));
}

[CollectionDefinition("Network globals", DisableParallelization = true)]
public sealed class NetworkGlobalsCollection;