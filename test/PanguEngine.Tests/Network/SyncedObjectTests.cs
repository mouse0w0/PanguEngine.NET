using System.Buffers;
using PanguEngine.Network.Serialization;
using PanguEngine.Network.Synchronization;
using PanguEngine.Registries;
using Silk.NET.Maths;

namespace PanguEngine.Tests.Network;

public sealed partial class SyncedObjectTests
{
    [Fact]
    public void NetworkCodecsComposeOnOnePayloadAndLimitStringsByEncodedBytes()
    {
        var buffer = new ArrayBufferWriter<byte>();
        var writer = new Writer(buffer);
        var text = NetworkCodecs.String(3);
        NetworkCodecs.VarInt32.Encode(ref writer, 300);
        NetworkCodecs.VarInt32ZigZag.Encode(ref writer, -2);
        text.Encode(ref writer, "你");
        Assert.Throws<ArgumentOutOfRangeException>(() => text.Encode(ref writer, "你好"));
        Assert.Equal(new byte[] { 0xac, 2, 3, 3, 0xe4, 0xbd, 0xa0 }, buffer.WrittenSpan.ToArray());

        var reader = new Reader(buffer.WrittenSpan);
        Assert.Equal(300, NetworkCodecs.VarInt32.Decode(ref reader));
        Assert.Equal(-2, NetworkCodecs.VarInt32ZigZag.Decode(ref reader));
        Assert.Equal("你", text.Decode(ref reader));
        reader.EnsureEnd();
        Assert.Throws<InvalidDataException>(() =>
        {
            var oversized = new Reader([4]);
            text.Decode(ref oversized);
        });
    }

    [Fact]
    public void VectorCodecPreservesComponentOrderAndAllowsNonFiniteValues()
    {
        var buffer = new ArrayBufferWriter<byte>();
        var writer = new Writer(buffer);
        var value = new Vector3D<double>(1, -2.5, double.PositiveInfinity);
        NetworkCodecs.Vector3Double.Encode(ref writer, value);
        Assert.Equal(new byte[]
        {
            0, 0, 0, 0, 0, 0, 0xf0, 0x3f,
            0, 0, 0, 0, 0, 0, 0x04, 0xc0,
            0, 0, 0, 0, 0, 0, 0xf0, 0x7f
        }, buffer.WrittenSpan.ToArray());

        var reader = new Reader(buffer.WrittenSpan);
        Assert.Equal(value, NetworkCodecs.Vector3Double.Decode(ref reader));
        reader.EnsureEnd();
    }

    [Fact]
    public void RegistryCodecUsesTheCurrentMappingForBothDirections()
    {
        var registry = new Registry<object>(ResourceKey.Parse("test:objects"));
        var first = registry.Register(ResourceKey.Parse("test:first"), new object());
        var second = registry.Register(ResourceKey.Parse("test:second"), new object());
        registry.Freeze();
        var ids = new RegistryIdTable<object>(registry);
        var codec = NetworkCodecs.RegistryEntry(ids);
        var buffer = new ArrayBufferWriter<byte>();
        var writer = new Writer(buffer);

        ids.Allocate();
        codec.Encode(ref writer, first.Value);
        var initial = new Reader(buffer.WrittenSpan);
        Assert.Same(first.Value, codec.Decode(ref initial));

        ids.Bind(new RegistryIdMapping(ids.Key, [second.Key, first.Key]));
        codec.Encode(ref writer, first.Value);
        Assert.Equal(new byte[] { 0, 1 }, buffer.WrittenSpan.ToArray());
        var rebound = new Reader(buffer.WrittenSpan);
        Assert.Same(second.Value, codec.Decode(ref rebound));
        Assert.Same(first.Value, codec.Decode(ref rebound));

        ids.Clear();
        Assert.Throws<KeyNotFoundException>(() => codec.Encode(ref writer, first.Value));
    }

    [Fact]
    public void StandaloneReplicasKeepIndependentValuesAndUseTheNetworkBaselineAcrossRounds()
    {
        var source = new Counters(true);
        var copy = new Counters(false);
        var buffer = new ArrayBufferWriter<byte>();
        var writer = new Writer(buffer);
        SyncedData.WriteFull(source, ref writer);
        Assert.Equal(new byte[] { 0xac, 2, 1, 65, 1, 66, 10 }, buffer.WrittenSpan.ToArray());
        SyncedData.ApplyFull(copy, buffer.WrittenSpan);
        copy.Name = "local";
        copy.Score = 200;

        source.Title = "C";
        source.Score = 12;
        source.Score = 15;
        buffer.Clear();
        SyncedData.WriteDelta(source, ref writer);
        Assert.Equal(new byte[] { 4, 1, 67, 7, 5 }, buffer.WrittenSpan.ToArray());
        SyncedData.ApplyDelta(copy, buffer.WrittenSpan);
        Assert.Equal("local", copy.Name);
        Assert.Equal("C", copy.Title);
        Assert.Equal(15, copy.Score);
        Assert.False(copy.HasFieldChanges);

        source.ClearSyncChanges();
        source.Score = 300;
        buffer.Clear();
        SyncedData.WriteDelta(source, ref writer);
        Assert.Equal(new byte[] { 6, 0xac, 2 }, buffer.WrittenSpan.ToArray());
        SyncedData.ApplyDelta(copy, buffer.WrittenSpan);
        Assert.Equal(300, copy.Score);
        SyncedData.ApplyDelta(copy, [7, 1]);
        Assert.Equal(301, copy.Score);
    }

    private abstract partial class Data(bool authority) : SyncedObject
    {
        protected override bool IsAuthoritative => authority;

        [Synced(typeof(NetworkCodecs), nameof(NetworkCodecs.VarInt32))]
        public partial int Count { get; set; } = 300;
    }

    private sealed partial class Counters(bool authority) : Data(authority)
    {
        [Synced(nameof(Text))] public partial string Name { get; set; } = "A";
        [Synced(nameof(Text))] public partial string Title { get; set; } = "B";
        [Synced(nameof(ScoreField))] public partial int Score { get; set; } = 10;
    }

    private sealed partial class Counters
    {
        private static readonly NetworkCodec<string> Text = NetworkCodecs.String(8);
        private static readonly SyncedField<Counters, int> ScoreField = new(
            static o => o.Score, static (o, value) => o.Score = value, NetworkCodecs.VarInt32, delta: new Step());

        private sealed class Step : ISyncedDeltaCodec<int>
        {
            public int Snapshot(int value) => value;
            public bool CanEncode(int start, int value) => (long)value - start is >= 0 and <= byte.MaxValue;
            public void WriteDelta(int start, int value, ref Writer writer) => writer.WriteByte((byte)(value - start));
            public int ReadDelta(int start, ref Reader reader) => start + reader.ReadByte();
        }
    }
}
