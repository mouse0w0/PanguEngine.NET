using System.Buffers;

namespace PanguEngine.Network;

internal sealed class PacketBuffer(int initialCapacity = 256) : IBufferWriter<byte>
{
    private readonly ArrayBufferWriter<byte> _buffer = new(initialCapacity);

    internal ReadOnlyMemory<byte> WrittenMemory => _buffer.WrittenMemory;

    public void Advance(int count) => _buffer.Advance(count);

    public Memory<byte> GetMemory(int sizeHint = 0)
    {
        var remaining = NetworkLimits.MaxFrameBytes - _buffer.WrittenCount;
        if (Math.Max(1, sizeHint) > remaining)
            throw new FrameTooLargeException();
        var memory = _buffer.GetMemory(sizeHint);
        return memory[..Math.Min(memory.Length, remaining)];
    }

    public Span<byte> GetSpan(int sizeHint = 0) => GetMemory(sizeHint).Span;
}

internal sealed class FrameTooLargeException() : Exception("Encoded message exceeds the 1 MiB frame limit.");