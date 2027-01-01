using System.Buffers;
using System.Net;
using System.Net.Sockets;
using PanguEngine.Audio;
using PanguEngine.Chat;
using PanguEngine.Client.World;
using PanguEngine.Network;
using PanguEngine.Network.Packets;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.Network.Packets.Serverbound;
using PanguEngine.Network.Serialization;
using PanguEngine.Registries;
using PanguEngine.Server;
using PanguEngine.Server.Game;
using PanguEngine.Tests.Client.Game;
using PanguEngine.Tests.Server;
using PanguEngine.Tests.World.Entities;
using PanguEngine.World.Blocks;
using PanguEngine.World.Chunking;
using PanguEngine.World.Entities;
using PanguEngine.World.Interaction;
using PanguEngine.World.Items;

namespace PanguEngine.Tests.Network;

[Collection("Network globals")]
public sealed class PacketCodecTests
{
    [Fact]
    public void PlayerListPacketsUseSessionIdsAndOnlyAddIncludesNames()
    {
        var add = new PlayerListAddPacket([new(128, "A", null), new(0, "B", TimeSpan.Zero)]);
        var frame = TcpFraming.Encode(ConnectionPhase.Play, add).Body;
        Assert.Equal(new byte[] { (byte)PlayId("player_list_add"), 2, 128, 1, 1, 65, 255, 255, 0, 1, 66, 0, 0 },
            frame.ToArray());
        var added = Assert.IsType<PlayerListAddPacket>(PacketCodec.ReadClientbound(ConnectionPhase.Play, frame.Span));
        Assert.Equal(add.Players, added.Players);
        Assert.Throws<EndOfStreamException>(() => PacketCodec.ReadClientbound(ConnectionPhase.Play, frame.Span[..^1]));
        byte[] trailing = [.. frame.Span, 0];
        Assert.Throws<InvalidDataException>(() => PacketCodec.ReadClientbound(ConnectionPhase.Play, trailing));

        var remove = new PlayerListRemovePacket([0, 128]);
        frame = TcpFraming.Encode(ConnectionPhase.Play, remove).Body;
        Assert.Equal(new byte[] { (byte)PlayId("player_list_remove"), 2, 0, 128, 1 }, frame.ToArray());
        var removed =
            Assert.IsType<PlayerListRemovePacket>(PacketCodec.ReadClientbound(ConnectionPhase.Play, frame.Span));
        Assert.Equal(remove.NetworkIds, removed.NetworkIds);

        var ping = new PlayerListPingPacket([new(128, TimeSpan.FromMilliseconds(29999.9)), new(0, null)]);
        frame = TcpFraming.Encode(ConnectionPhase.Play, ping).Body;
        Assert.Equal(new byte[] { (byte)PlayId("player_list_ping"), 2, 128, 1, 0x2f, 0x75, 0, 255, 255 },
            frame.ToArray());
        var updated =
            Assert.IsType<PlayerListPingPacket>(PacketCodec.ReadClientbound(ConnectionPhase.Play, frame.Span));
        Assert.Equal(new PlayerPing(128, TimeSpan.FromMilliseconds(29999)), updated.Pings[0]);
        Assert.Equal(ping.Pings[1], updated.Pings[1]);
    }

    [Fact]
    public void PlayerListRejectsInvalidAndDuplicateEntries()
    {
        static void Reject(ClientboundPacket packet)
        {
            var encoded = TcpFraming.Encode(ConnectionPhase.Play, packet).Body;
            Assert.Throws<InvalidDataException>(() => PacketCodec.ReadClientbound(ConnectionPhase.Play, encoded.Span));
        }

        var alice = new PlayerInfo(1, "Alice", null);
        Reject(new PlayerListAddPacket([alice, new(1, "Bob", null)]));
        Reject(new PlayerListAddPacket([alice, new(2, "ALICE", null)]));
        Reject(new PlayerListAddPacket([new(2, "invalid name", null)]));
        Reject(new PlayerListAddPacket([new(2, new string('x', PlayerNames.MaxLength + 1), null)]));
        Reject(new PlayerListAddPacket([alice with { Ping = NetworkLimits.FrameTimeout }]));
        Reject(new PlayerListRemovePacket([0, 0]));
        Reject(new PlayerListRemovePacket([uint.MaxValue, uint.MaxValue]));
        Reject(new PlayerListPingPacket([new(1, null), new(1, TimeSpan.Zero)]));
        Reject(new PlayerListPingPacket([new(1, TimeSpan.FromMilliseconds(65534))]));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(NetworkLimits.MaxConnections + 1)]
    public void InvalidPlayerCountIsRejectedBeforeReadingEntries(int count)
    {
        var buffer = new ArrayBufferWriter<byte>();
        var writer = new Writer(buffer);
        writer.WriteVarUInt32(PlayId("player_list_add"));
        writer.WriteCount(count);
        Assert.Throws<InvalidDataException>(() =>
            PacketCodec.ReadClientbound(ConnectionPhase.Play, buffer.WrittenSpan));
    }

    [Fact]
    public void ChatInputAndMessageRoundTripThroughPlayRegistrations()
    {
        var input = new ChatInputPacket(new string('你', 340) + "abcd");
        Assert.Equal(input, PacketCodec.ReadServerbound(ConnectionPhase.Play,
            TcpFraming.Encode(ConnectionPhase.Play, input).Body.Span));
        var message = new ChatMessagePacket(new(BuiltinMessageCategories.Public, $"Alice: {input.Text}"));
        Assert.Equal(message, PacketCodec.ReadClientbound(ConnectionPhase.Play,
            TcpFraming.Encode(ConnectionPhase.Play, message).Body.Span));
        var result = new ChatMessagePacket(new(BuiltinMessageCategories.Command, "Teleported."));
        Assert.Equal(result, PacketCodec.ReadClientbound(ConnectionPhase.Play,
            TcpFraming.Encode(ConnectionPhase.Play, result).Body.Span));
        var custom = new ChatMessagePacket(new(TestRegistryBootstrap.CustomMessageCategory, "Custom message"));
        Assert.Equal(custom, PacketCodec.ReadClientbound(ConnectionPhase.Play,
            TcpFraming.Encode(ConnectionPhase.Play, custom).Body.Span));
    }

    [Fact]
    public void ChatInputRejectsTextExceedingUtf8ByteLimit()
    {
        var encoded = TcpFraming.Encode(ConnectionPhase.Play, new ChatInputPacket(new string('你', 342))).Body;
        Assert.Throws<InvalidDataException>(() => PacketCodec.ReadServerbound(ConnectionPhase.Play, encoded.Span));
    }

    [Fact]
    public void ChatMessageRejectsTextExceedingUtf8ByteLimit()
    {
        var packet = new ChatMessagePacket(new(BuiltinMessageCategories.Public, new string('你', 683)));
        var encoded = TcpFraming.Encode(ConnectionPhase.Play, packet).Body;

        Assert.Throws<InvalidDataException>(() => PacketCodec.ReadClientbound(ConnectionPhase.Play, encoded.Span));
    }

    [Theory]
    [InlineData("Invalid\n")]
    [InlineData("Invalid\0")]
    public void ChatMessageRejectsControlCharacters(string text)
    {
        var packet = new ChatMessagePacket(new(BuiltinMessageCategories.Public, text));
        var encoded = TcpFraming.Encode(ConnectionPhase.Play, packet).Body;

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

    [Theory]
    [InlineData(false, 0u, 30)]
    [InlineData(true, 0u, 39)]
    [InlineData(true, 300u, 40)]
    public void EntityTeleportIncludesTheIdOnlyWithLook(bool hasLook, uint teleportId, int payloadSize)
    {
        var packet = new EntityTeleportPacket(uint.MaxValue, new(1.5, 30, -2),
            hasLook ? PlayerLook.FromAngles(90.1, -20.2) : null, teleportId);
        var frame = TcpFraming.Encode(ConnectionPhase.Play, packet).Body;
        var reader = new Reader(frame.Span);
        Assert.Equal((uint)BuiltinIdTables.ClientboundPacket.GetId(BuiltinPackets.EntityTeleport),
            reader.ReadVarUInt32());
        Assert.Equal(payloadSize, reader.RemainingLength);
        Assert.Equal(packet.NetworkId, reader.ReadVarUInt32());
        Assert.Equal(packet.Position.X, reader.ReadDouble());
        Assert.Equal(packet.Position.Y, reader.ReadDouble());
        Assert.Equal(packet.Position.Z, reader.ReadDouble());
        Assert.Equal(hasLook, reader.ReadBoolean());
        if (packet.Look is { } look)
        {
            Assert.Equal(look.YawUnits, reader.ReadInt32());
            Assert.Equal(look.PitchUnits, reader.ReadInt32());
            Assert.Equal(teleportId, reader.ReadVarUInt32());
        }

        reader.EnsureEnd();
        Assert.Equal(packet, PacketCodec.ReadClientbound(ConnectionPhase.Play, frame.Span));
    }

    [Fact]
    public void EntityTeleportRejectsInvalidLookFlagAndIncompleteOrUnexpectedFields()
    {
        var packet = new EntityTeleportPacket(1, default);
        var positionOnly = TcpFraming.Encode(ConnectionPhase.Play, packet).Body.ToArray();
        Assert.Throws<EndOfStreamException>(() =>
            PacketCodec.ReadClientbound(ConnectionPhase.Play, positionOnly[..^1]));
        Assert.Throws<InvalidDataException>(() =>
            PacketCodec.ReadClientbound(ConnectionPhase.Play, [.. positionOnly, 0]));
        positionOnly[^1] = 2;
        Assert.Throws<InvalidDataException>(() => PacketCodec.ReadClientbound(ConnectionPhase.Play, positionOnly));

        var withLook = packet with { Look = new PlayerLook(), TeleportId = 300 };
        var frame = TcpFraming.Encode(ConnectionPhase.Play, withLook).Body;
        Assert.Throws<EndOfStreamException>(() => PacketCodec.ReadClientbound(ConnectionPhase.Play, frame.Span[..^2]));
        Assert.Throws<EndOfStreamException>(() => PacketCodec.ReadClientbound(ConnectionPhase.Play, frame.Span[..^1]));
        Assert.Throws<InvalidDataException>(() =>
            PacketCodec.ReadClientbound(ConnectionPhase.Play, [.. frame.Span, 0]));
    }

    [Theory]
    [InlineData(1u, 1)]
    [InlineData(300u, 2)]
    [InlineData(uint.MaxValue, 5)]
    public void TeleportConfirmationContainsExactlyOneVarUInt32(uint teleportId, int payloadSize)
    {
        var confirm = new TeleportConfirmPacket(teleportId);
        var frame = TcpFraming.Encode(ConnectionPhase.Play, confirm).Body;
        var reader = new Reader(frame.Span);
        Assert.Equal((uint)BuiltinIdTables.ServerboundPacket.GetId(BuiltinPackets.TeleportConfirm),
            reader.ReadVarUInt32());
        Assert.Equal(payloadSize, reader.RemainingLength);
        Assert.Equal(teleportId, reader.ReadVarUInt32());
        reader.EnsureEnd();
        Assert.Equal(confirm, PacketCodec.ReadServerbound(ConnectionPhase.Play, frame.Span));
        Assert.Throws<EndOfStreamException>(() => PacketCodec.ReadServerbound(ConnectionPhase.Play, frame.Span[..^1]));
        Assert.Throws<InvalidDataException>(() =>
            PacketCodec.ReadServerbound(ConnectionPhase.Play, [.. frame.Span, 0]));
    }

    [Fact]
    public void EntityTeleportRejectsNonFiniteCoordinates()
    {
        var packet = new EntityTeleportPacket(0, new(1, 2, double.NaN));
        var encoded = TcpFraming.Encode(ConnectionPhase.Play, packet).Body;
        Assert.Throws<InvalidDataException>(() => PacketCodec.ReadClientbound(ConnectionPhase.Play, encoded.Span));
    }

    [Theory]
    [InlineData(-(180 << 23) - 1, 0)]
    [InlineData(180 << 23, 0)]
    [InlineData(0, -(89 << 24) - 1)]
    [InlineData(0, (89 << 24) + 1)]
    public void PlayerInputAndEntityTeleportRejectInvalidLook(int yaw, int pitch)
    {
        var look = new PlayerLook(yaw, pitch);
        var teleport = TcpFraming.Encode(ConnectionPhase.Play, new EntityTeleportPacket(0, default, look)).Body;
        var input = TcpFraming.Encode(ConnectionPhase.Play, new PlayerInputPacket(Look: look)).Body;
        Assert.Throws<InvalidDataException>(() => PacketCodec.ReadClientbound(ConnectionPhase.Play, teleport.Span));
        Assert.Throws<InvalidDataException>(() => PacketCodec.ReadServerbound(ConnectionPhase.Play, input.Span));
    }

    [Theory]
    [InlineData(1, 3)]
    [InlineData(2, 9)]
    [InlineData(3, 11)]
    [InlineData(4, 2)]
    [InlineData(5, 4)]
    [InlineData(6, 10)]
    [InlineData(7, 12)]
    public void PlayerInputRoundTripsOnlyThePresentGroups(int flags, int payloadSize)
    {
        var packet = new PlayerInputPacket(
            (flags & 1) != 0 ? PlayerMove.FromAxes(1, -1) : null,
            (flags & 2) != 0 ? PlayerLook.FromAngles(179.99999999, -89) : null,
            (flags & 4) != 0 ? InteractionAction.Pick : null);
        var frame = TcpFraming.Encode(ConnectionPhase.Play, packet).Body;
        var reader = new Reader(frame.Span);
        Assert.Equal((uint)BuiltinIdTables.ServerboundPacket.GetId(BuiltinPackets.PlayerInput), reader.ReadVarUInt32());
        Assert.Equal(payloadSize, reader.RemainingLength);
        Assert.Equal(flags, reader.ReadByte());
        if (packet.Move.HasValue)
        {
            Assert.Equal(127, reader.ReadSByte());
            Assert.Equal(-127, reader.ReadSByte());
        }

        if (packet.Look.HasValue)
        {
            Assert.Equal(-180 * (1 << 23), reader.ReadInt32());
            Assert.Equal(-89 * (1 << 24), reader.ReadInt32());
        }

        if (packet.Action.HasValue)
            Assert.Equal(2, reader.ReadByte());
        reader.EnsureEnd();
        Assert.Equal(packet, PacketCodec.ReadServerbound(ConnectionPhase.Play, frame.Span));
    }

    [Theory]
    [InlineData(new byte[] { 0 })]
    [InlineData(new byte[] { 9, 0, 0 })]
    [InlineData(new byte[] { 1, 128, 0 })]
    [InlineData(new byte[] { 1, 0, 128 })]
    [InlineData(new byte[] { 2, 0, 0, 0, 90, 0, 0, 0, 0 })]
    [InlineData(new byte[] { 2, 0, 0, 0, 0, 0, 0, 0, 90 })]
    [InlineData(new byte[] { 4, 3 })]
    public void PlayerInputRejectsInvalidGroups(byte[] payload)
    {
        var buffer = new ArrayBufferWriter<byte>();
        var writer = new Writer(buffer);
        writer.WriteCount(BuiltinIdTables.ServerboundPacket.GetId(BuiltinPackets.PlayerInput));
        writer.WriteRawBytes(payload);
        Assert.Throws<InvalidDataException>(() =>
            PacketCodec.ReadServerbound(ConnectionPhase.Play, buffer.WrittenSpan));
    }

    [Fact]
    public void PlayerInputRoundsHalfStepsToEvenBeforeEnteringEitherConnection()
    {
        var input = new PlayerInputPacket(PlayerMove.FromAxes(0.5, -0.5),
            PlayerLook.FromAngles(2.5 / (1 << 23), -3.5 / (1 << 24)));
        var expected = new PlayerInputPacket(new PlayerMove(64, -64), new PlayerLook(2, -4));
        var connection = new InMemoryConnection();
        Assert.True(connection.TrySend(input));
        Assert.True(((IServerConnection)connection).TryReceive(out var local));
        Assert.Equal(expected, local);
        var frame = TcpFraming.Encode(ConnectionPhase.Play, input).Body;
        Assert.Equal(expected, PacketCodec.ReadServerbound(ConnectionPhase.Play, frame.Span));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SynchronizedHeldItemRejectsUnknownIdIncludingEmptyMapping(bool emptyMapping)
    {
        var ids = BuiltinIdTables.Item;
        var original = ids.ExportMapping();
        try
        {
            if (emptyMapping)
                ids.Bind(new RegistryIdMapping(ids.Key, []));
            var fields = new ArrayBufferWriter<byte>();
            var writer = new Writer(fields);
            writer.WriteRawBytes(new byte[41]);
            writer.WriteCount(ids.Count);
            var initial = TestEntities.Initial(new(1, BuiltinEntityTypes.Player, fields.WrittenMemory));
            var encoded = TcpFraming.Encode(ConnectionPhase.Play, initial).Body;
            var decoded = Assert.IsType<InitialWorldStatePacket>(PacketCodec.ReadClientbound(ConnectionPhase.Play,
                encoded.Span));
            Assert.Throws<ConnectionClosedException>(() => ClientWorld.DecodeInitialPlayer(decoded));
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
                var game = ClientGameTests.CreateGame("\uD800");
                ClientGameTests.RunOnClientThread(() =>
                    game.RunAsync(new NetworkAddress(endpoint.Address.ToString(), endpoint.Port), []));
                return game;
            });
            using var server = await listener.AcceptTcpClientAsync(stop.Token);
            var stream = server.GetStream();
            var prefix = new byte[NetworkLimits.MaxPrefixBytes];
            var frame = await TcpFraming.ReadAsync(stream, prefix, stop.Token);
            Assert.IsType<ClientHelloPacket>(PacketCodec.ReadServerbound(ConnectionPhase.Handshake,
                frame!.Value.Body.Span));
            await TcpFraming.WriteAsync(stream, TcpFraming.Encode(ConnectionPhase.Handshake, new LoginStartPacket()),
                stop.Token);

            var failed = await connecting.WaitAsync(stop.Token);
            Assert.NotNull(failed.FailureReason);
            Assert.False(failed.IsPlaying);
            Assert.Null(ClientGameTests.GetConnection(failed));
            Assert.Throws<InvalidOperationException>(() => failed.World);
            Assert.Null(await TcpFraming.ReadAsync(stream, prefix, stop.Token));
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task QueuedPlayProbeIsHandledWithoutLosingPacketsBeforeAMalformedProbe()
    {
        var manager = TestRegistryBootstrap.Manager;
        manager.AllocateIdTables();
        var timeout = TimeSpan.FromSeconds(5);
        using var stop = new CancellationTokenSource(timeout);
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var socket = new TcpClient();
        await socket.ConnectAsync((IPEndPoint)listener.LocalEndpoint, stop.Token);
        using var server = await listener.AcceptTcpClientAsync(stop.Token);
        var transport = new TcpConnection(socket);
        var client = new TcpClientConnection(transport);
        try
        {
            var reply = new TestPlayPackets.EchoReply("Alice", 42);
            var notice = new DisconnectPacket("Server maintenance.");
            byte[] widePing = [13, (byte)(PlayId("ping") | 0x80), 0x80, 0x80, 0x80, 0, 124, 0, 0, 0, 0, 0, 0, 0];
            TcpFrame[] frames =
            [
                TcpFraming.Encode(ConnectionPhase.Handshake, new LoginStartPacket()),
                TcpFraming.Encode(ConnectionPhase.Login, new LoginSuccessPacket()),
                TcpFraming.Encode(ConnectionPhase.Configuration, new PingPacket(42)),
                TcpFraming.Encode(ConnectionPhase.Configuration, new ContentManifestPacket(manager.ExportIdMappings())),
                TcpFraming.Encode(ConnectionPhase.Configuration, new PlayStartPacket()),
                TcpFraming.Encode(ConnectionPhase.Play, reply),
                TcpFraming.Encode(ConnectionPhase.Play, new PingPacket(123)),
                new TcpFrame(widePing, widePing.Length - 1),
                TcpFraming.Encode(ConnectionPhase.Play, notice),
                new TcpFrame(new byte[] { 1, (byte)PlayId("ping") }, 1)
            ];
            foreach (var frame in frames)
                await TcpFraming.WriteAsync(server.GetStream(), frame, stop.Token);
            Assert.True(SpinWait.SpinUntil(() => transport.IncomingCount == frames.Length, timeout));

            await client.SetupAsync("Alice", manager, [], stop.Token);
            var prefix = new byte[NetworkLimits.MaxPrefixBytes];

            async Task<ServerboundPacket> ReadAsync(ConnectionPhase phase)
            {
                var frame = await TcpFraming.ReadAsync(server.GetStream(), prefix, stop.Token);
                return PacketCodec.ReadServerbound(phase, frame!.Value.Body.Span);
            }

            Assert.IsType<ClientHelloPacket>(await ReadAsync(ConnectionPhase.Handshake));
            Assert.IsType<LoginRequestPacket>(await ReadAsync(ConnectionPhase.Login));
            Assert.Equal(new PongPacket(42), await ReadAsync(ConnectionPhase.Configuration));
            Assert.IsType<ClientModsPacket>(await ReadAsync(ConnectionPhase.Configuration));
            Assert.IsType<ContentReadyPacket>(await ReadAsync(ConnectionPhase.Configuration));
            Assert.Equal(new PongPacket(123), await ReadAsync(ConnectionPhase.Play));
            Assert.Equal(new PongPacket(124), await ReadAsync(ConnectionPhase.Play));
            Assert.Equal(reply, client.WaitForPacket(timeout));
            Assert.Equal(notice, client.WaitForPacket(timeout));
            Assert.Throws<ConnectionClosedException>(() => client.TryReceive(out _));
            Assert.True(client.IsClosed);
        }
        finally
        {
            await client.CloseAsync();
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ClientStaysInConfigurationUntilServerConfirmsPlay(bool ready, bool accepted)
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
            var prefix = new byte[NetworkLimits.MaxPrefixBytes];
            var frame = await TcpFraming.ReadAsync(stream, prefix, stop.Token);
            Assert.IsType<ClientHelloPacket>(PacketCodec.ReadServerbound(ConnectionPhase.Handshake,
                frame!.Value.Body.Span));
            await TcpFraming.WriteAsync(stream, TcpFraming.Encode(ConnectionPhase.Handshake, new LoginStartPacket()),
                stop.Token);
            frame = await TcpFraming.ReadAsync(stream, prefix, stop.Token);
            Assert.IsType<LoginRequestPacket>(PacketCodec.ReadServerbound(ConnectionPhase.Login,
                frame!.Value.Body.Span));
            await TcpFraming.WriteAsync(stream, TcpFraming.Encode(ConnectionPhase.Login, new LoginSuccessPacket()),
                stop.Token);
            await TcpFraming.WriteAsync(stream, TcpFraming.Encode(ConnectionPhase.Configuration, new PingPacket(42)),
                stop.Token);
            frame = await TcpFraming.ReadAsync(stream, prefix, stop.Token);
            Assert.Equal(new PongPacket(42), PacketCodec.ReadServerbound(ConnectionPhase.Configuration,
                frame!.Value.Body.Span));
            frame = await TcpFraming.ReadAsync(stream, prefix, stop.Token);
            Assert.IsType<ClientModsPacket>(PacketCodec.ReadServerbound(ConnectionPhase.Configuration,
                frame!.Value.Body.Span));
            const string rejected = "Configuration was not accepted.";
            if (ready)
            {
                var manager = TestRegistryBootstrap.Manager;
                manager.AllocateIdTables();
                await TcpFraming.WriteAsync(stream, TcpFraming.Encode(ConnectionPhase.Configuration,
                    new ContentManifestPacket(manager.ExportIdMappings())), stop.Token);
                frame = await TcpFraming.ReadAsync(stream, prefix, stop.Token);
                Assert.IsType<ContentReadyPacket>(PacketCodec.ReadServerbound(ConnectionPhase.Configuration,
                    frame!.Value.Body.Span));
                if (accepted)
                {
                    var start = TcpFraming.Encode(ConnectionPhase.Configuration, new PlayStartPacket());
                    var ping = TcpFraming.Encode(ConnectionPhase.Play, new PingPacket(123));
                    await stream.WriteAsync(start.Data.ToArray().Concat(ping.Data.ToArray()).ToArray(), stop.Token);
                    var client = await connecting.WaitAsync(stop.Token);
                    try
                    {
                        frame = await TcpFraming.ReadAsync(stream, prefix, stop.Token);
                        Assert.Equal(new PongPacket(123), PacketCodec.ReadServerbound(ConnectionPhase.Play,
                            frame!.Value.Body.Span));
                        Assert.False(client.TryReceive(out _));
                    }
                    finally
                    {
                        await client.CloseAsync();
                    }

                    return;
                }

                await TcpFraming.WriteAsync(stream,
                    TcpFraming.Encode(ConnectionPhase.Configuration, new DisconnectPacket(rejected)), stop.Token);
            }
            else
            {
                await TcpFraming.WriteAsync(stream,
                    TcpFraming.Encode(ConnectionPhase.Play, new PingPacket(42)), stop.Token);
            }

            var error = await Assert.ThrowsAsync<ConnectionClosedException>(() => connecting.WaitAsync(stop.Token));
            if (ready)
                Assert.Equal(rejected, error.Message);
            Assert.Null(await TcpFraming.ReadAsync(stream, prefix, stop.Token));
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public void PacketIdsAreScopedToTheCurrentPhaseAndDirection()
    {
        var start = TcpFraming.Encode(ConnectionPhase.Handshake, new LoginStartPacket()).Body;
        var success = TcpFraming.Encode(ConnectionPhase.Login, new LoginSuccessPacket()).Body;
        Assert.Equal(new byte[] { 2 }, start.ToArray());
        Assert.Equal(start.ToArray(), success.ToArray());
        Assert.IsType<LoginStartPacket>(PacketCodec.ReadClientbound(ConnectionPhase.Handshake, start.Span));
        Assert.IsType<LoginSuccessPacket>(PacketCodec.ReadClientbound(ConnectionPhase.Login, start.Span));

        var ready = TcpFraming.Encode(ConnectionPhase.Configuration, new ContentReadyPacket()).Body;
        Assert.Equal(new byte[] { 3 }, ready.ToArray());
        Assert.IsType<ContentReadyPacket>(PacketCodec.ReadServerbound(ConnectionPhase.Configuration, ready.Span));
        Assert.Throws<InvalidDataException>(() => PacketCodec.ReadServerbound(ConnectionPhase.Login, ready.Span));

        var ping = TcpFraming.Encode(ConnectionPhase.Configuration, new PingPacket(42)).Body;
        var pong = TcpFraming.Encode(ConnectionPhase.Configuration, new PongPacket(42)).Body;
        Assert.Equal(new byte[] { 4, 42, 0, 0, 0, 0, 0, 0, 0 }, ping.ToArray());
        Assert.Equal(ping.ToArray(), pong.ToArray());
        Assert.Equal(new PingPacket(42), PacketCodec.ReadClientbound(ConnectionPhase.Configuration, ping.Span));
        Assert.Equal(new PongPacket(42), PacketCodec.ReadServerbound(ConnectionPhase.Configuration, pong.Span));
        Assert.Throws<EndOfStreamException>(() =>
            PacketCodec.ReadServerbound(ConnectionPhase.Configuration, pong.Span[..^1]));
        Assert.Throws<InvalidDataException>(() => PacketCodec.ReadClientbound(ConnectionPhase.Login, ping.Span));

        var input = new PlayerInputPacket(new PlayerMove());
        Assert.Throws<InvalidOperationException>(() => TcpFraming.Encode(ConnectionPhase.Configuration, input));
        Assert.Throws<InvalidOperationException>(() =>
            TcpFraming.Encode(ConnectionPhase.Login, new LoginStartPacket()));
    }

    [Theory]
    [InlineData(0u, 1)]
    [InlineData(128u, 2)]
    [InlineData(uint.MaxValue, 5)]
    public void EntityNetworkIdsRoundTripUsingVariableLengthEncoding(uint networkId, int byteCount)
    {
        var state = TestEntities.Player(networkId, new(1, 2, 3), 45, 10, BuiltinItems.Dirt);
        var initial = new InitialWorldStatePacket(3, 7, 0.05, 17_000, new TimeOnly(23, 58, 3), true, 128, state);
        var encodedInitial = TcpFraming.Encode(ConnectionPhase.Play, initial).Body;
        var decodedInitial =
            Assert.IsType<InitialWorldStatePacket>(PacketCodec.ReadClientbound(ConnectionPhase.Play,
                encodedInitial.Span));

        Assert.Equal((3, 7L, 0.05, 128u),
            (decodedInitial.WorldId, decodedInitial.Tick, decodedInitial.StepSeconds, decodedInitial.TeleportId));
        Assert.Equal((17_000, new TimeOnly(23, 58, 3), true),
            (decodedInitial.DayLengthTicks, decodedInitial.TimeOfDay, decodedInitial.IsPaused));
        Assert.Equal(networkId, decodedInitial.Player.NetworkId);
        var world = TestEntities.Open(decodedInitial);
        Assert.Equal((1d, 2d, 3d), (world.Player.Position.X, world.Player.Position.Y, world.Player.Position.Z));
        Assert.Equal((45d, 10d), (world.Player.Yaw, world.Player.Pitch));
        Assert.Same(BuiltinItems.Dirt, world.Player.HeldItem);
        Assert.Equal(1 + 4 + 8 + 8 + 4 + 8 + 1 + 2 + byteCount + 1 + 1 + 42, encodedInitial.Length);

        var delta = TestEntities.ChangePlayer(networkId, p => p.Position = new(2, 2, 3), world.Player.Position);
        var update = new WorldUpdatePacket(8, [], [], [delta], []);
        var encodedUpdate = TcpFraming.Encode(ConnectionPhase.Play, update).Body;
        var decodedUpdate =
            Assert.IsType<WorldUpdatePacket>(PacketCodec.ReadClientbound(ConnectionPhase.Play, encodedUpdate.Span));

        world.Apply(decodedUpdate);
        Assert.Equal(networkId, Assert.Single(decodedUpdate.Deltas).NetworkId);
        Assert.Equal(2, world.Player.Position.X);
        Assert.Equal(1 + 8 + 4 + byteCount + 1 + 6, encodedUpdate.Length);
        world.Destroy();
    }

    [Fact]
    public void ReceivedEntityFieldsRetainTheirFrameSlicesUntilApplied()
    {
        var player = TestEntities.Player(1, new(8, 0, 0));
        var initial = TcpFraming.Encode(ConnectionPhase.Play, TestEntities.Initial(player, tick: 7)).Body;
        var move = TestEntities.ChangePlayer(1, p => p.Position = new(9, 0, 0), new(8, 0, 0));
        var update = TcpFraming.Encode(ConnectionPhase.Play,
            new WorldUpdatePacket(8, [], [TestEntities.Player(2, yaw: 45)], [move], [])).Body;
        byte[] received = [0, .. initial.Span, .. update.Span];
        ReadOnlyMemory<byte> first = received.AsMemory(1, initial.Length);
        ReadOnlyMemory<byte> second = received.AsMemory(1 + initial.Length);

        var start = Assert.IsType<InitialWorldStatePacket>(
            PacketCodec.ReadClientboundFrame(ConnectionPhase.Play, first));
        var change = Assert.IsType<WorldUpdatePacket>(PacketCodec.ReadClientboundFrame(ConnectionPhase.Play, second));
        Assert.True(first.Span.Overlaps(start.Player.Fields.Span));
        Assert.True(second.Span.Overlaps(Assert.Single(change.Spawned).Fields.Span));
        Assert.True(second.Span.Overlaps(Assert.Single(change.Deltas).Fields.Span));
        Assert.Throws<EndOfStreamException>(() => PacketCodec.ReadClientboundFrame(ConnectionPhase.Play, first[..^1]));
        Assert.Throws<EndOfStreamException>(() => PacketCodec.ReadClientboundFrame(ConnectionPhase.Play, second[..^2]));

        var world = TestEntities.Open(start);
        world.Apply(change);
        Assert.Equal(9, world.Player.Position.X);
        Assert.True(world.Entities.TryGetEntity(2, out var other));
        Assert.Equal(45, Assert.IsType<PlayerEntity>(other).Yaw);
        world.Destroy();
    }

    [Fact]
    public void BorrowedPacketInputCanBeOverwrittenBeforeApplyingEntityFields()
    {
        var spawn = TestEntities.Player(2, yaw: 45);
        var move = TestEntities.ChangePlayer(1, p => p.Position = new(9, 0, 0));
        var input = TcpFraming.Encode(ConnectionPhase.Play, new WorldUpdatePacket(8, [], [spawn], [move], []))
            .Body.ToArray();
        var update = Assert.IsType<WorldUpdatePacket>(PacketCodec.ReadClientbound(ConnectionPhase.Play, input));
        Array.Clear(input);

        Assert.Equal(spawn.Fields.ToArray(), Assert.Single(update.Spawned).Fields.ToArray());
        Assert.Equal(move.Fields.ToArray(), Assert.Single(update.Deltas).Fields.ToArray());
    }

    [Theory]
    [InlineData(0.4, 0, new byte[] { 1, 10, 1, 0xb4, 0x66, 0, 0 })]
    [InlineData(0.5, 0, new byte[] { 1, 12, 1, 0x80, 0x80, 1, 0, 0 })]
    [InlineData(-0.5, 0, new byte[] { 1, 10, 1, 0xff, 0x7f, 0, 0 })]
    [InlineData(0, 0.08, new byte[] { 1, 4, 5, 40 })]
    [InlineData(0, 721, new byte[] { 1, 6, 5, 0x80, 4 })]
    [InlineData(1d / 32768, 0, new byte[] { 1, 8, 1, 0, 0, 0 })]
    [InlineData(-1d / 32768, 0, new byte[] { 1, 8, 1, 0, 0, 0 })]
    [InlineData(3d / 32768, 0, new byte[] { 1, 8, 1, 4, 0, 0 })]
    [InlineData(-3d / 32768, 0, new byte[] { 1, 8, 1, 3, 0, 0 })]
    public void PoseChangesUseQuantizedDifferencesAndOnlyChangedFields(double x, double yaw, byte[] expected)
    {
        var delta = TestEntities.ChangePlayer(1, player =>
        {
            player.Position = new(x, 0, 0);
            player.Yaw = yaw;
        });
        var frame = TcpFraming.Encode(ConnectionPhase.Play, new WorldUpdatePacket(1, [], [], [delta], [])).Body;
        var reader = new Reader(frame.Span);
        reader.ReadVarUInt32();
        Assert.Equal(1L, reader.ReadInt64());
        Assert.Equal(0u, reader.ReadVarUInt32());
        Assert.Equal(0u, reader.ReadVarUInt32());
        Assert.Equal(1u, reader.ReadVarUInt32());
        Assert.Equal(expected, reader.ReadRawBytes(expected.Length).ToArray());
        Assert.Equal(0u, reader.ReadVarUInt32());
        reader.EnsureEnd();
    }

    [Fact]
    public void ConsecutiveChangesAreDifferencesOfAbsoluteQuantizedValues()
    {
        var delta = TestEntities.ChangePlayer(1, p => p.Position = new(0.8, 0, 0), new(0.4, 0, 0));
        Assert.Equal(new byte[] { 1, 0xb2, 0x66, 0, 0 }, delta.Fields.ToArray());
    }

    [Fact]
    public void LastUnencodableAxisFallsBackWithoutWritingAPartialPosition()
    {
        var server = new ServerGame();
        var source = server.WorldManager.DefaultWorld.Entities.Spawn(EntityManagerTests.ProbeType.Create());
        source.InterpolationDistance = 1L << 40;
        source.Position = new(0.4, 0.8, 1L << 39);
        source.Number += 20;
        var change = EntityFieldData.CaptureDelta(source)!.Value;
        Assert.False(change.ResetPosition);
        var reader = new Reader(change.Fields.Span);
        Assert.Equal(0u, reader.ReadVarUInt32());
        Assert.Equal(0.4, reader.ReadDouble());
        Assert.Equal(0.8, reader.ReadDouble());
        Assert.Equal((double)(1L << 39), reader.ReadDouble());
        Assert.Equal(5u, reader.ReadVarUInt32());
        Assert.Equal(20, reader.ReadVarInt32ZigZag());
        reader.EnsureEnd();
        server.Destroy();
    }

    [Fact]
    public void TagsForFields63And64StraddleTheSingleByteBoundary()
    {
        var game = new ServerGame();
        var source = game.WorldManager.DefaultWorld.Entities.Spawn(TestEntities.WideType.Create());
        var (viewer, connection) = MultiplayerGameTests.CreatePlayer(game, "Alice", out var initial);
        var world = TestEntities.Open(initial);
        world.Apply(MultiplayerGameTests.Publish(viewer, connection));
        source.Field64 = 12;
        source.Field63 = 34;
        var update = game.CreateUpdate(viewer);
        Assert.NotNull(update);
        Assert.Equal(new byte[] { 0x7e, 34, 0x80, 1, 12 }, Assert.Single(update.Deltas).Fields.ToArray());
        world.Apply(update);
        Assert.True(world.Entities.TryGetEntity(source.NetworkId, out var entity));
        var replica = Assert.IsType<TestEntities.WideEntity>(entity);
        Assert.Equal(34, replica.Field63);
        Assert.Equal(12, replica.Field64);
        world.Destroy();
        game.Destroy();
    }

    [Theory]
    [InlineData(25, false, new byte[] { 0x32 })]
    [InlineData(25, true, new byte[] { 0x33 })]
    [InlineData(63, false, new byte[] { 0x7e })]
    [InlineData(64, false, new byte[] { 0x80, 1 })]
    [InlineData(63, true, new byte[] { 0x7f })]
    [InlineData(64, true, new byte[] { 0x81, 1 })]
    public void ResetBitSharesTheFieldLengthHeader(int size, bool reset, byte[] header)
    {
        var delta = new EntityDelta(1, reset, new byte[size]);
        var frame = TcpFraming.Encode(ConnectionPhase.Play, new WorldUpdatePacket(1, [], [], [delta], [])).Body;
        var update = Assert.IsType<WorldUpdatePacket>(PacketCodec.ReadClientbound(ConnectionPhase.Play, frame.Span));
        var decoded = Assert.Single(update.Deltas);
        Assert.Equal(reset, decoded.ResetPosition);
        Assert.Equal(size, decoded.Fields.Length);
        Assert.Equal(header, frame.Span.Slice(1 + 8 + 3 + 1, header.Length).ToArray());
        Assert.Equal(1 + 8 + 4 + 1 + header.Length + size, frame.Length);
    }

    [Fact]
    public void EmptyEntityChangeIsRejected()
    {
        var frame = TcpFraming.Encode(ConnectionPhase.Play,
            new WorldUpdatePacket(1, [], [], [new(1, false, default)], [])).Body;
        Assert.Throws<InvalidDataException>(() => PacketCodec.ReadClientbound(ConnectionPhase.Play, frame.Span));
    }

    [Theory]
    [InlineData(-1, 0, 0.05)]
    [InlineData(0, -1, 0.05)]
    [InlineData(0, 0, 0)]
    [InlineData(0, 0, double.NaN)]
    [InlineData(0, 0, 0.05, 0, 0L)]
    [InlineData(0, 0, 0.05, 1, -1L)]
    [InlineData(0, 0, 0.05, 1, TimeSpan.TicksPerDay)]
    public void InitialWorldRejectsInvalidMetadataBeforeReadingThePlayer(int id, long tick, double step,
        int dayLength = 28_800, long time = 0)
    {
        var buffer = new ArrayBufferWriter<byte>();
        var writer = new Writer(buffer);
        WriteInitialWorldHeader(ref writer, id, tick, step, dayLength, time);

        Assert.Throws<InvalidDataException>(() =>
            PacketCodec.ReadClientbound(ConnectionPhase.Play, buffer.WrittenSpan));
    }

    [Fact]
    public void TimeUpdatesPreserveTheWholeDayRangeAndRejectUnknownActions()
    {
        var packet = new WorldTimePacket(TimeOnly.MaxValue, WorldTimeAction.Synchronize);
        var frame = TcpFraming.Encode(ConnectionPhase.Play, packet).Body.ToArray();
        Assert.Equal(packet, PacketCodec.ReadClientbound(ConnectionPhase.Play, frame));
        frame[^1] = byte.MaxValue;
        Assert.Throws<InvalidDataException>(() => PacketCodec.ReadClientbound(ConnectionPhase.Play, frame));
    }

    [Fact]
    public void UpdatesRejectConflictingOperationsOnTheSameNetworkId()
    {
        var update = TcpFraming.Encode(ConnectionPhase.Play,
            new WorldUpdatePacket(0, [0], [], [TestEntities.ChangePlayer(0, p => p.Yaw = 1)], [])).Body;

        Assert.Throws<InvalidDataException>(() => PacketCodec.ReadClientbound(ConnectionPhase.Play, update.Span));
    }

    [Fact]
    public void MinimumSizeEntityRecordsCanExceedTheConnectionLimit()
    {
        var entity = TestEntities.EmptyType.Create();
        var spawned = Enumerable.Range(0, NetworkLimits.MaxConnections + 1)
            .Select(id => EntitySpawn.Capture(entity) with { NetworkId = (uint)id }).ToArray();
        var encoded = TcpFraming.Encode(ConnectionPhase.Play, new WorldUpdatePacket(1, [], spawned, [], [])).Body;
        var decoded = Assert.IsType<WorldUpdatePacket>(PacketCodec.ReadClientbound(ConnectionPhase.Play, encoded.Span));
        Assert.Equal(spawned.Length, decoded.Spawned.Count);
        var world = new ClientWorld(0);
        world.Apply(decoded);
        Assert.Equal(spawned.Length, world.Entities.Count);
        world.Destroy();
        Assert.Throws<EndOfStreamException>(() =>
            PacketCodec.ReadClientbound(ConnectionPhase.Play, encoded.Span[..^1]));
    }

    [Fact]
    public void EntryRequiresExactlyOneControlledSpawn()
    {
        var buffer = new ArrayBufferWriter<byte>();
        var writer = new Writer(buffer);
        WriteInitialWorldHeader(ref writer, 0, 1, 0.05);
        Assert.Throws<EndOfStreamException>(() =>
            PacketCodec.ReadClientbound(ConnectionPhase.Play, buffer.WrittenSpan));
        PacketData.WriteSpawn(ref writer, TestEntities.Player(1));
        PacketData.WriteSpawn(ref writer, TestEntities.Player(2));
        Assert.Throws<InvalidDataException>(() =>
            PacketCodec.ReadClientbound(ConnectionPhase.Play, buffer.WrittenSpan));
    }

    [Fact]
    public void InitialWorldRequiresAPlayerTypeForTheControlledId()
    {
        var spawn = EntitySpawn.Capture(EntityManagerTests.ProbeType.Create());
        var bytes = TcpFraming.Encode(ConnectionPhase.Play, TestEntities.Initial(spawn)).Body;
        Assert.Throws<InvalidDataException>(() => PacketCodec.ReadClientbound(ConnectionPhase.Play, bytes.Span));
    }

    [Fact]
    public void InMemoryWorldFrameSizesMatchActualEncodingAcrossHeaderBoundaries()
    {
        var player = TestEntities.Player(uint.MaxValue);
        var entity = TestEntities.WideType.Create();
        entity.Rotation = new(-1, 1, 0, 0);
        var other = EntitySpawn.Capture(entity) with { NetworkId = 128 };
        ClientboundPacket[] packets =
        [
            TestEntities.Initial(player, int.MaxValue, 1, uint.MaxValue),
            new WorldUpdatePacket(1, [], [], [], []),
            new WorldUpdatePacket(1, Enumerable.Range(0, 127).Select(i => (uint)i).ToArray(), [other],
                [new(16384, false, new byte[63]), new(uint.MaxValue, true, new byte[64])],
                [
                    new(new(1, 2, 3), BuiltinBlocks.Stone.DefaultState),
                    new(new(-1, 0, 1), TestRegistryBootstrap.PaletteBlock.StateDefinition.States[^1])
                ]),
            new WorldUpdatePacket(1, Enumerable.Range(0, 128).Select(i => (uint)i).ToArray(), [], [], [])
        ];

        foreach (var packet in packets)
            Assert.Equal(TcpFraming.Encode(ConnectionPhase.Play, packet).BodyLength,
                PacketData.GetWorldFrameSize(packet));
    }

    [Fact]
    public void VariableIntegersFitOrFailAsAWholeAtTheFrameLimit()
    {
        var prefix = new byte[NetworkLimits.MaxFrameBytes - 2];
        var exact = new PacketBuffer(NetworkLimits.MaxFrameBytes);
        var writer = new Writer(exact);
        writer.WriteRawBytes(prefix);
        writer.WriteVarUInt64(128);
        Assert.Equal(NetworkLimits.MaxFrameBytes, exact.WrittenMemory.Length);
        Assert.Equal(new byte[] { 0x80, 1 }, exact.WrittenMemory.Span[^2..].ToArray());

        var oversized = new PacketBuffer(NetworkLimits.MaxFrameBytes);
        var other = new Writer(oversized);
        other.WriteRawBytes(prefix);
        Assert.Throws<FrameTooLargeException>(() => other.WriteVarUInt32(16384));
        Assert.Equal(prefix.Length, oversized.WrittenMemory.Length);
    }

    [Fact]
    public void OnlyAnEmptyStringFitsInTheLastByteOfAFrame()
    {
        var prefix = new byte[NetworkLimits.MaxFrameBytes - 1];
        var exact = new PacketBuffer(NetworkLimits.MaxFrameBytes);
        var writer = new Writer(exact);
        writer.WriteRawBytes(prefix);
        writer.WriteString("");
        Assert.Equal(NetworkLimits.MaxFrameBytes, exact.WrittenMemory.Length);
        Assert.Equal((byte)0, exact.WrittenMemory.Span[^1]);

        var other = new Writer(new PacketBuffer(NetworkLimits.MaxFrameBytes));
        other.WriteRawBytes(prefix);
        Assert.Throws<FrameTooLargeException>(() => other.WriteString("A"));
    }

    [Fact]
    public void PoseOnlyFinalSpawnFitsExactlyAtTheWorldUpdateFrameLimit()
    {
        var world = TestEntities.Open(TestEntities.Initial(TestEntities.Player(0)));
        var probe = EntityManagerTests.ProbeType.Create();
        var empty = EntitySpawn.Capture(TestEntities.EmptyType.Create()) with { NetworkId = 2 };
        Assert.Equal(25, empty.Fields.Length);

        WorldUpdatePacket Capture(int labelLength)
        {
            probe.Label = new string('x', labelLength);
            var large = EntitySpawn.Capture(probe) with { NetworkId = 1 };
            return new WorldUpdatePacket(0, [], [large, empty], [], []);
        }

        const int sampleLength = 1 << 14;
        var overhead = TcpFraming.Encode(ConnectionPhase.Play, Capture(sampleLength)).BodyLength - sampleLength;
        var update = Capture(NetworkLimits.MaxFrameBytes - overhead);
        var encoded = TcpFraming.Encode(ConnectionPhase.Play, update).Body;
        Assert.Equal(NetworkLimits.MaxFrameBytes, encoded.Length);
        Assert.Equal(encoded.Length, PacketData.GetWorldFrameSize(update));
        world.Apply(Assert.IsType<WorldUpdatePacket>(PacketCodec.ReadClientbound(ConnectionPhase.Play,
            encoded.Span)));
        Assert.True(world.Entities.TryGetEntity(1, out var replica));
        Assert.Equal(probe.Label, Assert.IsType<EntityManagerTests.ProbeEntity>(replica).Label);
        Assert.True(world.Entities.TryGetEntity(2, out var last));
        Assert.IsType<TestEntities.EmptyEntity>(last);
        world.Destroy();

        var oversized = Capture(NetworkLimits.MaxFrameBytes - overhead + 1);
        Assert.Equal(NetworkLimits.MaxFrameBytes + 1, PacketData.GetWorldFrameSize(oversized));
        Assert.Throws<FrameTooLargeException>(() => TcpFraming.Encode(ConnectionPhase.Play, oversized));
        var connection = new InMemoryConnection();
        var server = (IServerConnection)connection;
        Assert.True(server.TrySend(update));
        Assert.Same(update, connection.WaitForPacket(TimeSpan.Zero));
        Assert.Throws<FrameTooLargeException>(() => server.TrySend(oversized));
        Assert.False(connection.TryReceive(out _));
    }

    [Fact]
    public void WorldDeltaFitsTheExactFrameLimitAndOneExtraByteRejectsTheWholePacket()
    {
        var game = new ServerGame();
        var source = game.WorldManager.DefaultWorld.Entities.Spawn(EntityManagerTests.ProbeType.Create());
        var (viewer, connection) = MultiplayerGameTests.CreatePlayer(game, "Alice", out var initial);
        var world = TestEntities.Open(initial);
        world.Apply(MultiplayerGameTests.Publish(viewer, connection));
        const int sampleLength = 1 << 14;
        source.Label = new string('x', sampleLength);
        var overhead = TcpFraming.Encode(ConnectionPhase.Play, game.CreateUpdate(viewer)!).BodyLength - sampleLength;
        source.Label = new string('x', NetworkLimits.MaxFrameBytes - overhead);
        ServerEngine.PublishPlayUpdate(game, viewer);
        game.FinishPublication();
        var update = Assert.IsType<WorldUpdatePacket>(connection.WaitForPacket(TimeSpan.Zero));
        var frame = TcpFraming.Encode(ConnectionPhase.Play, update).Body;
        Assert.Equal(NetworkLimits.MaxFrameBytes, frame.Length);
        Assert.Equal(frame.Length, PacketData.GetWorldFrameSize(update));
        world.Apply(Assert.IsType<WorldUpdatePacket>(PacketCodec.ReadClientbound(ConnectionPhase.Play, frame.Span)));
        Assert.True(world.Entities.TryGetEntity(source.NetworkId, out var replica));
        Assert.Equal(source.Label, Assert.IsType<EntityManagerTests.ProbeEntity>(replica).Label);

        source.Label += "x";
        var oversized = game.CreateUpdate(viewer);
        Assert.NotNull(oversized);
        Assert.Equal(NetworkLimits.MaxFrameBytes + 1, PacketData.GetWorldFrameSize(oversized));
        Assert.Throws<FrameTooLargeException>(() => TcpFraming.Encode(ConnectionPhase.Play, oversized));
        ServerEngine.PublishPlayUpdate(game, viewer);
        Assert.IsType<DisconnectPacket>(connection.WaitForPacket(TimeSpan.Zero));
        world.Destroy();
        game.Destroy();
    }

    [Fact]
    public void SpawnRejectsAnUnmappedEntityType()
    {
        var buffer = new ArrayBufferWriter<byte>();
        var writer = new Writer(buffer);
        WriteInitialWorldHeader(ref writer, 0, 1, 0.05);
        writer.WriteVarUInt32(0);
        writer.WriteCount(BuiltinIdTables.EntityType.Count);
        writer.WriteBytes(new byte[25]);
        Assert.Throws<InvalidDataException>(() =>
            PacketCodec.ReadClientbound(ConnectionPhase.Play, buffer.WrittenSpan));
    }

    private static void WriteInitialWorldHeader(ref Writer writer, int worldId, long tick, double step,
        int dayLength = 28_800, long time = 0)
    {
        writer.WriteVarUInt32(PlayId("initial_world_state"));
        writer.WriteInt32(worldId);
        writer.WriteInt64(tick);
        writer.WriteDouble(step);
        writer.WriteInt32(dayLength);
        writer.WriteInt64(time);
        writer.WriteBoolean(false);
        writer.WriteVarUInt32(0);
    }

    [Theory]
    [InlineData(double.NaN, 0, 0)]
    [InlineData(0, double.PositiveInfinity, 0)]
    [InlineData(0, 0, double.NaN)]
    [InlineData(0, 0, -89.5)]
    [InlineData(0, 0, 89.5)]
    public void PlayerSnapshotRejectsInvalidPoseBeforeAdmission(double x, double yaw, double pitch)
    {
        var buffer = new ArrayBufferWriter<byte>();
        var writer = new Writer(buffer);
        writer.WriteDouble(x);
        writer.WriteDouble(0);
        writer.WriteDouble(0);
        writer.WriteByte(0);
        writer.WriteDouble(yaw);
        writer.WriteDouble(pitch);
        writer.WriteCount(BuiltinIdTables.Item.GetId(BuiltinItems.Stone));
        var spawn = new EntitySpawn(0, BuiltinEntityTypes.Player, buffer.WrittenMemory);
        var update = new WorldUpdatePacket(1, [], [spawn], [], []);
        var encoded = TcpFraming.Encode(ConnectionPhase.Play, update).Body;
        var decoded = Assert.IsType<WorldUpdatePacket>(PacketCodec.ReadClientbound(ConnectionPhase.Play, encoded.Span));
        var world = new ClientWorld(0);
        Assert.Throws<ConnectionClosedException>(() => world.Apply(decoded));
        Assert.Empty(world.Entities);
        world.Destroy();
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
            var encoded = TcpFraming.Encode(ConnectionPhase.Play, packet).Body;

            var id = new Reader(encoded.Span).ReadVarUInt32();
            Assert.Equal((uint)Array.IndexOf(keys, ResourceKey.Parse("pangu:disconnect")), id);
            Assert.NotEqual(1u, id);
            var decoded =
                Assert.IsType<DisconnectPacket>(PacketCodec.ReadClientbound(ConnectionPhase.Play, encoded.Span));
            Assert.Equal(packet, decoded);
            Assert.Same(BuiltinPackets.Disconnect, decoded.Type);
            Assert.Same(decoded.Type, ids.Get((int)id));
            var configuration = TcpFraming.Encode(ConnectionPhase.Configuration, packet).Body;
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
    public void RegisteredInputRejectsTruncationAndTrailingData()
    {
        var input = new PlayerInputPacket(PlayerMove.FromAxes(1, -1), PlayerLook.FromAngles(45, 20));
        var encoded = TcpFraming.Encode(ConnectionPhase.Play, input).Body;
        Assert.Throws<EndOfStreamException>(() =>
            PacketCodec.ReadServerbound(ConnectionPhase.Play, encoded.Span[..^1]));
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
        var encoded = TcpFraming.Encode(ConnectionPhase.Play, packet).Body;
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
            TcpFraming.Encode(ConnectionPhase.Play, chunk).Body.Span));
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
            TcpFraming.Encode(ConnectionPhase.Play, source).Body.Span));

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
            TcpFraming.Encode(ConnectionPhase.Play, packet).Body.Span));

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
                var encoded = TcpFraming.Encode(ConnectionPhase.Play, reply);
                Assert.Equal(buffer.WrittenSpan.ToArray(), encoded.Body.ToArray());
                Assert.True(connection.TrySend(encoded));
                Assert.Equal(reply, Assert.IsType<TestPlayPackets.EchoReply>(client.WaitForPacket()));

                var before = client.Statistics;
                Assert.NotNull(serverConnection.Ping);
                var receivedBeforeProbe = connection.Statistics.ReceivedPackets;
                var replies = 0;
                while (connection.Statistics.ReceivedPackets == receivedBeforeProbe)
                {
                    deadline.Token.ThrowIfCancellationRequested();
                    Assert.True(serverConnection.TrySend(reply));
                    replies++;
                    Thread.Sleep(100);
                }

                Assert.Equal(0, serverConnection.IncomingCount);
                for (var i = 0; i < replies; i++)
                    Assert.Equal(reply, client.WaitForPacket(TimeSpan.FromSeconds(2)));
                Assert.False(client.TryReceive(out _));
                Assert.True(SpinWait.SpinUntil(() => client.Statistics.SentPackets > before.SentPackets,
                    TimeSpan.FromSeconds(2)));
                var after = client.Statistics;
                Assert.True(after.SentBytes > before.SentBytes);
                Assert.True(after.ReceivedPackets > before.ReceivedPackets + replies);
                Assert.True(after.ReceivedBytes > before.ReceivedBytes + replies * encoded.Data.Length);
                Assert.Throws<ConnectionClosedException>(() => client.WaitForPacket(TimeSpan.FromMilliseconds(20)));
                Assert.False(client.IsClosed);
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

    [Theory]
    [InlineData("pangu:ping")]
    [InlineData("pangu:pong")]
    [InlineData("pangu:player_list_add")]
    [InlineData("pangu:player_list_remove")]
    [InlineData("pangu:player_list_ping")]
    [InlineData("pangu:world_time")]
    [InlineData("pangu:player_input")]
    [InlineData("pangu:teleport_confirm")]
    public async Task RemoteHandshakeRejectsOmittedMandatoryPlayPacketBeforeReady(string name)
    {
        var manager = TestRegistryBootstrap.Manager;
        manager.AllocateIdTables();
        var omitted = ResourceKey.Parse(name);
        var tables = manager.ExportIdMappings().Tables.Select(mapping =>
            mapping.RegistryKey == RegistryKeys.ServerboundPacket ||
            mapping.RegistryKey == RegistryKeys.ClientboundPacket
                ? new RegistryIdMapping(mapping.RegistryKey, [.. mapping.Keys.Where(key => key != omitted)])
                : mapping).ToArray();
        try
        {
            await AssertRemoteMappingFailure(manager, new RegistryIdMappings(tables), localFailure: false,
                "required Play packet");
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
        var update = new WorldUpdatePacket(1, [], [], [],
        [
            new(new BlockPos(0, 0, 0), states[1]), new(new BlockPos(1, 0, 0), states[2]),
            new(new BlockPos(2, 0, 0), states[3])
        ]);

        var encoded = TcpFraming.Encode(ConnectionPhase.Play, update).Body;
        var decoded = Assert.IsType<WorldUpdatePacket>(PacketCodec.ReadClientbound(ConnectionPhase.Play, encoded.Span));

        Assert.Equal(1 + 8 + 3 + 1 + 3 * 13, encoded.Length);
        Assert.Equal<WorldUpdatePacket.BlockChange>(update.Changes, decoded.Changes);
        var buffer = new ArrayBufferWriter<byte>();
        var writer = new Writer(buffer);
        writer.WriteVarUInt32(PlayId("world_update"));
        writer.WriteInt64(1);
        writer.WriteCount(0);
        writer.WriteCount(0);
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

        var encoded = TcpFraming.Encode(ConnectionPhase.Play, packet).Body;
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
        var encoded = TcpFraming.Encode(ConnectionPhase.Play, packet).Body;

        Assert.Throws<InvalidDataException>(() => PacketCodec.ReadClientbound(ConnectionPhase.Play, encoded.Span));
    }

    [Fact]
    public void InteractionResultPreservesTheWorldOriginAsAPosition()
    {
        var packet = new InteractionResultPacket(InteractionAction.Use,
            new InteractionResult(InteractionStatus.Success, new BlockPos(0, 0, 0)));

        var decoded = Assert.IsType<InteractionResultPacket>(PacketCodec.ReadClientbound(ConnectionPhase.Play,
            TcpFraming.Encode(ConnectionPhase.Play, packet).Body.Span));

        Assert.Equal(new BlockPos(0, 0, 0), decoded.Result.Position);
    }

    [Fact]
    public void RegisteredSoundRoundTripsWithItsWorldPosition()
    {
        var packet = new PlaySoundAtPacket(
            TestRegistryBootstrap.ItemUseSound, new(1.25, -2.5, 3.75), 0.4f, 1.5f, long.MinValue);
        var decoded = Assert.IsType<PlaySoundAtPacket>(PacketCodec.ReadClientbound(ConnectionPhase.Play,
            TcpFraming.Encode(ConnectionPhase.Play, packet).Body.Span));

        Assert.Equal(packet, decoded);
        Assert.Same(BuiltinPackets.PlaySoundAt, decoded.Type);
    }

    [Fact]
    public void RegisteredNonSpatialSoundRoundTripsWithPlaybackParameters()
    {
        var packet = new PlaySoundPacket(BuiltinSoundEvents.BlockPlace, 0.4f, 1.5f, long.MinValue);
        var decoded = Assert.IsType<PlaySoundPacket>(PacketCodec.ReadClientbound(ConnectionPhase.Play,
            TcpFraming.Encode(ConnectionPhase.Play, packet).Body.Span));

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
        var encoded = TcpFraming.Encode(ConnectionPhase.Play, packet).Body;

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
        var encoded = TcpFraming.Encode(ConnectionPhase.Play, packet).Body;

        Assert.Throws<InvalidDataException>(() => PacketCodec.ReadClientbound(ConnectionPhase.Play, encoded.Span));
    }

    private static uint PlayId(string name) =>
        (uint)BuiltinIdTables.ClientboundPacket.GetId(ResourceKey.Create("pangu", name));
}

[CollectionDefinition("Network globals", DisableParallelization = true)]
public sealed class NetworkGlobalsCollection;