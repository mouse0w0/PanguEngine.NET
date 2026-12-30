using PanguEngine.Network;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.Network.Packets.Serverbound;
using PanguEngine.World.Blocks;
using PanguEngine.World.Chunking;

namespace PanguEngine.Tests.Network;

public sealed class InMemoryConnectionTests
{
    [Fact]
    public void StatisticsCountAcceptedPacketsBeforeConsumptionAndIncludeDisconnect()
    {
        var connection = new InMemoryConnection();
        IServerConnection server = connection;
        var request = new PlayerInputPacket(new PlayerMove());
        var reply = new ClientboundHeartbeatPacket();
        Assert.True(connection.TrySend(request));
        Assert.True(server.TrySend(reply));
        server.Disconnect("Done.");

        var expected = new ConnectionStatistics(1, null, 2, null);
        Assert.Equal(expected, connection.Statistics);
        Assert.True(server.TryReceive(out var received));
        Assert.Same(request, received);
        Assert.Same(reply, connection.WaitForPacket());
        Assert.IsType<DisconnectPacket>(connection.WaitForPacket());
        Assert.False(connection.TrySend(request));
        Assert.False(server.TrySend(reply));
        Assert.Equal(expected, connection.Statistics);
    }

    [Fact]
    public async Task AsyncWaitWakesForPacketsAndCancellationDoesNotConsumeMessages()
    {
        var connection = new InMemoryConnection();
        var waiting = connection.WaitForPacketAsync().AsTask();
        Assert.False(waiting.IsCompleted);
        var heartbeat = new ClientboundHeartbeatPacket();
        connection.Publish(heartbeat);
        Assert.Same(heartbeat, await waiting.WaitAsync(TimeSpan.FromSeconds(5)));

        using var stop = new CancellationTokenSource();
        waiting = connection.WaitForPacketAsync(cancellationToken: stop.Token).AsTask();
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        var disconnected = new DisconnectPacket("The server stopped.");
        connection.Publish(disconnected);
        connection.Complete();
        Assert.Same(disconnected, await connection.WaitForPacketAsync());
        await Assert.ThrowsAsync<ConnectionClosedException>(() => connection.WaitForPacketAsync().AsTask());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AsyncWaitWakesOnClosureAndPreservesServerFault(bool faulted)
    {
        var connection = new InMemoryConnection();
        var waiting = connection.WaitForPacketAsync().AsTask();
        var error = new InvalidOperationException("server failed");
        if (faulted)
            connection.Complete(error);
        else
            connection.Close();
        if (faulted)
            Assert.Same(error, await Assert.ThrowsAsync<InvalidOperationException>(() => waiting));
        else
            await Assert.ThrowsAsync<ConnectionClosedException>(() => waiting);
    }

    [Fact]
    public void CapturedChunkRemainsStableWhenWorldChanges()
    {
        var chunk = new Chunk(default);
        var position = new BlockPos(1, 2, 3);
        chunk.SetBlock(position, BuiltinBlocks.Stone.DefaultState);
        var snapshot = ChunkDataPacket.Capture(chunk);

        chunk.SetBlock(position, BuiltinBlocks.Air.DefaultState);

        var index = position.X | (position.Z << Chunk.BitsX) | (position.Y << (Chunk.BitsX + Chunk.BitsZ));
        Assert.Same(BuiltinBlocks.Stone.DefaultState, snapshot.GetBlock(index));
    }

    [Fact]
    public void CompletionFaultWinsOverAlreadyQueuedMessages()
    {
        var connection = new InMemoryConnection();
        var error = new InvalidOperationException("server failed");
        connection.Publish(new WorldUpdatePacket(1, [], [], [], []));
        connection.Complete(error);
        connection.Close();

        Assert.Same(error, Assert.Throws<InvalidOperationException>(() => connection.WaitForPacket()));
        Assert.Same(error, Assert.Throws<InvalidOperationException>(() => connection.TryReceive(out _)));
        Assert.Same(error, Assert.Throws<InvalidOperationException>(connection.ThrowIfFaulted));
        Assert.Same(error, Assert.Throws<InvalidOperationException>(() =>
            connection.TrySend(new PlayerInputPacket(new PlayerMove()))));
    }
}