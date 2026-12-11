namespace PanguEngine.Serialization;

/// <summary>Defines how to encode and decode one value independently of its format.</summary>
public abstract class Codec<T>
{
    /// <summary>Writes one complete value.</summary>
    public abstract void Encode<TWriter>(ref TWriter writer, T value)
        where TWriter : IDataWriter, allows ref struct;

    /// <summary>Reads one complete value.</summary>
    public abstract T Decode<TReader>(ref TReader reader)
        where TReader : IDataReader, allows ref struct;
}

/// <summary>Reads the logical values available in both serialization formats.</summary>
public interface IDataReader
{
    /// <summary>The number of containers entered at the current reading position.</summary>
    int ContainerDepth { get; }
    /// <summary>Inspects the kind of the next value without consuming it.</summary>
    DataValueKind PeekValueKind();
    /// <summary>Consumes the original UTF-8 number literal as stable read-only memory.</summary>
    ReadOnlyMemory<byte> ReadNumberLiteral();
    /// <summary>Consumes an existing data value if the input already holds one; otherwise leaves the position unchanged.</summary>
    bool TryReadDataValue(out DataValue value);
    /// <summary>Reads a Boolean.</summary>
    bool ReadBoolean();
    /// <summary>Reads a signed 32-bit integer.</summary>
    int ReadInt32();
    /// <summary>Reads a signed 64-bit integer.</summary>
    long ReadInt64();
    /// <summary>Reads an unsigned 64-bit integer.</summary>
    ulong ReadUInt64();
    /// <summary>Reads a single-precision floating-point value.</summary>
    float ReadSingle();
    /// <summary>Reads a floating-point value.</summary>
    double ReadDouble();
    /// <summary>Reads a string value.</summary>
    string ReadString();
    /// <summary>Reads a binary value.</summary>
    byte[] ReadBytes();
    /// <summary>Consumes the next value if it is null and leaves other values unread.</summary>
    bool TryReadNull();

    /// <summary>Enters an array and returns its length if known before reading the elements.</summary>
    int? BeginArray();
    /// <summary>Checks for another element using the array length and number of elements already read.</summary>
    bool HasArrayElement(int? count, int index);
    /// <summary>Finishes reading an array after all its elements have been read.</summary>
    void EndArray();
    /// <summary>Enters a map and returns its size if known before reading the entries.</summary>
    int? BeginMap();
    /// <summary>Checks for another entry using the map size and number of entries already read.</summary>
    bool HasMapEntry(int? count, int index);
    /// <summary>Reads the string key of the next map entry.</summary>
    string ReadKey();
    /// <summary>Finishes reading a map after all its entries have been read.</summary>
    void EndMap();
    /// <summary>Checks that the complete input has been consumed.</summary>
    void EnsureEnd();
}

/// <summary>Writes the logical values available in both serialization formats.</summary>
public interface IDataWriter
{
    /// <summary>Writes a Boolean.</summary>
    void WriteBoolean(bool value);
    /// <summary>Writes a signed 32-bit integer.</summary>
    void WriteInt32(int value);
    /// <summary>Writes a signed 64-bit integer.</summary>
    void WriteInt64(long value);
    /// <summary>Writes an unsigned 64-bit integer.</summary>
    void WriteUInt64(ulong value);
    /// <summary>Writes a single-precision floating-point value.</summary>
    void WriteSingle(float value);
    /// <summary>Writes a floating-point value.</summary>
    void WriteDouble(double value);
    /// <summary>Writes a string value.</summary>
    void WriteString(string value);
    /// <summary>Writes a binary value.</summary>
    void WriteBytes(scoped ReadOnlySpan<byte> value);
    /// <summary>Writes a null value.</summary>
    void WriteNull();

    /// <summary>Begins an array with the specified number of elements.</summary>
    void BeginArray(int count);
    /// <summary>Finishes writing an array.</summary>
    void EndArray();
    /// <summary>Begins a map with the specified number of entries.</summary>
    void BeginMap(int count);
    /// <summary>Writes the string key of the next map entry.</summary>
    void WriteKey(string key);
    /// <summary>Finishes writing a map.</summary>
    void EndMap();
}

internal static class SerializationDefaults
{
    internal const int MaxContainerDepth = 64;
}
