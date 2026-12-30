using System.Net;
using System.Net.Sockets;
using System.Text;
using PanguEngine.Network;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.Network.Packets.Serverbound;

namespace PanguEngine.Tests.Network;

public sealed class TcpFramingTests
{
    [Theory]
    [InlineData(122, "7F020101617A")]
    [InlineData(123, "8001020101617B")]
    [InlineData(16377, "FF7F02010161F97F")]
    [InlineData(16378, "80800102010161FA7F")]
    public void EncodesShortestLengthBeforeTheCompleteBody(int size, string header)
    {
        var text = new string('x', size);
        var frame = TcpFraming.Encode(ConnectionPhase.Configuration, new ClientModsPacket([new("a", text)]));
        var expected = Convert.FromHexString(header);
        Assert.Equal(expected, frame.Data[..expected.Length].ToArray());
        Assert.Equal(text, Encoding.UTF8.GetString(frame.Data.Span[expected.Length..]));
    }

    [Fact]
    public async Task WritesTheEncodedFrameInOneOperationWithoutCopying()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            using var client = new TcpClient();
            var accept = listener.AcceptTcpClientAsync(deadline.Token);
            await client.ConnectAsync((IPEndPoint)listener.LocalEndpoint, deadline.Token);
            using var server = await accept;
            using var output = new RecordingNetworkStream(client.Client);
            var frame = TcpFraming.Encode(ConnectionPhase.Handshake, new LoginStartPacket());

            await TcpFraming.WriteAsync(output, frame, deadline.Token);

            var written = Assert.Single(output.Writes);
            Assert.Equal(new byte[] { 1, 2 }, written.ToArray());
            Assert.True(frame.Data.Span.Overlaps(written.Span));
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task ReadsSplitPrefixAndBodyAcrossConsecutiveFrames()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            using var client = new TcpClient();
            var accept = listener.AcceptTcpClientAsync(deadline.Token);
            await client.ConnectAsync((IPEndPoint)listener.LocalEndpoint, deadline.Token);
            using var server = await accept;
            var output = client.GetStream();
            await output.WriteAsync(new byte[] { 0x82 }, deadline.Token);
            await output.WriteAsync(new byte[] { 0x01 }, deadline.Token);
            var payload = Enumerable.Range(0, 130).Select(i => (byte)i).ToArray();
            await output.WriteAsync(payload, deadline.Token);
            await output.WriteAsync(new byte[] { 0x81, 0x80, 0x80, 0x80, 0, 6, 2, 7, 8 }, deadline.Token);

            var prefix = new byte[NetworkLimits.MaxPrefixBytes];
            using var input = new ShortReadNetworkStream(server.Client);
            var first = await TcpFraming.ReadAsync(input, prefix, deadline.Token);
            var second = await TcpFraming.ReadAsync(input, prefix, deadline.Token);
            var third = await TcpFraming.ReadAsync(input, prefix, deadline.Token);
            Assert.Equal(payload, first!.Value.Body.ToArray());
            Assert.Equal(new byte[] { 6 }, second!.Value.Body.ToArray());
            Assert.Equal(new byte[] { 7, 8 }, third!.Value.Body.ToArray());
        }
        finally
        {
            listener.Stop();
        }
    }

    [Theory]
    [InlineData(new byte[] { 0 })]
    [InlineData(new byte[] { 0x80, 0x80, 0x80, 0x80, 0x10 })]
    [InlineData(new byte[] { 0x81, 0x80, 0x40 })]
    public async Task RejectsInvalidFrameLengthBeforeReadingBody(byte[] prefix)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            using var client = new TcpClient();
            var accept = listener.AcceptTcpClientAsync(deadline.Token);
            await client.ConnectAsync((IPEndPoint)listener.LocalEndpoint, deadline.Token);
            using var server = await accept;
            await client.GetStream().WriteAsync(prefix, deadline.Token);
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                TcpFraming.ReadAsync(server.GetStream(), new byte[NetworkLimits.MaxPrefixBytes], deadline.Token));
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public void QueueEnforcesCountAndByteBudgetsUntilConsumption()
    {
        var shortFrame = TcpFraming.Encode(ConnectionPhase.Handshake, new LoginStartPacket());
        var full = TcpFraming.Encode(ConnectionPhase.Configuration,
            new ClientModsPacket([new("a", new string('x', NetworkLimits.MaxFrameBytes - 7))]));
        var queue = new FrameQueue();
        Assert.True(queue.TryEnqueue(full));
        for (var i = 1; i < NetworkLimits.MaxQueuedFrames; i++)
            Assert.True(queue.TryEnqueue(shortFrame));
        Assert.False(queue.TryEnqueue(shortFrame));
        Assert.True(queue.TryPeek(out var first));
        Assert.Equal(full, first);
        Assert.False(queue.TryEnqueue(shortFrame));
        queue.Dequeue();
        Assert.True(queue.TryEnqueue(shortFrame));

        var bytes = new FrameQueue();
        for (var i = 0; i < 8; i++)
            Assert.True(bytes.TryEnqueue(full));
        Assert.False(bytes.TryEnqueue(shortFrame));
        bytes.Dequeue();
        Assert.True(bytes.TryEnqueue(full));
        Assert.False(bytes.TryEnqueue(shortFrame));
    }

    [Theory]
    [InlineData(new byte[] { 0x80 })]
    [InlineData(new byte[] { 3, 1 })]
    public async Task RejectsConnectionEndingInsidePrefixOrPayload(byte[] partialFrame)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            using var client = new TcpClient();
            var accept = listener.AcceptTcpClientAsync(deadline.Token);
            await client.ConnectAsync((IPEndPoint)listener.LocalEndpoint, deadline.Token);
            using var server = await accept;
            await client.GetStream().WriteAsync(partialFrame, deadline.Token);
            client.Client.Shutdown(SocketShutdown.Send);
            await Assert.ThrowsAsync<EndOfStreamException>(() =>
                TcpFraming.ReadAsync(server.GetStream(), new byte[NetworkLimits.MaxPrefixBytes], deadline.Token));
        }
        finally
        {
            listener.Stop();
        }
    }

    private sealed class RecordingNetworkStream(Socket socket) : NetworkStream(socket, ownsSocket: false)
    {
        internal List<ReadOnlyMemory<byte>> Writes { get; } = [];

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Writes.Add(buffer);
            return base.WriteAsync(buffer, cancellationToken);
        }
    }

    private sealed class ShortReadNetworkStream(Socket socket) : NetworkStream(socket, ownsSocket: false)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer[..Math.Min(buffer.Length, 32)], cancellationToken);
    }
}