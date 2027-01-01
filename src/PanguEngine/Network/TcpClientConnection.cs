using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Net.Sockets;
using System.Text;
using PanguEngine.Network.Packets;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.Network.Packets.Serverbound;
using PanguEngine.Registries;
using PanguEngine.World.Blocks;

namespace PanguEngine.Network;

/// <summary>Connects a client to a remote server and exchanges typed packets over TCP.</summary>
internal sealed class TcpClientConnection(TcpConnection connection) : IClientConnection
{
    private ConnectionPhase _phase = ConnectionPhase.Handshake;
    private TimeSpan? DefaultWait => _phase == ConnectionPhase.Play ? null : NetworkLimits.FrameTimeout;

    public bool IsClosed => connection.IsClosed;
    public ConnectionStatistics Statistics => connection.Statistics;

    public bool TrySend(ServerboundPacket packet) => connection.TrySend(TcpFraming.Encode(_phase, packet));

    public bool TryReceive([NotNullWhen(true)] out ClientboundPacket? packet)
    {
        packet = null;
        if (!connection.TryPeek(out var frame))
            return false;
        try
        {
            packet = PacketCodec.ReadClientboundFrame(_phase, frame);
        }
        catch (Exception error) when (error is InvalidDataException or EndOfStreamException or DecoderFallbackException)
        {
            connection.Close(error.Message);
            throw new ConnectionClosedException(error.Message);
        }

        connection.Consume();
        return true;
    }

    public ClientboundPacket WaitForPacket(TimeSpan? timeout = null)
    {
        var start = Stopwatch.GetTimestamp();
        var limit = timeout ?? DefaultWait;
        while (true)
        {
            if (TryReceive(out var packet))
                return packet;
            var remaining = limit - Stopwatch.GetElapsedTime(start);
            if (remaining <= TimeSpan.Zero)
                throw new ConnectionClosedException("Timed out waiting for server data.");
            connection.WaitForFrame(remaining);
        }
    }

    public async ValueTask<ClientboundPacket> WaitForPacketAsync(TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        var started = Stopwatch.GetTimestamp();
        var limit = timeout ?? DefaultWait;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (TryReceive(out var packet))
                return packet;
            var remaining = limit - Stopwatch.GetElapsedTime(started);
            if (remaining <= TimeSpan.Zero)
                throw new ConnectionClosedException("Timed out waiting for server data.");
            await connection.WaitForFrameAsync(remaining ?? Timeout.InfiniteTimeSpan, cancellationToken);
        }
    }

    public void Close() => connection.Destroy();

    internal Task CloseAsync() => connection.DestroyAsync();

    internal static async Task<TcpClientConnection> ConnectAsync(string host, int port,
        CancellationToken cancellationToken)
    {
        var client = new TcpClient();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(NetworkLimits.ConnectTimeout);
        try
        {
            await client.ConnectAsync(host, port, deadline.Token);
        }
        catch (Exception error) when (error is SocketException or OperationCanceledException or NotSupportedException)
        {
            client.Dispose();
            cancellationToken.ThrowIfCancellationRequested();
            throw new ConnectionClosedException($"Could not connect to {host}:{port}: {error.Message}");
        }

        return new TcpClientConnection(new TcpConnection(client));
    }

    /// <summary>Configures the remote session before exchanging Play packets.</summary>
    /// <param name="username">The player name presented to the server.</param>
    /// <param name="registries">The client's content registries.</param>
    /// <param name="mods">The client's loaded mod versions.</param>
    /// <param name="cancellationToken">Cancels connection setup.</param>
    /// <returns>A task that completes when the server accepts the configured session.</returns>
    internal async Task SetupAsync(string username, RegistryManager registries, IReadOnlyList<ModVersionEntry> mods,
        CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var manifest = await RequestManifestAsync(username, mods, started, cancellationToken);
            registries.BindIdTables(manifest.Mappings);
            ValidateRequiredPlayPackets();
            BlockStateIds.Build();
            if (Stopwatch.GetElapsedTime(started) >= NetworkLimits.HandshakeTimeout)
                throw new ConnectionClosedException("Connection setup timed out.");
            SendSetup(new ContentReadyPacket());
            await WaitExpectedAsync<PlayStartPacket>(started, cancellationToken);
            _phase = ConnectionPhase.Play;
            connection.BeginPlay(isServer: false);
        }
        catch (Exception error) when (error is InvalidDataException or EncoderFallbackException)
        {
            throw new ConnectionClosedException(error.Message);
        }
    }

    private async Task<ContentManifestPacket> RequestManifestAsync(string username, IReadOnlyList<ModVersionEntry> mods,
        long started, CancellationToken cancellationToken)
    {
        SendSetup(new ClientHelloPacket(PacketCodec.ProtocolVersion));
        await WaitExpectedAsync<LoginStartPacket>(started, cancellationToken).ConfigureAwait(false);
        _phase = ConnectionPhase.Login;
        SendSetup(new LoginRequestPacket(username));
        await WaitExpectedAsync<LoginSuccessPacket>(started, cancellationToken).ConfigureAwait(false);
        _phase = ConnectionPhase.Configuration;
        var ping = await WaitExpectedAsync<PingPacket>(started, cancellationToken).ConfigureAwait(false);
        SendSetup(new PongPacket(ping.Id));
        SendSetup(new ClientModsPacket(mods));
        return await WaitExpectedAsync<ContentManifestPacket>(started, cancellationToken).ConfigureAwait(false);
    }

    private async Task<T> WaitExpectedAsync<T>(long started, CancellationToken cancellationToken)
        where T : ClientboundPacket
    {
        var remaining = NetworkLimits.HandshakeTimeout - Stopwatch.GetElapsedTime(started);
        if (remaining <= TimeSpan.Zero)
            throw new ConnectionClosedException("Connection setup timed out.");
        await connection.WaitForFrameAsync(remaining, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        TryReceive(out var packet);
        if (Stopwatch.GetElapsedTime(started) >= NetworkLimits.HandshakeTimeout)
            throw new ConnectionClosedException("Connection setup timed out.");
        if (packet is DisconnectPacket disconnected)
            throw new ConnectionClosedException(disconnected.Reason);
        return packet as T ?? throw new ConnectionClosedException("Unexpected message during connection setup.");
    }

    private void SendSetup(ServerboundPacket packet)
    {
        if (TrySend(packet))
            return;
        while (TryReceive(out var pending))
        {
            if (pending is DisconnectPacket disconnected)
                throw new ConnectionClosedException(disconnected.Reason);
        }

        throw new ConnectionClosedException(connection.CloseReason);
    }

    private static void ValidateRequiredPlayPackets()
    {
        var serverbound = BuiltinIdTables.ServerboundPacket;
        var clientbound = BuiltinIdTables.ClientboundPacket;
        if (!serverbound.TryGetId(BuiltinPackets.PlayerInput, out _) ||
            !serverbound.TryGetId(BuiltinPackets.TeleportConfirm, out _) ||
            !serverbound.TryGetId(BuiltinPackets.Pong, out _) ||
            !clientbound.TryGetId(BuiltinPackets.Ping, out _) ||
            !clientbound.TryGetId(BuiltinPackets.PlayerListAdd, out _) ||
            !clientbound.TryGetId(BuiltinPackets.PlayerListRemove, out _) ||
            !clientbound.TryGetId(BuiltinPackets.PlayerListPing, out _) ||
            !clientbound.TryGetId(BuiltinPackets.WorldTime, out _))
            throw new InvalidDataException("The server mapping omits a required Play packet.");
    }
}