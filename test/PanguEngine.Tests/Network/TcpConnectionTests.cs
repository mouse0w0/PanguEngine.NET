using System.Net;
using System.Net.Sockets;
using PanguEngine.Network;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.Network.Packets.Serverbound;
using PanguEngine.Registries;

namespace PanguEngine.Tests.Network;

public sealed class TcpConnectionTests
{
    internal static async Task<TcpClientConnection> ConnectToPlayAsync(IPEndPoint endpoint, string username,
        RegistryManager registries, IReadOnlyList<ModVersionEntry> mods)
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var connection = await TcpClientConnection.ConnectAsync(endpoint.Address.ToString(), endpoint.Port, stop.Token);
        try
        {
            await connection.SetupAsync(username, registries, mods, stop.Token);
            return connection;
        }
        catch
        {
            await connection.CloseAsync();
            throw;
        }
    }

    [Fact]
    public async Task ExternalCancellationIsNotReportedAsAConnectionFailure()
    {
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            TcpClientConnection.ConnectAsync("localhost", 20202, stop.Token));
    }

    [Fact]
    public async Task ClosedHandshakePreservesAnAlreadyQueuedDisconnectReason()
    {
        var timeout = TimeSpan.FromSeconds(5);
        using var stop = new CancellationTokenSource(timeout);
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            using var socket = new TcpClient();
            await socket.ConnectAsync((IPEndPoint)listener.LocalEndpoint, stop.Token);
            using var accepted = await listener.AcceptTcpClientAsync(stop.Token);
            var server = new TcpConnection(accepted);
            var client = new TcpClientConnection(new TcpConnection(socket));
            try
            {
                new TcpServerConnection(server).Disconnect("The server rejected the handshake.");
                Assert.True(SpinWait.SpinUntil(() => client.IsClosed, timeout));
                var error = await Assert.ThrowsAsync<ConnectionClosedException>(() =>
                    client.SetupAsync("Alice", TestRegistryBootstrap.Manager, [], stop.Token));
                Assert.Equal("The server rejected the handshake.", error.Message);
            }
            finally
            {
                await client.CloseAsync();
                await server.DestroyAsync();
            }
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task TcpClientReturnsQueuedPacketsBeforeReportingClosure()
    {
        var timeout = TimeSpan.FromSeconds(5);
        using var stop = new CancellationTokenSource(timeout);
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync((IPEndPoint)listener.LocalEndpoint, stop.Token);
            using var accepted = await listener.AcceptTcpClientAsync(stop.Token);
            var connection = new TcpConnection(accepted);
            IClientConnection receiver = new TcpClientConnection(new TcpConnection(client));
            try
            {
                Assert.False(receiver.TryReceive(out _));
                var endpoint = new TcpServerConnection(connection);
                Assert.True(endpoint.TrySend(new LoginStartPacket()));
                endpoint.Disconnect("The test server closed.");

                Assert.True(SpinWait.SpinUntil(() => receiver.IsClosed, timeout));
                Assert.IsType<LoginStartPacket>(receiver.WaitForPacket(timeout));
                var notice = Assert.IsType<DisconnectPacket>(receiver.WaitForPacket(timeout));
                Assert.Equal("The test server closed.", notice.Reason);
                Assert.Throws<ConnectionClosedException>(() => receiver.WaitForPacket(timeout));
                Assert.Throws<ConnectionClosedException>(() => receiver.TryReceive(out _));
            }
            finally
            {
                receiver.Close();
                connection.Destroy();
            }
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task StatisticsCountCompleteFramesWithTheirActualPrefixes()
    {
        var timeout = TimeSpan.FromSeconds(5);
        using var stop = new CancellationTokenSource(timeout);
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var endpoint = (IPEndPoint)listener.LocalEndpoint;
            var client = await TcpClientConnection.ConnectAsync(endpoint.Address.ToString(), endpoint.Port, stop.Token);
            try
            {
                using var server = await listener.AcceptTcpClientAsync(stop.Token);
                var stream = server.GetStream();
                Assert.True(client.TrySend(new ClientHelloPacket(128)));
                await stream.ReadExactlyAsync(new byte[4], stop.Token);
                await stream.WriteAsync(new byte[]
                {
                    0x81, 0x80, 0x80, 0, 2,
                    1, 2,
                    3, 1
                }, stop.Token);
                server.Client.Shutdown(SocketShutdown.Send);
                Assert.True(SpinWait.SpinUntil(() => client.IsClosed && client.Statistics.SentPackets > 0, timeout));

                var expected = new ConnectionStatistics(1, 4, 2, 7);
                Assert.Equal(expected, client.Statistics);
                Assert.IsType<LoginStartPacket>(client.WaitForPacket(timeout));
                Assert.Equal(expected, client.Statistics);
            }
            finally
            {
                await client.CloseAsync();
            }
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task AsyncWaitTracksQueuedFramesAndWakesOnClose()
    {
        var timeout = TimeSpan.FromSeconds(5);
        using var stop = new CancellationTokenSource(timeout);
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync((IPEndPoint)listener.LocalEndpoint, stop.Token);
            using var accepted = await listener.AcceptTcpClientAsync(stop.Token);
            var connection = new TcpConnection(accepted);
            try
            {
                var waiting = connection.WaitForFrameAsync(timeout);
                Assert.False(waiting.IsCompleted);
                await client.GetStream().WriteAsync(new byte[] { 1, 0 }, stop.Token);
                await waiting.WaitAsync(timeout);
                Assert.True(connection.TryPeek(out var frame));
                Assert.Equal(new byte[] { 0 }, frame.ToArray());
                connection.Consume();

                waiting = connection.WaitForFrameAsync(timeout);
                Assert.False(waiting.IsCompleted);
                await client.GetStream().WriteAsync(new byte[] { 1, 2 }, stop.Token);
                await waiting.WaitAsync(timeout);
                connection.Consume();

                await Assert.ThrowsAsync<ConnectionClosedException>(() =>
                    connection.WaitForFrameAsync(TimeSpan.FromMilliseconds(20)));
                waiting = connection.WaitForFrameAsync(timeout);
                Assert.False(waiting.IsCompleted);
                connection.Close("Test complete.");
                await Assert.ThrowsAsync<ConnectionClosedException>(() => waiting.WaitAsync(timeout));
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
}