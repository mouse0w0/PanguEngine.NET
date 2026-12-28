namespace PanguEngine.Network;

/// <summary>Holds the bytes to send or the received body. Only the body counts toward the queue budget.</summary>
internal readonly record struct TcpFrame(ReadOnlyMemory<byte> Data, int BodyLength)
{
    internal ReadOnlyMemory<byte> Body => Data[^BodyLength..];
}