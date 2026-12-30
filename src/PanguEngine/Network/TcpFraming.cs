using System.Net.Sockets;
using PanguEngine.Network.Packets;
using PanguEngine.Network.Serialization;

namespace PanguEngine.Network;

internal static class TcpFraming
{
    internal static TcpFrame Encode(ConnectionPhase phase, ServerboundPacket packet)
    {
        var buffer = new PacketBuffer(prefixLength: NetworkLimits.SendPrefixBytes);
        PacketCodec.Write(phase, packet, buffer);
        return Finish(buffer);
    }

    internal static TcpFrame Encode(ConnectionPhase phase, ClientboundPacket packet)
    {
        var buffer = new PacketBuffer(prefixLength: NetworkLimits.SendPrefixBytes);
        PacketCodec.Write(phase, packet, buffer);
        return Finish(buffer);
    }

    private static TcpFrame Finish(PacketBuffer buffer)
    {
        var length = buffer.WrittenMemory.Length;
        var width = Writer.VarUIntBytes((uint)length);
        var data = buffer.WithPrefix(width);
        Writer.WriteVarUInt(data.Span[..width], (uint)length);
        return new TcpFrame(data, length);
    }

    internal static async Task<(ReadOnlyMemory<byte> Body, int PrefixLength)?> ReadAsync(
        NetworkStream stream, byte[] prefix, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(NetworkLimits.FrameTimeout);
        if (await stream.ReadAsync(prefix.AsMemory(0, 1), deadline.Token).ConfigureAwait(false) == 0)
            return null;
        deadline.CancelAfter(NetworkLimits.FrameTimeout);
        var count = 1;
        while ((prefix[count - 1] & 0x80) != 0 && count < NetworkLimits.MaxPrefixBytes)
        {
            await stream.ReadExactlyAsync(prefix.AsMemory(count, 1), deadline.Token).ConfigureAwait(false);
            count++;
        }

        var length = ReadLength(prefix.AsSpan(0, count));
        var frame = new byte[length];
        await stream.ReadExactlyAsync(frame, deadline.Token).ConfigureAwait(false);
        return (frame, count);
    }

    internal static async Task WriteAsync(NetworkStream stream, TcpFrame frame, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(NetworkLimits.FrameTimeout);
        await stream.WriteAsync(frame.Data, deadline.Token).ConfigureAwait(false);
    }

    private static int ReadLength(ReadOnlySpan<byte> prefix)
    {
        var reader = new Reader(prefix);
        var length = reader.ReadCount(NetworkLimits.MaxFrameBytes);
        if (length == 0)
            throw new InvalidDataException("A frame must contain a message identifier.");
        return length;
    }
}