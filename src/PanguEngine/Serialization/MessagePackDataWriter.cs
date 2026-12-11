using System.Buffers;
using MessagePack;

namespace PanguEngine.Serialization;

/// <summary>Writes codec values to a MessagePack buffer. Call <see cref="Flush"/> after writing.</summary>
/// <param name="output">The destination for the encoded bytes.</param>
public ref struct MessagePackDataWriter(IBufferWriter<byte> output) : IDataWriter
{
    private MessagePackWriter _writer = new(output);
    private int _depth;

    public void WriteBoolean(bool value) => _writer.Write(value);

    public void WriteInt32(int value) => _writer.Write(value);

    public void WriteInt64(long value) => _writer.Write(value);

    public void WriteUInt64(ulong value) => _writer.Write(value);

    public void WriteSingle(float value) => _writer.Write(value);

    public void WriteDouble(double value) => _writer.Write(value);

    public void WriteString(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        _writer.Write(value);
    }

    public void WriteBytes(scoped ReadOnlySpan<byte> value) => _writer.Write(value);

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
