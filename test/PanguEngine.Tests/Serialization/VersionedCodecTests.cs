using MessagePack;
using PanguEngine.Registries;
using PanguEngine.Serialization;
using PanguEngine.World.Blocks;

namespace PanguEngine.Tests.Serialization;

public sealed class VersionedCodecTests
{
    [Fact]
    public void RunsOnlyTheMigrationStepsAfterTheStoredVersion()
    {
        var first = new VersionedCodec<string>(1, Codecs.String);
        var second = new VersionedCodec<ulong>(2, Codecs.UInt64);
        var calls = new List<int>();
        var current = Codecs.Versioned(3, Codecs.UInt64, new Dictionary<int, Func<DataValue, DataValue>>
        {
            [1] = value =>
            {
                calls.Add(1);
                return new DataValue(ulong.Parse(value.AsString()));
            },
            [2] = value =>
            {
                calls.Add(2);
                return new DataValue(value.AsUInt64() + 1);
            }
        });
        var currentRecord = MessagePackDataSerializer.Serialize(current, 17UL);
        var firstRecord = MessagePackDataSerializer.Serialize(first, "73");
        var secondRecord = MessagePackDataSerializer.Serialize(second, 91UL);

        Assert.Equal(17UL, MessagePackDataSerializer.Deserialize(current, currentRecord));
        Assert.Empty(calls);
        Assert.Equal(92UL, MessagePackDataSerializer.Deserialize(current, secondRecord));
        Assert.Equal(new[] { 2 }, calls);
        calls.Clear();
        Assert.Equal(74UL, MessagePackDataSerializer.Deserialize(current, firstRecord));
        Assert.Equal(new[] { 1, 2 }, calls);
    }

    [Fact]
    public void AnOldBlockKeyCanBeMigratedBeforeItIsResolved()
    {
        var oldStone = ResourceKey.Parse("pangu:old_stone");
        var stone = BuiltinRegistries.Block.GetKey(BuiltinBlocks.Stone);
        Assert.False(BuiltinRegistries.Block.TryGet(oldStone, out _));
        var old = new VersionedCodec<Dictionary<string, string>>(1, Codecs.MapOf(Codecs.String));
        var current = new VersionedCodec<BlockState>(2, BlockState.Codec,
            new Dictionary<int, Func<DataValue, DataValue>>
            {
                [1] = value =>
                {
                    var fields = value.AsMap();
                    var key = fields["id"].AsString();
                    fields.Remove("id");
                    fields["block"] = new DataValue(key == oldStone.ToString() ? stone.ToString() : key);
                    fields["properties"] = new DataValue(new Dictionary<string, DataValue>(StringComparer.Ordinal));
                    return value;
                }
            });
        var bytes = MessagePackDataSerializer.Serialize(old, new Dictionary<string, string> { ["id"] = oldStone.ToString() });

        var missingBlock = Assert.Throws<DataFormatException>(() => JsonDataSerializer.Deserialize(BlockState.Codec,
            """{"block":"pangu:old_stone","properties":{}}"""));
        Assert.Contains(oldStone.ToString(), missingBlock.Message);

        Assert.Same(BuiltinBlocks.Stone.DefaultState, MessagePackDataSerializer.Deserialize(current, bytes));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CurrentCodecReadsMigratedArraysWithoutLosingScalarValues(bool json)
    {
        var codec = Codecs.Record<(ulong[] Words, float Single, double Double, byte[] Bytes, long Signed, bool Flag, int? Optional)>()
            .RequiredField("words", Codecs.ArrayOf(Codecs.UInt64), static data => data.Words)
            .RequiredField("single", Codecs.Single, static data => data.Single)
            .RequiredField("double", Codecs.Double, static data => data.Double)
            .RequiredField("bytes", Codecs.Bytes, static data => data.Bytes)
            .RequiredField("signed", Codecs.Int64, static data => data.Signed)
            .RequiredField("flag", Codecs.Boolean, static data => data.Flag)
            .RequiredField("optional", Codecs.Nullable(Codecs.Int32), static data => data.Optional)
            .Build(static (words, single, wide, bytes, signed, flag, optional) =>
                (words, single, wide, bytes, signed, flag, optional));
        var old = new VersionedCodec<(ulong[], float, double, byte[], long, bool, int?)>(1, codec);
        var current = new VersionedCodec<(ulong[], float, double, byte[], long, bool, int?)>(2, codec,
            new Dictionary<int, Func<DataValue, DataValue>>
            {
                [1] = static value =>
                {
                    value.AsMap()["words"].AsArray().Add(new DataValue(ulong.MaxValue));
                    return value;
                }
            });
        const ulong word = 0x8000_0000_0000_0001UL;
        byte[] bytes = [0, 127, 255];
        var previous = (new[] { word }, float.Epsilon, double.MaxValue, bytes, long.MinValue, true, (int?)null);

        var (loadedWords, single, wide, loadedBytes, signed, flag, optional) = json
            ? JsonDataSerializer.Deserialize(current, JsonDataSerializer.Serialize(old, previous))
            : MessagePackDataSerializer.Deserialize(current, MessagePackDataSerializer.Serialize(old, previous));

        Assert.Equal(new[] { word, ulong.MaxValue }, loadedWords);
        Assert.Equal(float.Epsilon, single);
        Assert.Equal(double.MaxValue, wide);
        Assert.Equal(bytes, loadedBytes);
        Assert.Equal(long.MinValue, signed);
        Assert.True(flag);
        Assert.Null(optional);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void AFieldCanMigrateIndependentlyOfItsParent(int parentVersion)
    {
        Codec<(int Data, int Tail)> old = ParentCodec(new VersionedCodec<int>(1, Codecs.Int32));
        Codec<(int Data, int Tail)> current = ParentCodec(new VersionedCodec<int>(2, Codecs.Int32,
            new Dictionary<int, Func<DataValue, DataValue>> { [1] = static value => new DataValue(value.AsInt64() + 1) }));
        if (parentVersion != 0)
        {
            old = new VersionedCodec<(int Data, int Tail)>(1, old);
            current = new VersionedCodec<(int Data, int Tail)>(parentVersion, current, parentVersion == 2
                ? new Dictionary<int, Func<DataValue, DataValue>>
                {
                    [1] = static value =>
                    {
                        value.AsMap()["tail"] = new DataValue(10L);
                        return value;
                    }
                }
                : null);
        }

        var expected = (4, parentVersion == 2 ? 10 : 9);

        Assert.Equal(expected, MessagePackDataSerializer.Deserialize(current, MessagePackDataSerializer.Serialize(old, (3, 9))));
        Assert.Equal(expected, JsonDataSerializer.Deserialize(current, JsonDataSerializer.Serialize(old, (3, 9))));
    }

    [Fact]
    public void BothFormatsVersionOnlyTheSelectedFields()
    {
        var plain = ParentCodec(Codecs.Int32);
        var versioned = ParentCodec(new VersionedCodec<int>(2, Codecs.Int32));
        var value = (3, 9);

        var json = JsonDataSerializer.Serialize(versioned, value);
        var binary = MessagePackDataSerializer.Serialize(versioned, value);

        Assert.Equal("""{"data":3,"tail":9}""", JsonDataSerializer.Serialize(plain, value));
        Assert.Equal("""{"data":[2,3],"tail":9}""", json);
        Assert.Equal(value, JsonDataSerializer.Deserialize(versioned, json));
        Assert.Equal(value, MessagePackDataSerializer.Deserialize(versioned, binary));

        var plainReader = new MessagePackReader(MessagePackDataSerializer.Serialize(plain, value));
        Assert.Equal(2, plainReader.ReadMapHeader());
        Assert.Equal("data", plainReader.ReadString());
        Assert.Equal(3, plainReader.ReadInt32());

        var reader = new MessagePackReader(binary);
        Assert.Equal(2, reader.ReadMapHeader());
        Assert.Equal("data", reader.ReadString());
        Assert.Equal(2, reader.ReadArrayHeader());
        Assert.Equal(2, reader.ReadInt32());
        Assert.Equal(3, reader.ReadInt32());
        Assert.Equal("tail", reader.ReadString());
        Assert.Equal(9, reader.ReadInt32());
        Assert.True(reader.End);
    }

    [Fact]
    public void NestedMigrationFailureReportsTheFieldAndPreservesTheCause()
    {
        var cause = new InvalidOperationException("Cannot migrate the field.");
        var old = ParentCodec(new VersionedCodec<int>(1, Codecs.Int32));
        var current = ParentCodec(new VersionedCodec<int>(2, Codecs.Int32,
            new Dictionary<int, Func<DataValue, DataValue>> { [1] = _ => throw cause }));
        var input = MessagePackDataSerializer.Serialize(old, (3, 9));

        var error = Assert.Throws<DataFormatException>(() => MessagePackDataSerializer.Deserialize(current, input));

        Assert.Equal("$[\"data\"]", error.Path);
        Assert.Contains("version 1 to 2", error.Message);
        Assert.Same(cause, error.InnerException);
    }

    [Fact]
    public void RejectsAGapBeforeInvokingAnyMigration()
    {
        var invoked = false;
        var schema = new VersionedCodec<int>(3, Codecs.Int32, new Dictionary<int, Func<DataValue, DataValue>>
        {
            [1] = value =>
            {
                invoked = true;
                return value;
            }
        });
        byte[] input = [0x92, 1, 3];

        var error = Assert.Throws<DataFormatException>(() => MessagePackDataSerializer.Deserialize(schema, input));

        Assert.False(invoked);
        Assert.Contains("version 2 to 3", error.Message);
    }

    [Fact]
    public void DuplicateKeysInHistoricalDataAreReportedBeforeMigration()
    {
        var schema = new VersionedCodec<int>(2, Codecs.Int32,
            new Dictionary<int, Func<DataValue, DataValue>> { [1] = _ => new DataValue(3L) });
        byte[] input = [0x92, 1, 0x82, 0xa1, (byte)'x', 1, 0xa1, (byte)'x', 2];

        var error = Assert.Throws<DataFormatException>(() => MessagePackDataSerializer.Deserialize(schema, input));

        Assert.Equal("$[\"x\"]", error.Path);
    }

    [Fact]
    public void CurrentCodecReportsThePathOfInvalidMigratedData()
    {
        var codec = Codecs.Record<int>()
            .RequiredField("count", Codecs.Int32, static value => value)
            .Build(static count => count);
        var schema = new VersionedCodec<int>(2, codec, new Dictionary<int, Func<DataValue, DataValue>>
        {
            [1] = _ => new DataValue(new Dictionary<string, DataValue> { ["count"] = new DataValue("invalid") })
        });
        byte[] input = [0x92, 1, 3];

        var error = Assert.Throws<DataFormatException>(() => MessagePackDataSerializer.Deserialize(schema, input));

        Assert.Equal("$[\"count\"]", error.Path);
    }

    [Fact]
    public void WritesOnlyTheVersionAndValue()
    {
        var schema = new VersionedCodec<int>(7, Codecs.Int32);
        var reader = new MessagePackReader(MessagePackDataSerializer.Serialize(schema, 3));

        Assert.Equal(2, reader.ReadArrayHeader());
        Assert.Equal(7, reader.ReadInt32());
        Assert.Equal(3, reader.ReadInt32());
        Assert.True(reader.End);
    }

    [Fact]
    public void RejectsTheDevelopmentEnvelopeThatIncludedATypeKey()
    {
        var schema = new VersionedCodec<int>(1, Codecs.Int32);
        byte[] bytes = [0x93, 0xa3, (byte)'m', (byte)':', (byte)'x', 1, 3];

        var error = Assert.Throws<DataFormatException>(() => MessagePackDataSerializer.Deserialize(schema, bytes));

        Assert.Contains("a version and a value", error.Message);
    }

    [Theory]
    [InlineData(0, "not supported")]
    [InlineData(1, "migration")]
    [InlineData(3, "not supported")]
    public void UnreadableVersionReportsTheReasonAndVersion(int version, string reason)
    {
        var current = new VersionedCodec<int>(2, Codecs.Int32);
        byte[] bytes = [0x92, (byte)version, 3];

        var error = Assert.Throws<DataFormatException>(() => MessagePackDataSerializer.Deserialize(current, bytes));

        Assert.Contains($"version {version}", error.Message);
        Assert.Contains(reason, error.Message);
    }

    [Fact]
    public void TruncatedVersionIsReportedAsAnInvalidHeader()
    {
        var schema = new VersionedCodec<int>(1, Codecs.Int32);
        byte[] bytes = [0x92, 0xd2, 0];

        var error = Assert.Throws<DataFormatException>(() => MessagePackDataSerializer.Deserialize(schema, bytes));

        Assert.Contains("header", error.Message);
        Assert.NotNull(error.InnerException);
    }

    [Fact]
    public void MigrationFailurePreservesTheOriginalCause()
    {
        var reason = new InvalidOperationException("Cannot migrate this value.");
        var schema = new VersionedCodec<int>(3, Codecs.Int32, new Dictionary<int, Func<DataValue, DataValue>>
        {
            [1] = static value => value,
            [2] = _ => throw reason
        });
        var bytes = MessagePackDataSerializer.Serialize(new VersionedCodec<int>(1, Codecs.Int32), 3);

        var error = Assert.Throws<DataFormatException>(() => MessagePackDataSerializer.Deserialize(schema, bytes));

        Assert.Same(reason, error.InnerException);
        Assert.Contains("version 1", error.Message);
        Assert.Contains("version 2 to 3", error.Message);
    }

    [Fact]
    public void TrailingDataIsRejectedBeforeRunningAMigration()
    {
        var invoked = false;
        var schema = new VersionedCodec<int>(2, Codecs.Int32, new Dictionary<int, Func<DataValue, DataValue>>
        {
            [1] = value =>
            {
                invoked = true;
                return value;
            }
        });
        var valid = MessagePackDataSerializer.Serialize(new VersionedCodec<int>(1, Codecs.Int32), 3);
        byte[] input = [.. valid, 0];

        Assert.Throws<DataFormatException>(() => MessagePackDataSerializer.Deserialize(schema, input));

        Assert.False(invoked);
    }

    [Theory]
    [InlineData("[1,3,4]")]
    [InlineData("[1,3] 4")]
    public void JsonRejectsExtraInputBeforeRunningARootMigration(string json)
    {
        var invoked = false;
        var codec = new VersionedCodec<int>(2, Codecs.Int32, new Dictionary<int, Func<DataValue, DataValue>>
        {
            [1] = value =>
            {
                invoked = true;
                return value;
            }
        });

        Assert.Throws<DataFormatException>(() => JsonDataSerializer.Deserialize(codec, json));

        Assert.False(invoked);
    }

    [Fact]
    public void JsonMigrationDoesNotTurnFloatingPointSyntaxIntoAnInteger()
    {
        var codec = new VersionedCodec<int>(2, Codecs.Int32,
            new Dictionary<int, Func<DataValue, DataValue>> { [1] = static value => value });

        Assert.Throws<DataFormatException>(() => JsonDataSerializer.Deserialize(codec, "[1,1e0]"));
    }

    private static Codec<(int Data, int Tail)> ParentCodec(Codec<int> field) => Codecs.Record<(int Data, int Tail)>()
        .RequiredField("data", field, static value => value.Data)
        .RequiredField("tail", Codecs.Int32, static value => value.Tail)
        .Build(static (data, tail) => (data, tail));
}
