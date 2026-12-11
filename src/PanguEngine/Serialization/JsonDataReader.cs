using System.Text.Json;

namespace PanguEngine.Serialization;

/// <summary>Reads values from a single UTF-8 JSON document.</summary>
public ref struct JsonDataReader : IDataReader
{
    private readonly ReadOnlyMemory<byte> _input;
    private Utf8JsonReader _reader;
    private bool _hasToken;
    private bool _checkedRootEnd;

    /// <summary>Creates a reader for UTF-8 input containing one complete JSON value.</summary>
    public JsonDataReader(ReadOnlyMemory<byte> input)
    {
        _input = input;
        _reader = new Utf8JsonReader(input.Span, new JsonReaderOptions { MaxDepth = SerializationDefaults.MaxContainerDepth });
    }

    public int ContainerDepth { get; private set; }

    public DataValueKind PeekValueKind() => Peek() switch
    {
        JsonTokenType.Null => DataValueKind.Null,
        JsonTokenType.True or JsonTokenType.False => DataValueKind.Boolean,
        JsonTokenType.Number => DataValueKind.NumberLiteral,
        JsonTokenType.String => DataValueKind.Base64Candidate,
        JsonTokenType.StartArray => DataValueKind.Array,
        JsonTokenType.StartObject => DataValueKind.Map,
        _ => throw new DataFormatException("Expected a JSON value.")
    };

    public ReadOnlyMemory<byte> ReadNumberLiteral()
    {
        Require(JsonTokenType.Number);
        var number = _input.Slice((int)_reader.TokenStartIndex, _reader.ValueSpan.Length);
        _hasToken = false;
        return number;
    }

    public bool TryReadDataValue(out DataValue value)
    {
        value = default;
        return false;
    }

    public bool ReadBoolean()
    {
        var token = Peek();
        if (token is not (JsonTokenType.True or JsonTokenType.False))
            throw new DataFormatException($"Expected a Boolean but found {token}.");

        _hasToken = false;
        return token == JsonTokenType.True;
    }

    public int ReadInt32()
    {
        Require(JsonTokenType.Number);
        var value = _reader.GetInt32();
        _hasToken = false;
        return value;
    }

    public long ReadInt64()
    {
        Require(JsonTokenType.Number);
        var value = _reader.GetInt64();
        _hasToken = false;
        return value;
    }

    public ulong ReadUInt64()
    {
        Require(JsonTokenType.Number);
        var value = _reader.GetUInt64();
        _hasToken = false;
        return value;
    }

    public float ReadSingle()
    {
        Require(JsonTokenType.Number);
        var value = _reader.GetSingle();
        _hasToken = false;
        return value;
    }

    public double ReadDouble()
    {
        Require(JsonTokenType.Number);
        var value = _reader.GetDouble();
        _hasToken = false;
        return value;
    }

    public string ReadString() => ReadStringToken(JsonTokenType.String);

    public byte[] ReadBytes()
    {
        Require(JsonTokenType.String);
        try
        {
            var value = _reader.GetBytesFromBase64();
            _hasToken = false;
            return value;
        }
        catch (InvalidOperationException exception)
        {
            throw new DataFormatException("Invalid JSON string.", exception);
        }
    }

    public bool TryReadNull()
    {
        if (Peek() != JsonTokenType.Null)
            return false;

        _hasToken = false;
        return true;
    }

    public int? BeginArray()
    {
        Consume(JsonTokenType.StartArray);
        ContainerDepth++;
        return null;
    }

    public bool HasArrayElement(int? count, int index) => Peek() != JsonTokenType.EndArray;

    public void EndArray()
    {
        Consume(JsonTokenType.EndArray);
        ContainerDepth--;
    }

    public int? BeginMap()
    {
        Consume(JsonTokenType.StartObject);
        ContainerDepth++;
        return null;
    }

    public bool HasMapEntry(int? count, int index) => Peek() != JsonTokenType.EndObject;

    public string ReadKey() => ReadStringToken(JsonTokenType.PropertyName);

    public void EndMap()
    {
        Consume(JsonTokenType.EndObject);
        ContainerDepth--;
    }

    public void EnsureEnd()
    {
        try
        {
            if (!_checkedRootEnd && Peek() != JsonTokenType.None)
                throw new DataFormatException("Unexpected data after the root value.");

            _checkedRootEnd = true;
        }
        catch (JsonException exception)
        {
            throw new DataFormatException("Unexpected data after the root value.", exception);
        }
    }

    private string ReadStringToken(JsonTokenType token)
    {
        Require(token);
        try
        {
            var value = _reader.GetString()!;
            _hasToken = false;
            return value;
        }
        catch (InvalidOperationException exception)
        {
            throw new DataFormatException("Invalid JSON string.", exception);
        }
    }

    private void Consume(JsonTokenType token)
    {
        Require(token);
        _hasToken = false;
    }

    private void Require(JsonTokenType token)
    {
        var actual = Peek();
        if (actual != token)
            throw new DataFormatException($"Expected {token} but found {actual}.");
    }

    private JsonTokenType Peek()
    {
        if (!_hasToken)
            _hasToken = _reader.Read();

        return _hasToken ? _reader.TokenType : JsonTokenType.None;
    }
}
