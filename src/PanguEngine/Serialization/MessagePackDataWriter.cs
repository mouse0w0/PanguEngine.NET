using System.Buffers;
using MessagePack;
using SerializerFoundation;
using SerializerFoundation.CodeAnalysis;

namespace PanguEngine.Serialization;

/// <summary>Writes codec values to a MessagePack buffer. Call <see cref="Flush"/> after writing.</summary>
/// <param name="output">The destination for the encoded bytes.</param>
/// <remarks>
/// If encoding fails, the destination may contain a partial value. Reset or discard it before writing another value.
/// </remarks>
[NonCopyable]
public ref struct MessagePackDataWriter(IBufferWriter<byte> output) : IDataWriter
{
    private BufferWriterWriteBuffer _writer = new(output);
    private int _depth;

    public void WriteBoolean(bool value) => _writer.WriteBoolean(value);

    public void WriteInt32(int value) => _writer.WriteInt32(value);

    public void WriteInt64(long value) => _writer.WriteInt64(value);

    public void WriteUInt64(ulong value) => _writer.WriteUInt64(value);

    public void WriteSingle(float value) => _writer.WriteSingle(value);

    public void WriteDouble(double value) => _writer.WriteDouble(value);

    public void WriteString(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        _writer.WriteString(value);
    }

    public void WriteBytes(scoped ReadOnlySpan<byte> value) => _writer.WriteBinary(value);

    public void WriteNull() => _writer.WriteNil();

    public void BeginArray(int count)
    {
        EnterContainer();
        _writer.WriteArrayHeader(count);
    }

    public void EndArray() => _depth--;

    public void BeginMap(int count)
    {
        EnterContainer();
        _writer.WriteMapHeader(count);
    }

    public void WriteKey(string key) => WriteString(key);

    public void EndMap() => _depth--;

    /// <summary>Commits pending bytes to the destination buffer.</summary>
    public void Flush() => _writer.Flush();

    private void EnterContainer()
    {
        if (++_depth > SerializationDefaults.MaxContainerDepth)
            throw new InvalidOperationException($"The maximum container depth is {SerializationDefaults.MaxContainerDepth}.");
    }
}
