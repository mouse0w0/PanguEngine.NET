namespace PanguEngine.Serialization;

/// <summary>Provides basic codecs and ways to compose them.</summary>
public static class Codecs
{
    /// <summary>Encodes a Boolean.</summary>
    public static Codec<bool> Boolean { get; } = new BooleanCodec();
    /// <summary>Encodes a signed 32-bit integer.</summary>
    public static Codec<int> Int32 { get; } = new Int32Codec();
    /// <summary>Encodes a signed 64-bit integer without loss of precision.</summary>
    public static Codec<long> Int64 { get; } = new Int64Codec();
    /// <summary>Encodes an unsigned 64-bit integer without loss of precision.</summary>
    public static Codec<ulong> UInt64 { get; } = new UInt64Codec();
    /// <summary>Encodes a finite single-precision value.</summary>
    public static Codec<float> Single { get; } = new SingleCodec();
    /// <summary>Encodes a finite double-precision value.</summary>
    public static Codec<double> Double { get; } = new DoubleCodec();
    /// <summary>Encodes a string.</summary>
    public static Codec<string> String { get; } = new StringCodec();
    /// <summary>Encodes bytes as one binary value.</summary>
    public static Codec<byte[]> Bytes { get; } = new BytesCodec();

    /// <summary>Encodes a signed 8-bit integer.</summary>
    public static Codec<sbyte> SByte { get; } = Convert(
        Int32, static value => value, static value => checked((sbyte)value));
    /// <summary>Encodes an unsigned 8-bit integer.</summary>
    public static Codec<byte> Byte { get; } = Convert(
        Int32, static value => value, static value => checked((byte)value));
    /// <summary>Encodes a signed 16-bit integer.</summary>
    public static Codec<short> Int16 { get; } = Convert(
        Int32, static value => value, static value => checked((short)value));
    /// <summary>Encodes an unsigned 16-bit integer.</summary>
    public static Codec<ushort> UInt16 { get; } = Convert(
        Int32, static value => value, static value => checked((ushort)value));
    /// <summary>Encodes an unsigned 32-bit integer.</summary>
    public static Codec<uint> UInt32 { get; } = Convert(
        UInt64, static value => value, static value => checked((uint)value));

    /// <summary>Encodes a GUID as a hyphenated string.</summary>
    public static Codec<Guid> Guid { get; } = Convert(
        String, static value => value.ToString("D"), static text => System.Guid.ParseExact(text, "D"));

    /// <summary>Begins the definition of a record codec with up to sixteen named fields.</summary>
    public static RecordCodecBuilder<TRecord> Record<TRecord>() => new();

    /// <summary>Maps a value to and from the representation of an existing codec.</summary>
    public static Codec<T> Convert<T, TStored>(Codec<TStored> stored, Func<T, TStored> encode, Func<TStored, T> decode)
        => new ConvertedCodec<T, TStored>(stored, encode, decode);

    /// <summary>Wraps a codec with a current version and optional migrations.</summary>
    public static VersionedCodec<T> Versioned<T>(int currentVersion, Codec<T> codec,
        IReadOnlyDictionary<int, Func<DataValue, DataValue>>? migrations = null)
        => new(currentVersion, codec, migrations);

    /// <summary>Adds explicit null support to a value-type codec.</summary>
    public static Codec<T?> Nullable<T>(Codec<T> value) where T : struct => new NullableValueCodec<T>(value);

    /// <summary>Adds explicit null support to a reference-type codec.</summary>
    public static Codec<T?> NullableReference<T>(Codec<T> value) where T : class => new NullableReferenceCodec<T>(value);

    /// <summary>Encodes an array of values in order.</summary>
    public static Codec<T[]> ArrayOf<T>(Codec<T> element) => new ArrayCodec<T>(element);

    /// <summary>Encodes a string-keyed map of values.</summary>
    public static Codec<Dictionary<string, T>> MapOf<T>(Codec<T> value) => new StringMapCodec<T>(value);

    private sealed class BooleanCodec : Codec<bool>
    {
        public override void Encode<TWriter>(ref TWriter writer, bool value) => writer.WriteBoolean(value);

        public override bool Decode<TReader>(ref TReader reader) => reader.ReadBoolean();
    }

    private sealed class Int32Codec : Codec<int>
    {
        public override void Encode<TWriter>(ref TWriter writer, int value) => writer.WriteInt32(value);

        public override int Decode<TReader>(ref TReader reader) => reader.ReadInt32();
    }

    private sealed class Int64Codec : Codec<long>
    {
        public override void Encode<TWriter>(ref TWriter writer, long value) => writer.WriteInt64(value);

        public override long Decode<TReader>(ref TReader reader) => reader.ReadInt64();
    }

    private sealed class UInt64Codec : Codec<ulong>
    {
        public override void Encode<TWriter>(ref TWriter writer, ulong value) => writer.WriteUInt64(value);

        public override ulong Decode<TReader>(ref TReader reader) => reader.ReadUInt64();
    }

    private sealed class SingleCodec : Codec<float>
    {
        public override void Encode<TWriter>(ref TWriter writer, float value)
        {
            if (!float.IsFinite(value))
                throw new ArgumentOutOfRangeException(nameof(value), "A serialized floating-point value must be finite.");

            writer.WriteSingle(value);
        }

        public override float Decode<TReader>(ref TReader reader)
        {
            var value = reader.ReadSingle();
            return float.IsFinite(value) ? value : throw new DataFormatException("Expected a finite floating-point value.");
        }
    }

    private sealed class DoubleCodec : Codec<double>
    {
        public override void Encode<TWriter>(ref TWriter writer, double value)
        {
            if (!double.IsFinite(value))
                throw new ArgumentOutOfRangeException(nameof(value), "A serialized floating-point value must be finite.");

            writer.WriteDouble(value);
        }

        public override double Decode<TReader>(ref TReader reader)
        {
            var value = reader.ReadDouble();
            return double.IsFinite(value) ? value : throw new DataFormatException("Expected a finite floating-point value.");
        }
    }

    private sealed class StringCodec : Codec<string>
    {
        public override void Encode<TWriter>(ref TWriter writer, string value) => writer.WriteString(value);

        public override string Decode<TReader>(ref TReader reader) => reader.ReadString();
    }

    private sealed class BytesCodec : Codec<byte[]>
    {
        public override void Encode<TWriter>(ref TWriter writer, byte[] value)
        {
            ArgumentNullException.ThrowIfNull(value);
            writer.WriteBytes(value);
        }

        public override byte[] Decode<TReader>(ref TReader reader) => reader.ReadBytes();
    }

    private sealed class ConvertedCodec<T, TStored>(
        Codec<TStored> stored, Func<T, TStored> encode, Func<TStored, T> decode) : Codec<T>
    {
        public override void Encode<TWriter>(ref TWriter writer, T value) => stored.Encode(ref writer, encode(value));

        public override T Decode<TReader>(ref TReader reader) => decode(stored.Decode(ref reader));
    }

    private sealed class NullableValueCodec<T>(Codec<T> valueCodec) : Codec<T?> where T : struct
    {
        public override void Encode<TWriter>(ref TWriter writer, T? value)
        {
            if (value is { } present)
                valueCodec.Encode(ref writer, present);
            else
                writer.WriteNull();
        }

        public override T? Decode<TReader>(ref TReader reader) => reader.TryReadNull() ? null : valueCodec.Decode(ref reader);
    }

    private sealed class NullableReferenceCodec<T>(Codec<T> valueCodec) : Codec<T?> where T : class
    {
        public override void Encode<TWriter>(ref TWriter writer, T? value)
        {
            if (value is null)
                writer.WriteNull();
            else
                valueCodec.Encode(ref writer, value);
        }

        public override T? Decode<TReader>(ref TReader reader) => reader.TryReadNull() ? null : valueCodec.Decode(ref reader);
    }

    private sealed class ArrayCodec<T>(Codec<T> element) : Codec<T[]>
    {
        public override void Encode<TWriter>(ref TWriter writer, T[] value)
        {
            writer.BeginArray(value.Length);
            foreach (var item in value)
                element.Encode(ref writer, item);
            writer.EndArray();
        }

        public override T[] Decode<TReader>(ref TReader reader)
        {
            var count = reader.BeginArray();
            if (count is { } length)
            {
                var result = new T[length];
                for (var index = 0; index < result.Length; index++)
                    result[index] = ReadElement(ref reader, index);
                reader.EndArray();
                return result;
            }

            var items = new List<T>();
            for (var index = 0; ; index++)
            {
                try
                {
                    if (!reader.HasArrayElement(null, index))
                        break;

                    items.Add(DecodeErrors.Read(element, ref reader));
                }
                catch (Exception exception) when (exception is DataFormatException || DecodeErrors.IsInputError(exception))
                {
                    var error = exception as DataFormatException ?? new DataFormatException(exception.Message, exception);
                    throw error.AtIndex(index);
                }
            }
            reader.EndArray();
            return items.ToArray();
        }

        private T ReadElement<TReader>(ref TReader reader, int index) where TReader : IDataReader, allows ref struct
        {
            try
            {
                return DecodeErrors.Read(element, ref reader);
            }
            catch (DataFormatException exception)
            {
                throw exception.AtIndex(index);
            }
        }
    }

    private sealed class StringMapCodec<T>(Codec<T> valueCodec) : Codec<Dictionary<string, T>>
    {
        public override void Encode<TWriter>(ref TWriter writer, Dictionary<string, T> value)
        {
            writer.BeginMap(value.Count);
            foreach (var (key, item) in value)
            {
                writer.WriteKey(key);
                valueCodec.Encode(ref writer, item);
            }
            writer.EndMap();
        }

        public override Dictionary<string, T> Decode<TReader>(ref TReader reader)
        {
            var count = reader.BeginMap();
            var values = new Dictionary<string, T>(count.GetValueOrDefault(), StringComparer.Ordinal);
            for (var index = 0; reader.HasMapEntry(count, index); index++)
            {
                var key = reader.ReadKey();
                try
                {
                    if (values.ContainsKey(key))
                        throw new DataFormatException($"Duplicate key '{key}'.");

                    values.Add(key, DecodeErrors.Read(valueCodec, ref reader));
                }
                catch (DataFormatException exception)
                {
                    throw exception.AtField(key);
                }
            }
            reader.EndMap();
            return values;
        }
    }
}
