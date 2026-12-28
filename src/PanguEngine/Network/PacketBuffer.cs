using System.Buffers;

namespace PanguEngine.Network;

internal sealed class PacketBuffer(int initialCapacity = 256, int prefixLength = 0) : IBufferWriter<byte>
{
    private byte[] _buffer = new byte[prefixLength + Math.Min(initialCapacity, NetworkLimits.MaxFrameBytes)];
    private int _written;

    internal ReadOnlyMemory<byte> WrittenMemory => _buffer.AsMemory(prefixLength, _written);

    /// <summary>Includes the last requested bytes of the reserved prefix after the body has been written.</summary>
    internal Memory<byte> WithPrefix(int length) => _buffer.AsMemory(prefixLength - length, length + _written);

    public void Advance(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        if (count > _buffer.Length - prefixLength - _written)
            throw new InvalidOperationException("Cannot advance past the end of the packet buffer.");
        _written += count;
    }

    public Memory<byte> GetMemory(int sizeHint = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sizeHint);
        sizeHint = Math.Max(1, sizeHint);
        if (sizeHint > NetworkLimits.MaxFrameBytes - _written)
            throw new FrameTooLargeException();

        var capacity = _buffer.Length - prefixLength;
        if (sizeHint > capacity - _written)
        {
            var next = Math.Min(NetworkLimits.MaxFrameBytes, capacity + Math.Max(capacity, sizeHint));
            Array.Resize(ref _buffer, prefixLength + next);
        }

        return _buffer.AsMemory(prefixLength + _written);
    }

    public Span<byte> GetSpan(int sizeHint = 0) => GetMemory(sizeHint).Span;
}

internal sealed class FrameTooLargeException() : Exception("Encoded message exceeds the 1 MiB frame limit.");