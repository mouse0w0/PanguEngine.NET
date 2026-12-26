using MessagePack;
using PanguEngine.Registries;
using PanguEngine.Serialization;

namespace PanguEngine.Tests.Serialization;

public sealed class CodecTests
{
    [Fact]
    public void UInt64SurvivesBothFormatDirections()
    {
        const ulong value = 0x8000_0000_0000_0001UL;
        var json = JsonDataSerializer.Serialize(Codecs.UInt64, value);
        var fromJson = JsonDataSerializer.Deserialize(Codecs.UInt64, json);
        var binary = MessagePackDataSerializer.Serialize(Codecs.UInt64, value);
        var fromBinary = MessagePackDataSerializer.Deserialize(Codecs.UInt64, binary);

        Assert.Equal(value, MessagePackDataSerializer.Deserialize(
            Codecs.UInt64, MessagePackDataSerializer.Serialize(Codecs.UInt64, fromJson)));
        Assert.Equal(value, JsonDataSerializer.Deserialize(
            Codecs.UInt64, JsonDataSerializer.Serialize(Codecs.UInt64, fromBinary)));
    }

    [Fact]
    public void AddedIntegerCodecsPreserveTheirBoundaryValues()
    {
        AssertRoundTrip(Codecs.SByte, sbyte.MinValue);
        AssertRoundTrip(Codecs.SByte, sbyte.MaxValue);
        AssertRoundTrip(Codecs.Byte, byte.MinValue);
        AssertRoundTrip(Codecs.Byte, byte.MaxValue);
        AssertRoundTrip(Codecs.Int16, short.MinValue);
        AssertRoundTrip(Codecs.Int16, short.MaxValue);
        AssertRoundTrip(Codecs.UInt16, ushort.MinValue);
        AssertRoundTrip(Codecs.UInt16, ushort.MaxValue);
        AssertRoundTrip(Codecs.UInt32, uint.MinValue);
        AssertRoundTrip(Codecs.UInt32, uint.MaxValue);
        AssertRoundTrip(Codecs.Int64, long.MinValue);
        AssertRoundTrip(Codecs.Int64, long.MaxValue);
    }

    [Fact]
    public void AddedIntegerCodecsRejectValuesOutsideTheirRange()
    {
        AssertRejectsValue(Codecs.SByte, Codecs.Int32, sbyte.MinValue - 1);
        AssertRejectsValue(Codecs.SByte, Codecs.Int32, sbyte.MaxValue + 1);
        AssertRejectsValue(Codecs.Byte, Codecs.Int32, -1);
        AssertRejectsValue(Codecs.Byte, Codecs.Int32, byte.MaxValue + 1);
        AssertRejectsValue(Codecs.Int16, Codecs.Int32, short.MinValue - 1);
        AssertRejectsValue(Codecs.Int16, Codecs.Int32, short.MaxValue + 1);
        AssertRejectsValue(Codecs.UInt16, Codecs.Int32, -1);
        AssertRejectsValue(Codecs.UInt16, Codecs.Int32, ushort.MaxValue + 1);
        AssertRejectsValue(Codecs.UInt32, Codecs.Int32, -1);
        AssertRejectsValue(Codecs.UInt32, Codecs.UInt64, (ulong)uint.MaxValue + 1);
        AssertRejectsValue(Codecs.Int64, Codecs.UInt64, (ulong)long.MaxValue + 1);
        Assert.Throws<DataFormatException>(() => JsonDataSerializer.Deserialize(Codecs.Int64, "-9223372036854775809"));
    }

    [Fact]
    public void SinglePreservesItsPrecisionAndUsesFloat32()
    {
        AssertRoundTrip(Codecs.Single, float.MinValue);
        AssertRoundTrip(Codecs.Single, float.Epsilon);
        AssertRoundTrip(Codecs.Single, 1.2345678f);
        AssertRoundTrip(Codecs.Single, float.MaxValue);

        byte[] expected = [0xca, 0x3f, 0xa0, 0, 0];
        Assert.Equal(expected, MessagePackDataSerializer.Serialize(Codecs.Single, 1.25f));
        Assert.Equal(1.25, MessagePackDataSerializer.Deserialize(Codecs.Double, expected));
    }

    [Theory]
    [InlineData(float.NaN, 0x7fc00000u)]
    [InlineData(float.PositiveInfinity, 0x7f800000u)]
    [InlineData(float.NegativeInfinity, 0xff800000u)]
    public void SingleRejectsNonFiniteValues(float value, uint bits)
    {
        byte[] binary = [MessagePackCode.Float32, (byte)(bits >> 24), (byte)(bits >> 16), (byte)(bits >> 8), (byte)bits];

        Assert.Throws<ArgumentOutOfRangeException>(() => JsonDataSerializer.Serialize(Codecs.Single, value));
        Assert.Throws<ArgumentOutOfRangeException>(() => MessagePackDataSerializer.Serialize(Codecs.Single, value));
        Assert.Throws<DataFormatException>(() => MessagePackDataSerializer.Deserialize(Codecs.Single, binary));
    }

    [Fact]
    public void SingleRejectsJsonOverflowAndMessagePackValuesOfOtherNumericTypes()
    {
        Assert.Throws<DataFormatException>(() => JsonDataSerializer.Deserialize(Codecs.Single, "1e100"));
        Assert.Throws<DataFormatException>(() => MessagePackDataSerializer.Deserialize(Codecs.Single,
            MessagePackDataSerializer.Serialize(Codecs.Int32, 1)));
        Assert.Throws<DataFormatException>(() => MessagePackDataSerializer.Deserialize(Codecs.Single,
            MessagePackDataSerializer.Serialize(Codecs.Double, 1.5)));
    }

    [Fact]
    public void BytesAndByteArraysUseDifferentRepresentations()
    {
        byte[] value = [0, 127, 255];
        var arrayCodec = Codecs.ArrayOf(Codecs.Byte);
        var binary = MessagePackDataSerializer.Serialize(Codecs.Bytes, value);
        var array = MessagePackDataSerializer.Serialize(arrayCodec, value);

        Assert.Equal("\"AH//\"", JsonDataSerializer.Serialize(Codecs.Bytes, value));
        Assert.Equal("[0,127,255]", JsonDataSerializer.Serialize(arrayCodec, value));
        Assert.Equal(MessagePackType.Binary, MessagePackCode.ToMessagePackType(binary[0]));
        Assert.Equal(MessagePackType.Array, MessagePackCode.ToMessagePackType(array[0]));
        Assert.Equal(value, JsonDataSerializer.Deserialize(Codecs.Bytes, "\"AH//\""));
        Assert.Equal(value, JsonDataSerializer.Deserialize(arrayCodec, "[0,127,255]"));
        Assert.Equal(value, MessagePackDataSerializer.Deserialize(Codecs.Bytes, binary));
        Assert.Equal(value, MessagePackDataSerializer.Deserialize(arrayCodec, array));
    }

    [Fact]
    public void BytesRejectMalformedBase64AndNonBinaryValues()
    {
        var binary = MessagePackDataSerializer.Serialize(Codecs.Bytes, new byte[] { 1 });
        var text = MessagePackDataSerializer.Serialize(Codecs.String, "AQ==");
        var arrayCodec = Codecs.ArrayOf(Codecs.Byte);

        Assert.Throws<DataFormatException>(() => JsonDataSerializer.Deserialize(Codecs.Bytes, "\"!\""));
        Assert.Throws<DataFormatException>(() => JsonDataSerializer.Deserialize(Codecs.Bytes, "\"\\uD800\""));
        Assert.Throws<DataFormatException>(() => JsonDataSerializer.Deserialize(Codecs.Bytes, "[1]"));
        Assert.Throws<DataFormatException>(() => JsonDataSerializer.Deserialize(arrayCodec, "\"AQ==\""));
        Assert.Throws<DataFormatException>(() => MessagePackDataSerializer.Deserialize(Codecs.Bytes, text));
        Assert.Throws<DataFormatException>(() => MessagePackDataSerializer.Deserialize(Codecs.Bytes, new byte[] { 0x91, 1 }));
        Assert.Throws<DataFormatException>(() => MessagePackDataSerializer.Deserialize(arrayCodec, binary));
    }

    [Fact]
    public void NullableBytesPreserveTheDifferenceBetweenEmptyAndNull()
    {
        var codec = Codecs.NullableReference(Codecs.Bytes);
        var empty = Array.Empty<byte>();

        Assert.Empty(JsonDataSerializer.Deserialize(codec, JsonDataSerializer.Serialize(codec, empty))!);
        Assert.Empty(MessagePackDataSerializer.Deserialize(codec, MessagePackDataSerializer.Serialize(codec, empty))!);
        Assert.Null(JsonDataSerializer.Deserialize(codec, JsonDataSerializer.Serialize(codec, null)));
        Assert.Null(MessagePackDataSerializer.Deserialize(codec, MessagePackDataSerializer.Serialize(codec, null)));
    }

    [Fact]
    public void MessagePackNullProbeRejectsEmptyInput()
    {
        var codec = Codecs.Nullable(Codecs.Int32);

        Assert.Throws<EndOfStreamException>(() => new MessagePackDataReader(default).TryReadNull());
        var error = Assert.Throws<DataFormatException>(() => MessagePackDataSerializer.Deserialize(codec, default));
        Assert.IsType<EndOfStreamException>(error.InnerException);
    }

    [Fact]
    public void NullableFieldsDistinguishExplicitNullFromOmission()
    {
        var codec = Codecs.Record<(int? Number, string? Label)>()
            .RequiredField("n", Codecs.Nullable(Codecs.Int32), static item => item.Number)
            .OptionalField<string?>("s", Codecs.NullableReference(Codecs.String), static item => item.Label, "default")
            .Build(static (number, label) => (number, label));
        (int? Number, string? Label) explicitNulls = (null, null);
        (int? Number, string? Label) expectedDefault = (null, "default");
        (int? Number, string? Label) nonNulls = (17, "sample");
        byte[] omitted = [0x81, 0xa1, (byte)'n', MessagePackCode.Nil];
        byte[] withNulls = [0x82, 0xa1, (byte)'n', MessagePackCode.Nil, 0xa1, (byte)'s', MessagePackCode.Nil];

        Assert.Equal("""{"n":null,"s":null}""", JsonDataSerializer.Serialize(codec, explicitNulls));
        Assert.Equal(withNulls, MessagePackDataSerializer.Serialize(codec, explicitNulls));
        Assert.Equal(explicitNulls, JsonDataSerializer.Deserialize(codec, """{"n":null,"s":null}"""));
        Assert.Equal(explicitNulls, MessagePackDataSerializer.Deserialize(codec, withNulls));
        Assert.Equal(expectedDefault, JsonDataSerializer.Deserialize(codec, """{"n":null}"""));
        Assert.Equal(expectedDefault, MessagePackDataSerializer.Deserialize(codec, omitted));
        Assert.Throws<DataFormatException>(() => JsonDataSerializer.Deserialize(codec, "{}"));
        Assert.Throws<DataFormatException>(() => MessagePackDataSerializer.Deserialize(codec, new byte[] { 0x80 }));
        AssertRoundTrip(codec, nonNulls);
    }

    [Fact]
    public void JsonTextPreservesUnicode()
    {
        const string value = "盘古 \U00020000";
        string json = JsonDataSerializer.Serialize(Codecs.String, value);

        Assert.Equal(value, JsonDataSerializer.Deserialize(Codecs.String, json));
        Assert.Equal(value, JsonDataSerializer.Deserialize(Codecs.String, "\"盘古 \U00020000\""));
    }

    [Fact]
    public void JsonTextReplacesAnUnpairedSurrogateDuringTranscoding()
    {
        Assert.Equal("\uFFFD", JsonDataSerializer.Deserialize(Codecs.String, "\"\uD800\""));
    }

    [Fact]
    public void MessagePackReplacesInvalidUtf8InKeysAndValues()
    {
        byte[] input = [0x81, 0xa1, 0xff, 0xa1, 0xff];

        var map = MessagePackDataSerializer.Deserialize(Codecs.MapOf(Codecs.String), input);

        Assert.Equal("\uFFFD", map["\uFFFD"]);
    }

    [Fact]
    public void MessagePackStringRejectsBinaryAndNil()
    {
        byte[] binary = [0xc4, 1, (byte)'x'];
        byte[] nil = [0xc0];

        Assert.Throws<DataFormatException>(() => MessagePackDataSerializer.Deserialize(Codecs.String, binary));
        Assert.Throws<DataFormatException>(() => MessagePackDataSerializer.Deserialize(Codecs.String, nil));
    }

    [Fact]
    public void WritersReplaceAnUnpairedSurrogateInKeysAndValues()
    {
        const string invalid = "\uD800";
        const string replacement = "\uFFFD";
        var codec = Codecs.MapOf(Codecs.String);
        var value = new Dictionary<string, string> { [invalid] = invalid };

        var json = JsonDataSerializer.Deserialize(codec, JsonDataSerializer.Serialize(codec, value));
        var binary = MessagePackDataSerializer.Deserialize(codec, MessagePackDataSerializer.Serialize(codec, value));

        Assert.Equal(replacement, json[replacement]);
        Assert.Equal(replacement, binary[replacement]);
    }

    [Fact]
    public void ReadersRejectMoreThanOneRootValue()
    {
        Assert.Throws<DataFormatException>(() => JsonDataSerializer.Deserialize(Codecs.Int32, "1 2"));
        Assert.Throws<DataFormatException>(() => MessagePackDataSerializer.Deserialize(Codecs.Int32, new byte[] { 1, 2 }));
    }

    [Fact]
    public void TruncatedMessagePackArrayReportsThePathOfItsHeader()
    {
        var codec = Codecs.ArrayOf(Codecs.ArrayOf(Codecs.Int32));
        byte[] input = [0x91, 0x92, 1];

        var error = Assert.Throws<DataFormatException>(() => MessagePackDataSerializer.Deserialize(codec, input));

        Assert.Equal("$[0]", error.Path);
        Assert.NotNull(error.InnerException);
    }

    [Fact]
    public void MessagePackRejectsNestedCountsThatExceedTheInputAtTheOffendingField()
    {
        var codec = Codecs.MapOf(Codecs.ArrayOf(Codecs.Int32));
        byte[] input = [0x83, 0xa1, (byte)'x', 0x93, 1, 2, 3];

        var error = Assert.Throws<DataFormatException>(() => MessagePackDataSerializer.Deserialize(codec, input));

        Assert.Equal("$[\"x\"]", error.Path);
    }

    [Fact]
    public void BinaryFloatDoesNotRoundALargeInteger()
    {
        var input = MessagePackDataSerializer.Serialize(Codecs.UInt64, 9_007_199_254_740_993UL);

        Assert.Throws<DataFormatException>(() => MessagePackDataSerializer.Deserialize(Codecs.Double, input));
    }

    [Theory]
    [InlineData("[{\"value\":1,\"value\":2}]", "$[0][\"value\"]")]
    [InlineData("[{\"typo\":1}]", "$[0][\"typo\"]")]
    [InlineData("[{}]", "$[0][\"key\"]")]
    [InlineData("[{\"key\":\"bad\"}]", "$[0][\"key\"]")]
    [InlineData("[{\"key\":\"test:sample\",\"value\":2147483648}]", "$[0][\"value\"]")]
    public void JsonReportsTheFullPathOfNestedFieldErrors(string json, string expectedPath)
    {
        var codec = Codecs.ArrayOf(CreateSampleCodec());

        var error = Assert.Throws<DataFormatException>(() => JsonDataSerializer.Deserialize(codec, json));

        Assert.Equal(expectedPath, error.Path);
    }

    [Fact]
    public void JsonArrayLookaheadReportsTheIndexOfInvalidSyntax()
    {
        var codec = Codecs.Record<ulong[]>()
            .RequiredField("words", Codecs.ArrayOf(Codecs.UInt64), static value => value)
            .Build(static words => words);

        var error = Assert.Throws<DataFormatException>(() => JsonDataSerializer.Deserialize(codec, """{"words":[0,?]}"""));

        Assert.Equal("$[\"words\"][1]", error.Path);
    }

    [Fact]
    public void MessagePackRejectsDuplicateFieldsInNestedRecords()
    {
        var codec = Codecs.ArrayOf(CreateSampleCodec());
        byte[] input = [0x91, 0x82, 0xa5, 0x76, 0x61, 0x6c, 0x75, 0x65, 1, 0xa5, 0x76, 0x61, 0x6c, 0x75, 0x65, 2];

        var error = Assert.Throws<DataFormatException>(() => MessagePackDataSerializer.Deserialize(codec, input));

        Assert.Equal("$[0][\"value\"]", error.Path);
    }

    [Fact]
    public void DefaultsAreAppliedOnlyToAbsentFieldsAndAreWrittenExplicitly()
    {
        var codec = Codecs.Record<(int First, int Optional, int Second)>()
            .RequiredField("first", Codecs.Int32, static item => item.First)
            .OptionalField("optional", Codecs.Int32, static item => item.Optional, 7)
            .RequiredField("second", Codecs.Int32, static item => item.Second)
            .Build(static (first, optional, second) => (first, optional, second));
        var sample = JsonDataSerializer.Deserialize(codec, """{"second":3,"first":1}""");

        Assert.Equal((1, 7, 3), sample);
        Assert.Contains("\"optional\":7", JsonDataSerializer.Serialize(codec, sample));
        using var binary = new MessagePackReader(MessagePackDataSerializer.Serialize(codec, sample));
        Assert.Equal(3, binary.ReadMapHeader());
        Assert.Equal((1, 0, 3), JsonDataSerializer.Deserialize(codec, """{"optional":0,"second":3,"first":1}"""));
    }

    [Fact]
    public void SixteenFieldsReachTheFactoryInDeclarationOrder()
    {
        var codec = Codecs.Record<int[]>()
            .RequiredField("a", Codecs.Int32, static values => values[0])
            .RequiredField("b", Codecs.Int32, static values => values[1])
            .RequiredField("c", Codecs.Int32, static values => values[2])
            .RequiredField("d", Codecs.Int32, static values => values[3])
            .RequiredField("e", Codecs.Int32, static values => values[4])
            .RequiredField("f", Codecs.Int32, static values => values[5])
            .RequiredField("g", Codecs.Int32, static values => values[6])
            .RequiredField("h", Codecs.Int32, static values => values[7])
            .RequiredField("i", Codecs.Int32, static values => values[8])
            .RequiredField("j", Codecs.Int32, static values => values[9])
            .RequiredField("k", Codecs.Int32, static values => values[10])
            .RequiredField("l", Codecs.Int32, static values => values[11])
            .RequiredField("m", Codecs.Int32, static values => values[12])
            .RequiredField("n", Codecs.Int32, static values => values[13])
            .RequiredField("o", Codecs.Int32, static values => values[14])
            .OptionalField("p", Codecs.Int32, static values => values[15], 0)
            .Build(static (a, b, c, d, e, f, g, h, i, j, k, l, m, n, o, p) =>
                [a, b, c, d, e, f, g, h, i, j, k, l, m, n, o, p]);
        var expected = Enumerable.Range(1, 16).ToArray();

        var encoded = MessagePackDataSerializer.Serialize(codec, expected);

        Assert.Equal(expected, MessagePackDataSerializer.Deserialize(codec, encoded));
    }

    private static void AssertRoundTrip<T>(Codec<T> codec, T value)
    {
        Assert.Equal(value, JsonDataSerializer.Deserialize(codec, JsonDataSerializer.Serialize(codec, value)));
        Assert.Equal(value, MessagePackDataSerializer.Deserialize(codec, MessagePackDataSerializer.Serialize(codec, value)));
    }

    private static void AssertRejectsValue<T, TStored>(Codec<T> codec, Codec<TStored> stored, TStored value)
    {
        var json = JsonDataSerializer.Serialize(stored, value);
        var binary = MessagePackDataSerializer.Serialize(stored, value);

        Assert.Throws<DataFormatException>(() => JsonDataSerializer.Deserialize(codec, json));
        Assert.Throws<DataFormatException>(() => MessagePackDataSerializer.Deserialize(codec, binary));
    }

    private static Codec<Sample> CreateSampleCodec() => Codecs.Record<Sample>()
        .RequiredField("key", ResourceKey.Codec, static sample => sample.Key)
        .OptionalField("value", Codecs.Int32, static sample => sample.Value, 7)
        .Build(static (key, value) => new Sample(key, value));

    private sealed record Sample(ResourceKey Key, int Value);
}
