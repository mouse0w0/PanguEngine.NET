using System.Buffers;
using MessagePack;
using PanguEngine.Registries;
using PanguEngine.Serialization;
using PanguEngine.World.Blocks;
using PanguEngine.World.Chunking;
using SerializerFoundation;

namespace PanguEngine.Tests.World.Chunking;

[Collection("Network globals")]
public sealed class BlockStateStorageTests
{
    [Fact]
    public void SnapshotUsesTheProvidedEntriesAndValidEntryCount()
    {
        var entries = new BlockState[16];
        entries[0] = BuiltinBlocks.Air.DefaultState;
        entries[1] = BuiltinBlocks.Stone.DefaultState;
        var words = new ulong[PackedBlockStates.WordCount(4)];
        PackedBlockStates.Set(words, 4, 37, 1);

        var snapshot = new BlockStateSnapshot(4, null, entries, 2, words);

        Assert.Same(entries, snapshot.Entries);
        Assert.Equal(2, snapshot.EntryCount);
        Assert.Same(BuiltinBlocks.Stone.DefaultState, snapshot.Get(37));
        Assert.Same(BuiltinBlocks.Air.DefaultState, snapshot.Get(38));
    }

    [Fact]
    public void SingleValueUsesZeroBitStorageUntilTheStateChanges()
    {
        var storage = new BlockStateStorage(BuiltinBlocks.Air.DefaultState);
        storage.Set(37, BuiltinBlocks.Air.DefaultState);

        var snapshot = storage.Capture();

        Assert.Equal(0, snapshot.Bits);
        Assert.Empty(snapshot.Words);
        Assert.Equal(0, snapshot.EntryCount);
        Assert.Empty(snapshot.Entries);
        Assert.Same(BuiltinBlocks.Air.DefaultState, snapshot.Get(Chunk.Volume - 1));
        storage.Set(37, BuiltinBlocks.Stone.DefaultState);
        Assert.Equal(4, storage.Capture().Bits);
        Assert.Same(BuiltinBlocks.Air.DefaultState, storage.Get(36));
        Assert.Same(BuiltinBlocks.Stone.DefaultState, storage.Get(37));
    }

    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void LocalIndicesRoundTripAcrossWordBoundariesAndLastSlot(int bits)
    {
        var count = (1 << (bits - 1)) + 1;
        var states = new Block(BlockProperty.CreateInteger("variant", 0, count - 1)).StateDefinition.States;
        var storage = new BlockStateStorage(states[0]);
        for (var i = 0; i < Chunk.Volume; i++)
            storage.Set(i, states[i % count]);

        var snapshot = storage.Capture();

        Assert.Equal(bits, snapshot.Bits);
        Assert.Equal((Chunk.Volume + 64 / bits - 1) / (64 / bits), snapshot.WordCount);
        for (var i = 0; i < Chunk.Volume; i++)
            Assert.Same(states[i % count], snapshot.Get(i));
    }

    [Fact]
    public void GrowthCompactsHistoricalEntriesWithoutUndoingTheNewWidth()
    {
        var states = new Block(BlockProperty.CreateInteger("variant", 0, 31)).StateDefinition.States;
        var storage = new BlockStateStorage(states[0]);
        for (var i = 1; i < 16; i++)
            storage.Set(0, states[i]);
        storage.Set(0, states[16]);

        var snapshot = storage.Capture();

        Assert.Equal(5, snapshot.Bits);
        Assert.Equal(3, snapshot.EntryCount);
        Assert.Same(states[16], snapshot.Get(0));
        Assert.Same(states[0], snapshot.Get(Chunk.Volume - 1));
        storage.Set(0, states[15]);
        Assert.Same(states[15], storage.Get(0));
        Assert.Same(states[16], snapshot.Get(0));
    }

    [Fact]
    public void SnapshotAndImportedWritableStorageOwnIndependentArrays()
    {
        var states = new Block(BlockProperty.CreateInteger("variant", 0, 31)).StateDefinition.States;
        var storage = new BlockStateStorage(states[0]);
        for (var i = 0; i < states.Count; i++)
            storage.Set(i, states[i]);
        var snapshot = storage.Capture();
        var imported = new BlockStateStorage(snapshot);

        storage.Set(3, states[4]);
        imported.Set(4, states[5]);

        Assert.Same(states[3], snapshot.Get(3));
        Assert.Same(states[4], snapshot.Get(4));
        Assert.Same(states[3], imported.Get(3));
        Assert.Same(states[4], storage.Get(4));
    }

    [Fact]
    public void FullLocalPaletteConvertsToBoundGlobalStateIds()
    {
        TestRegistryBootstrap.Manager.AllocateIdTables();
        BlockStateIds.Build();
        var states = TestRegistryBootstrap.PaletteBlock.StateDefinition.States;
        var storage = new BlockStateStorage(states[0]);
        for (var i = 0; i < Chunk.Volume; i++)
            storage.Set(i, states[i % states.Count]);

        var snapshot = storage.Capture();

        Assert.Equal(BlockStateIds.Bits, snapshot.Bits);
        Assert.True(snapshot.Bits > 8);
        Assert.Equal(0, snapshot.EntryCount);
        Assert.Empty(snapshot.Entries);
        for (var i = 0; i < Chunk.Volume; i++)
            Assert.Same(states[i % states.Count], snapshot.Get(i));
        var chunk = new Chunk(default);
        chunk.SetBlock(default, BuiltinBlocks.Stone.DefaultState);
        chunk.ReplaceBlocks(snapshot);
        Assert.Same(states[^1], chunk.GetBlock(new BlockPos(15, 15, 15)));
        storage.Set(Chunk.Volume - 1, states[0]);
        Assert.Same(states[^1], snapshot.Get(Chunk.Volume - 1));
    }

    [Fact]
    public void ChunkCodecPreservesPackedWordsAndUnreferencedLocalPaletteEntries()
    {
        var chunk = new Chunk(new ChunkPos(2, -3, 5));
        var origin = new BlockPos(2 * Chunk.SizeX, -3 * Chunk.SizeY, 5 * Chunk.SizeZ);
        var states = TestRegistryBootstrap.PaletteBlock.StateDefinition.States;
        chunk.SetBlock(origin, states[0]);
        for (var variant = 1; variant < 8; variant++)
            chunk.SetBlock(origin.Offset(variant - 1, 0, 1), states[variant]);
        chunk.SetBlock(origin.Offset(15, 0, 0), states[7]);
        chunk.SetBlock(origin.Offset(1, 0, 1), BuiltinBlocks.Air.DefaultState);

        var snapshot = chunk.CaptureBlocks();
        Assert.Equal(0x8000_0000_0000_0001UL, snapshot.Words[0]);
        Assert.Same(states[2], snapshot.Entries[3]);

        var json = JsonDataSerializer.Serialize(Chunk.Codec, chunk);
        var binary = MessagePackDataSerializer.Serialize(Chunk.Codec, chunk);
        var fromJson = JsonDataSerializer.Deserialize(Chunk.Codec, json);
        var fromBinary = MessagePackDataSerializer.Deserialize(Chunk.Codec, binary);
        var jsonToBinary = MessagePackDataSerializer.Deserialize(Chunk.Codec,
            MessagePackDataSerializer.Serialize(Chunk.Codec, fromJson));
        var binaryToJson = JsonDataSerializer.Deserialize(Chunk.Codec, JsonDataSerializer.Serialize(Chunk.Codec, fromBinary));

        AssertSameLocalChunk(chunk.Position, snapshot, jsonToBinary);
        AssertSameLocalChunk(chunk.Position, snapshot, binaryToJson);
    }

    [Fact]
    public void VersionedChunkCodecReturnsAChunkAfterSessionIdsChange()
    {
        TestRegistryBootstrap.Manager.AllocateIdTables();
        BlockStateIds.Build();
        var original = BuiltinIdTables.Block.ExportMapping();
        var block = TestRegistryBootstrap.PaletteBlock;
        var states = block.StateDefinition.States;
        var chunk = new Chunk(default);
        var expected = new BlockState[Chunk.Volume];
        for (var index = 0; index < expected.Length; index++)
        {
            var state = states[index % states.Count];
            var position = new BlockPos(index & Chunk.MaskX, index >> (Chunk.BitsX + Chunk.BitsZ),
                (index >> Chunk.BitsX) & Chunk.MaskZ);
            chunk.SetBlock(position, state);
            expected[index] = state;
        }

        Assert.True(chunk.CaptureBlocks().Bits > 8);
        var oldId = BlockStateIds.GetId(expected[0]);
        var bytes = MessagePackDataSerializer.Serialize(Chunk.VersionedCodec, chunk);
        using var reader = new MessagePackReader(bytes);
        Assert.Equal(2, reader.ReadArrayHeader());
        Assert.Equal(Chunk.VersionedCodec.CurrentVersion, reader.ReadInt32());
        reader.ReadMapHeader();
        reader.Skip();
        reader.Skip();
        reader.Skip();
        var paletteCount = reader.ReadArrayHeader();
        Assert.Equal(states.Count, paletteCount);
        for (var index = 0; index < paletteCount; index++)
            reader.Skip();
        Assert.Equal("bits", reader.ReadString());
        Assert.Equal(9, reader.ReadInt32());
        var paletteKey = BuiltinRegistries.Block.GetKey(block);
        var stoneKey = BuiltinRegistries.Block.GetKey(BuiltinBlocks.Stone);

        try
        {
            BuiltinIdTables.Block.Bind(new RegistryIdMapping(original.RegistryKey, [stoneKey, paletteKey]));
            BlockStateIds.Build();
            var currentId = BlockStateIds.GetId(expected[0]);
            Assert.NotEqual(oldId, currentId);
            Assert.NotEqual(0, currentId);

            Chunk restored = MessagePackDataSerializer.Deserialize(Chunk.VersionedCodec, bytes);
            var snapshot = restored.CaptureBlocks();

            Assert.Equal(BlockStateIds.Bits, snapshot.Bits);
            for (var index = 0; index < expected.Length; index++)
                Assert.Same(expected[index], snapshot.Get(index));
        }
        finally
        {
            BuiltinIdTables.Block.Bind(original);
            BlockStateIds.Build();
        }
    }

    [Theory]
    [InlineData(256)]
    [InlineData(257)]
    public void WideRecordNeedsSessionIdsOnlyIfItUsesMoreStatesThanALocalPaletteCanStore(int stateCount)
    {
        TestRegistryBootstrap.Manager.AllocateIdTables();
        BlockStateIds.Build();
        var original = BuiltinIdTables.Block.ExportMapping();
        var states = TestRegistryBootstrap.PaletteBlock.StateDefinition.States;
        var palette = states.Take(stateCount).ToArray();
        var words = new ulong[PackedBlockStates.WordCount(9)];
        for (var index = 0; index < stateCount; index++)
            PackedBlockStates.Set(words, 9, index, index);

        var bytes = EncodeChunkInput(palette, 9, words);
        var air = BuiltinRegistries.Block.GetKey(BuiltinBlocks.Air);
        try
        {
            BuiltinIdTables.Block.Bind(new RegistryIdMapping(original.RegistryKey, [air]));
            BlockStateIds.Build();

            if (stateCount == 257)
            {
                var error = Assert.Throws<DataFormatException>(() => MessagePackDataSerializer.Deserialize(Chunk.Codec, bytes));
                Assert.Contains("session", error.Message);
            }
            else
            {
                var restored = MessagePackDataSerializer.Deserialize(Chunk.Codec, bytes);
                Assert.Same(states[255], restored.GetBlock(new BlockPos(15, 0, 15)));
            }
        }
        finally
        {
            BuiltinIdTables.Block.Bind(original);
            BlockStateIds.Build();
        }
    }

    [Fact]
    public void ChunkRestoreRejectsDuplicateStatesBeforeTheyCanChangeIndexMeaning()
    {
        var air = BuiltinBlocks.Air.DefaultState;
        var stone = BuiltinBlocks.Stone.DefaultState;
        var words = new ulong[PackedBlockStates.WordCount(4)];
        words[0] = 1;
        var bytes = EncodeChunkInput([air, air, stone], 4, words);

        var error = Assert.Throws<DataFormatException>(() => MessagePackDataSerializer.Deserialize(Chunk.Codec, bytes));

        Assert.Contains("duplicate", error.Message);
    }

    [Theory]
    [InlineData(0, "word count")]
    [InlineData(256, "index 2")]
    public void ChunkRestoreRejectsAnInvalidPackedLayout(int wordCount, string reason)
    {
        var air = BuiltinBlocks.Air.DefaultState;
        var stone = BuiltinBlocks.Stone.DefaultState;
        var words = new ulong[wordCount];
        if (wordCount != 0)
            words[0] = 2;
        var bytes = EncodeChunkInput([air, stone], 4, words);

        var error = Assert.Throws<DataFormatException>(() => MessagePackDataSerializer.Deserialize(Chunk.Codec, bytes));

        Assert.Contains(reason, error.Message);
    }

    [Theory]
    [InlineData("""{"bits":0,"bits":4}""", "$[\"bits\"]", "Duplicate field")]
    [InlineData("""{"unknown":0}""", "$[\"unknown\"]", "Unknown field")]
    [InlineData("""{"position":{"x":0,"y":0,"z":0},"palette":[],"bits":0}""", "$[\"words\"]", "Missing required field")]
    [InlineData("""{"words":[true]}""", "$[\"words\"][0]", "Expected Number")]
    public void ChunkCodecReportsTheFieldPathOfInvalidRecords(string json, string path, string reason)
    {
        var error = Assert.Throws<DataFormatException>(() => JsonDataSerializer.Deserialize(Chunk.Codec, json));

        Assert.Equal(path, error.Path);
        Assert.Contains(reason, error.Message);
    }

    private static void AssertSameLocalChunk(ChunkPos position, BlockStateSnapshot expected, Chunk chunk)
    {
        var actual = chunk.CaptureBlocks();
        Assert.Equal(position, chunk.Position);
        Assert.Equal(expected.Bits, actual.Bits);
        Assert.Equal(expected.Words, actual.Words);
        Assert.Equal(expected.Entries, actual.Entries);
    }

    private static ReadOnlyMemory<byte> EncodeChunkInput(BlockState[] palette, int bits, ulong[] words)
    {
        var output = new ArrayBufferWriter<byte>();
        var writer = new BufferWriterWriteBuffer(output);
        writer.WriteMapHeader(4);
        writer.WriteString("palette");
        writer.WriteArrayHeader(palette.Length);
        foreach (var state in palette)
            writer.WriteRaw(MessagePackDataSerializer.Serialize(BlockState.Codec, state));
        writer.WriteString("bits");
        writer.WriteInt32(bits);
        writer.WriteString("words");
        writer.WriteArrayHeader(words.Length);
        foreach (var word in words)
            writer.WriteUInt64(word);
        writer.WriteString("position");
        writer.WriteMapHeader(3);
        writer.WriteString("x");
        writer.WriteInt32(0);
        writer.WriteString("y");
        writer.WriteInt32(0);
        writer.WriteString("z");
        writer.WriteInt32(0);
        writer.Flush();
        return output.WrittenMemory;
    }
}
