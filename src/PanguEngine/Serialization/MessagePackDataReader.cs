using MessagePack;
using SerializerFoundation;
using SerializerFoundation.CodeAnalysis;

namespace PanguEngine.Serialization;

/// <summary>Reads values from a single MessagePack document.</summary>
/// <param name="input">The binary input containing one complete MessagePack value.</param>
/// <remarks>
/// Direct reads can throw low-level input exceptions. Use <see cref="MessagePackDataSerializer"/>
/// to report decoding errors as <see cref="DataFormatException"/> with a path.
/// </remarks>
[NonCopyable]
public ref struct MessagePackDataReader(ReadOnlyMemory<byte> input) : IDataReader
{
    private ReadOnlySpanReadBuffer _reader = new(input.Span);
    private DeserializeState _collectionState = new(maxDepth: 0, messageLength: input.Length);
    private bool _checkedRootEnd;

    public int ContainerDepth { get; private set; }

    public DataValueKind PeekValueKind()
    {
        var code = PeekCode();
        return MessagePackCode.ToMessagePackType(code) switch
        {
            MessagePackType.Nil => DataValueKind.Null,
            MessagePackType.Boolean => DataValueKind.Boolean,
            MessagePackType.Integer => GetIntegerKind(code),
            MessagePackType.Float => code == MessagePackCode.Float32 ? DataValueKind.Single : DataValueKind.Double,
            MessagePackType.String => DataValueKind.String,
            MessagePackType.Binary => DataValueKind.Bytes,
            MessagePackType.Array => DataValueKind.Array,
            MessagePackType.Map => DataValueKind.Map,
            _ => throw new DataFormatException("Expected a supported MessagePack value.")
        };
    }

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
        if (PeekCode() != MessagePackCode.Float32)
            throw new DataFormatException("Expected a MessagePack single-precision value.");

        return _reader.ReadSingle();
    }

    public double ReadDouble()
    {
        if (MessagePackCode.ToMessagePackType(PeekCode()) != MessagePackType.Float)
            throw new DataFormatException("Expected a MessagePack floating-point value.");

        return _reader.ReadDouble();
    }

    public string ReadString() => _reader.ReadString() ?? throw new DataFormatException("Expected a MessagePack string.");

    public byte[] ReadBytes()
    {
        if (MessagePackCode.ToMessagePackType(PeekCode()) != MessagePackType.Binary)
            throw new DataFormatException("Expected a MessagePack binary value.");

        return _reader.ReadBinary();
    }

    public bool TryReadNull()
    {
        if (PeekCode() != MessagePackCode.Nil)
            return false;

        _reader.Advance(1);
        return true;
    }

    public int? BeginArray()
    {
        EnterContainer();
        return _reader.ReadArrayHeader(ref _collectionState);
    }

    public bool HasArrayElement(int? count, int index) => index < count.GetValueOrDefault();

    public void EndArray() => ContainerDepth--;

    public int? BeginMap()
    {
        EnterContainer();
        return _reader.ReadMapHeader(ref _collectionState);
    }

    public bool HasMapEntry(int? count, int index) => index < count.GetValueOrDefault();

    public string ReadKey() => ReadString();

    public void EndMap() => ContainerDepth--;

    public void EnsureEnd()
    {
        if (!_checkedRootEnd && _reader.BytesRemaining != 0)
            throw new DataFormatException("Unexpected data after the root value.");

        _checkedRootEnd = true;
    }

    private byte PeekCode() => _reader.TryPeek(out var code) ? code : throw new EndOfStreamException();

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
