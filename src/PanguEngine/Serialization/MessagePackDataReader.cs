using System.Buffers;
using System.Text;
using MessagePack;

namespace PanguEngine.Serialization;

/// <summary>Reads values from a single MessagePack document.</summary>
/// <param name="input">The binary input containing one complete MessagePack value.</param>
public ref struct MessagePackDataReader(ReadOnlyMemory<byte> input) : IDataReader
{
    private MessagePackReader _reader = new(input);
    private bool _checkedRootEnd;

    public int ContainerDepth { get; private set; }

    public DataValueKind PeekValueKind() => _reader.NextMessagePackType switch
    {
        MessagePackType.Nil => DataValueKind.Null,
        MessagePackType.Boolean => DataValueKind.Boolean,
        MessagePackType.Integer => GetIntegerKind(_reader.NextCode),
        MessagePackType.Float => _reader.NextCode == MessagePackCode.Float32 ? DataValueKind.Single : DataValueKind.Double,
        MessagePackType.String => DataValueKind.String,
        MessagePackType.Binary => DataValueKind.Bytes,
        MessagePackType.Array => DataValueKind.Array,
        MessagePackType.Map => DataValueKind.Map,
        _ => throw new DataFormatException("Expected a supported MessagePack value.")
    };

    public ReadOnlyMemory<byte> ReadNumberLiteral() => throw new DataFormatException("Expected a number literal.");

    public bool TryReadDataValue(out DataValue value)
    {
        value = default;
        return false;
    }

    public bool ReadBoolean() => _reader.ReadBoolean();

    public int ReadInt32() => _reader.ReadInt32();

    public long ReadInt64() => _reader.ReadInt64();

    public ulong ReadUInt64() => _reader.ReadUInt64();

    public float ReadSingle()
    {
        if (_reader.NextCode != MessagePackCode.Float32)
            throw new DataFormatException("Expected a MessagePack single-precision value.");

        return _reader.ReadSingle();
    }

    public double ReadDouble()
    {
        if (_reader.NextMessagePackType != MessagePackType.Float)
            throw new DataFormatException("Expected a MessagePack floating-point value.");

        return _reader.ReadDouble();
    }

    public string ReadString()
    {
        var bytes = _reader.ReadStringSequence() ?? throw new DataFormatException("Expected a MessagePack string.");
        return Encoding.UTF8.GetString(bytes.FirstSpan);
    }

    public byte[] ReadBytes()
    {
        if (_reader.NextMessagePackType != MessagePackType.Binary)
            throw new DataFormatException("Expected a MessagePack binary value.");

        return _reader.ReadBytes()!.Value.ToArray();
    }

    public bool TryReadNull() => _reader.TryReadNil();

    public int? BeginArray()
    {
        EnterContainer();
        return _reader.ReadArrayHeader();
    }

    public bool HasArrayElement(int? count, int index) => index < count.GetValueOrDefault();

    public void EndArray() => ContainerDepth--;

    public int? BeginMap()
    {
        EnterContainer();
        return _reader.ReadMapHeader();
    }

    public bool HasMapEntry(int? count, int index) => index < count.GetValueOrDefault();

    public string ReadKey() => ReadString();

    public void EndMap() => ContainerDepth--;

    public void EnsureEnd()
    {
        if (!_checkedRootEnd && !_reader.End)
            throw new DataFormatException("Unexpected data after the root value.");

        _checkedRootEnd = true;
    }

    private static DataValueKind GetIntegerKind(byte code) =>
        code is >= MessagePackCode.MinNegativeFixInt or MessagePackCode.Int8 or MessagePackCode.Int16 or MessagePackCode.Int32 or MessagePackCode.Int64
            ? DataValueKind.SignedInteger
            : DataValueKind.UnsignedInteger;

    private void EnterContainer()
    {
        if (++ContainerDepth > SerializationDefaults.MaxContainerDepth)
            throw new DataFormatException($"The maximum container depth is {SerializationDefaults.MaxContainerDepth}.");
    }
}
