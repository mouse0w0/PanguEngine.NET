using System.Buffers.Text;
using System.Runtime.InteropServices;

namespace PanguEngine.Serialization;

/// <summary>Identifies the kind of value in a migration tree.</summary>
public enum DataValueKind
{
    /// <summary>A null value.</summary>
    Null,
    /// <summary>A Boolean value.</summary>
    Boolean,
    /// <summary>An integer read or stored as a signed 64-bit value.</summary>
    SignedInteger,
    /// <summary>A nonnegative integer.</summary>
    UnsignedInteger,
    /// <summary>A single-precision floating-point value.</summary>
    Single,
    /// <summary>A double-precision floating-point value.</summary>
    Double,
    /// <summary>A text value.</summary>
    String,
    /// <summary>A binary value.</summary>
    Bytes,
    /// <summary>An ordered list of values.</summary>
    Array,
    /// <summary>A string-keyed map of values.</summary>
    Map,
    /// <summary>A number stored as its original UTF-8 literal.</summary>
    NumberLiteral,
    /// <summary>A text value for which reading bytes attempts Base64 decoding.</summary>
    Base64Candidate
}

/// <summary>A value that can be inspected or replaced while migrating a persistence record.</summary>
public readonly struct DataValue
{
    private readonly ulong _bits;
    private readonly object? _reference;

    private DataValue(DataValueKind kind, ulong bits = 0, object? reference = null)
    {
        Kind = kind;
        _bits = bits;
        _reference = reference;
    }

    /// <summary>The kind of this value. The default value represents null.</summary>
    public DataValueKind Kind { get; }

    /// <summary>Creates a Boolean value.</summary>
    public DataValue(bool value) : this(DataValueKind.Boolean, value ? 1UL : 0UL)
    {
    }

    /// <summary>Creates an integer value from a signed number.</summary>
    public DataValue(long value) : this(value < 0 ? DataValueKind.SignedInteger : DataValueKind.UnsignedInteger,
        unchecked((ulong)value))
    {
    }

    /// <summary>Creates an integer value from an unsigned number.</summary>
    public DataValue(ulong value) : this(DataValueKind.UnsignedInteger, value)
    {
    }

    /// <summary>Creates a single-precision floating-point value.</summary>
    public DataValue(float value) : this(DataValueKind.Single, unchecked((uint)BitConverter.SingleToInt32Bits(value)))
    {
    }

    /// <summary>Creates a double-precision floating-point value.</summary>
    public DataValue(double value) : this(DataValueKind.Double, unchecked((ulong)BitConverter.DoubleToInt64Bits(value)))
    {
    }

    /// <summary>Creates a text value.</summary>
    public DataValue(string value) : this(DataValueKind.String, reference: value)
    {
    }

    /// <summary>Creates a binary value from the supplied bytes.</summary>
    public DataValue(byte[] value) : this(DataValueKind.Bytes, reference: value)
    {
    }

    /// <summary>Creates an array from the supplied mutable list.</summary>
    public DataValue(List<DataValue> value) : this(DataValueKind.Array, reference: value)
    {
    }

    /// <summary>Creates a map from the supplied mutable dictionary.</summary>
    public DataValue(Dictionary<string, DataValue> value) : this(DataValueKind.Map, reference: value)
    {
    }

    internal static DataValue FromNumberLiteral(ReadOnlyMemory<byte> literal)
    {
        if (MemoryMarshal.TryGetArray(literal, out var segment))
        {
            var range = ((ulong)segment.Offset << 32) | (uint)segment.Count;
            return new DataValue(DataValueKind.NumberLiteral, range, segment.Array);
        }

        return new DataValue(DataValueKind.NumberLiteral, (uint)literal.Length, literal.ToArray());
    }

    internal static DataValue FromBase64Candidate(string value) => new(DataValueKind.Base64Candidate, reference: value);

    internal ReadOnlyMemory<byte> NumberLiteral => new((byte[])_reference!, (int)(_bits >> 32), unchecked((int)_bits));

    /// <summary>Gets the Boolean value.</summary>
    public bool AsBoolean() => Kind == DataValueKind.Boolean ? _bits != 0 : throw Expected("a Boolean");

    /// <summary>Gets the integer value if it fits in a signed 64-bit integer.</summary>
    public long AsInt64() => Kind switch
    {
        DataValueKind.SignedInteger => unchecked((long)_bits),
        DataValueKind.UnsignedInteger => checked((long)_bits),
        DataValueKind.NumberLiteral => ReadInt64Literal(),
        _ => throw Expected("an integer")
    };

    /// <summary>Gets the integer value if it fits in an unsigned 64-bit integer.</summary>
    public ulong AsUInt64() => Kind switch
    {
        DataValueKind.SignedInteger => checked((ulong)unchecked((long)_bits)),
        DataValueKind.UnsignedInteger => _bits,
        DataValueKind.NumberLiteral => ReadUInt64Literal(),
        _ => throw Expected("an integer")
    };

    /// <summary>Gets the single-precision floating-point value.</summary>
    public float AsSingle() => Kind switch
    {
        DataValueKind.Single => BitConverter.Int32BitsToSingle(unchecked((int)_bits)),
        DataValueKind.NumberLiteral => ReadSingleLiteral(),
        _ => throw Expected("a single-precision value")
    };

    /// <summary>Gets either floating-point value as a double.</summary>
    public double AsDouble() => Kind switch
    {
        DataValueKind.Single => BitConverter.Int32BitsToSingle(unchecked((int)_bits)),
        DataValueKind.Double => BitConverter.Int64BitsToDouble(unchecked((long)_bits)),
        DataValueKind.NumberLiteral => ReadDoubleLiteral(),
        _ => throw Expected("a floating-point value")
    };

    /// <summary>Gets the text value.</summary>
    public string AsString() => _reference as string ?? throw Expected("a string");

    /// <summary>Gets the underlying bytes or decodes them from a textual representation.</summary>
    public byte[] AsBytes() => Kind switch
    {
        DataValueKind.Bytes => (byte[])_reference!,
        DataValueKind.Base64Candidate => Convert.FromBase64String(AsString()),
        _ => throw Expected("a binary value")
    };

    /// <summary>Gets the mutable list of array elements.</summary>
    public List<DataValue> AsArray() => _reference as List<DataValue> ?? throw Expected("an array");

    /// <summary>Gets the mutable string-keyed map.</summary>
    public Dictionary<string, DataValue> AsMap() => _reference as Dictionary<string, DataValue> ?? throw Expected("a map");

    private long ReadInt64Literal()
    {
        var text = NumberLiteral.Span;
        return Utf8Parser.TryParse(text, out long value, out var consumed) && consumed == text.Length
            ? value : throw Expected("a signed 64-bit integer");
    }

    private ulong ReadUInt64Literal()
    {
        var text = NumberLiteral.Span;
        return Utf8Parser.TryParse(text, out ulong value, out var consumed) && consumed == text.Length
            ? value : throw Expected("an unsigned 64-bit integer");
    }

    private float ReadSingleLiteral()
    {
        var text = NumberLiteral.Span;
        return Utf8Parser.TryParse(text, out float value, out var consumed) && consumed == text.Length
            ? value : throw Expected("a single-precision value");
    }

    private double ReadDoubleLiteral()
    {
        var text = NumberLiteral.Span;
        return Utf8Parser.TryParse(text, out double value, out var consumed) && consumed == text.Length
            ? value : throw Expected("a double-precision value");
    }

    private DataFormatException Expected(string expected) => new($"Expected {expected} but found {Kind}.");
}
