using System.Numerics;
using PanguEngine.Serialization;
using PanguEngine.World.Blocks;

namespace PanguEngine.World.Chunking;

internal sealed class ChunkCodec : Codec<Chunk>
{
    private static readonly Codec<BlockState[]> PaletteCodec = Codecs.ArrayOf(BlockState.Codec);
    private static readonly Codec<ulong[]> WordsCodec = Codecs.ArrayOf(Codecs.UInt64);

    internal static Codec<Chunk> Instance { get; } = new ChunkCodec();
    internal static VersionedCodec<Chunk> Versioned { get; } = Codecs.Versioned(1, Instance);

    public override void Encode<TWriter>(ref TWriter writer, Chunk value)
    {
        var snapshot = value.CaptureBlocks();
        var palette = snapshot.Entries;
        var bits = snapshot.Bits;
        var words = snapshot.Words;
        if (bits == 0)
            palette = [snapshot.SingleState!];
        else if (bits > 8)
            CaptureGlobalPalette(snapshot, out palette, out bits, out words);

        writer.BeginMap(4);
        writer.WriteKey("position");
        ChunkPos.Codec.Encode(ref writer, value.Position);
        writer.WriteKey("palette");
        PaletteCodec.Encode(ref writer, palette);
        writer.WriteKey("bits");
        writer.WriteInt32(bits);
        writer.WriteKey("words");
        WordsCodec.Encode(ref writer, words);
        writer.EndMap();
    }

    public override Chunk Decode<TReader>(ref TReader reader)
    {
        ChunkPos? position = null;
        BlockState[]? palette = null;
        int? bits = null;
        ulong[]? words = null;
        var count = reader.BeginMap();
        for (var index = 0; reader.HasMapEntry(count, index); index++)
        {
            var field = reader.ReadKey();
            try
            {
                switch (field)
                {
                    case "position" when position is null:
                        position = DecodeErrors.Read(ChunkPos.Codec, ref reader);
                        break;
                    case "palette" when palette is null:
                        palette = DecodeErrors.Read(PaletteCodec, ref reader);
                        break;
                    case "bits" when bits is null:
                        bits = DecodeErrors.Read(Codecs.Int32, ref reader);
                        break;
                    case "words" when words is null:
                        words = DecodeErrors.Read(WordsCodec, ref reader);
                        break;
                    case "position" or "palette" or "bits" or "words":
                        throw new DataFormatException($"Duplicate field '{field}'.");
                    default:
                        throw new DataFormatException($"Unknown field '{field}'.");
                }
            }
            catch (DataFormatException exception)
            {
                throw exception.AtField(field);
            }
        }
        reader.EndMap();

        return Restore(
            position ?? throw MissingField("position"),
            palette ?? throw MissingField("palette"),
            bits ?? throw MissingField("bits"),
            words ?? throw MissingField("words"));
    }

    private static DataFormatException MissingField(string name) =>
        new DataFormatException($"Missing required field '{name}'.").AtField(name);

    private static Chunk Restore(ChunkPos position, BlockState[] palette, int bits, ulong[] words)
    {
        ValidateLayout(position, palette, bits, words);
        var seen = new HashSet<BlockState>(ReferenceEqualityComparer.Instance);
        for (var index = 0; index < palette.Length; index++)
        {
            if (!seen.Add(palette[index]))
                throw new DataFormatException($"Chunk {position} has a duplicate palette state at index {index}.")
                    .AtIndex(index).AtField("palette");
        }

        var chunk = new Chunk(position);
        if (bits == 0)
            chunk.ReplaceBlocks(new BlockStateSnapshot(0, palette[0], [], 0, []));
        else if (bits <= 8)
            chunk.ReplaceBlocks(new BlockStateSnapshot(bits, null, palette, palette.Length, words));
        else
            RestoreWidePalette(chunk, palette, bits, words);

        return chunk;
    }

    private static void CaptureGlobalPalette(BlockStateSnapshot snapshot, out BlockState[] entries, out int bits,
        out ulong[] words)
    {
        var indices = new Dictionary<BlockState, int>(ReferenceEqualityComparer.Instance);
        var palette = new List<BlockState>();
        for (var index = 0; index < Chunk.Volume; index++)
        {
            var state = snapshot.Get(index);
            if (indices.TryAdd(state, palette.Count))
                palette.Add(state);
        }

        bits = Math.Max(4, BitOperations.Log2((uint)Math.Max(1, palette.Count - 1)) + 1);
        words = new ulong[PackedBlockStates.WordCount(bits)];
        for (var index = 0; index < Chunk.Volume; index++)
            PackedBlockStates.Set(words, bits, index, indices[snapshot.Get(index)]);

        entries = palette.ToArray();
    }

    private static void ValidateLayout(ChunkPos position, BlockState[] palette, int bits, ulong[] words)
    {
        if (bits == 0)
        {
            if (palette.Length != 1)
                throw new DataFormatException($"Single-state chunk {position} must have one palette entry.").AtField("palette");
            if (words.Length != 0)
                throw new DataFormatException($"Single-state chunk {position} must have no words.").AtField("words");
            return;
        }

        if (bits is < 4 or > 12)
            throw new DataFormatException($"Chunk {position} has an invalid palette index width of {bits} bits.").AtField("bits");
        if (palette.Length == 0 || palette.Length > 1 << bits)
            throw new DataFormatException($"Chunk {position} has an invalid palette size for its index width.").AtField("palette");
        if (words.Length != PackedBlockStates.WordCount(bits))
            throw new DataFormatException($"Chunk {position} has an invalid word count for its index width.").AtField("words");

        for (var index = 0; index < Chunk.Volume; index++)
        {
            var paletteIndex = PackedBlockStates.Get(words, bits, index);
            if (paletteIndex >= palette.Length)
                throw new DataFormatException($"Chunk {position} has an unknown palette index {paletteIndex} at cell {index}.")
                    .AtIndex(index / (64 / bits)).AtField("words");
        }
    }

    private static void RestoreWidePalette(Chunk chunk, BlockState[] palette, int bits, ulong[] words)
    {
        var position = chunk.Position;
        if (BlockStateIds.Bits <= 8 && palette.Length > 256)
        {
            var usedIndices = new HashSet<int>();
            for (var index = 0; index < Chunk.Volume; index++)
            {
                if (usedIndices.Add(PackedBlockStates.Get(words, bits, index)) && usedIndices.Count > 256)
                    throw new DataFormatException($"The current session cannot represent the block states of chunk {position}.")
                        .AtField("palette");
            }
        }

        var firstState = palette[PackedBlockStates.Get(words, bits, 0)];
        chunk.ReplaceBlocks(new BlockStateSnapshot(0, firstState, [], 0, []));
        var origin = new BlockPos(position.X << Chunk.BitsX, position.Y << Chunk.BitsY, position.Z << Chunk.BitsZ);
        try
        {
            for (var index = 0; index < Chunk.Volume; index++)
            {
                var state = palette[PackedBlockStates.Get(words, bits, index)];
                var cell = origin.Offset(index & Chunk.MaskX, index >> (Chunk.BitsX + Chunk.BitsZ),
                    (index >> Chunk.BitsX) & Chunk.MaskZ);
                chunk.SetBlock(cell, state);
            }
        }
        catch (KeyNotFoundException exception)
        {
            throw new DataFormatException($"A state in chunk {position} has no current session identifier.", exception)
                .AtField("palette");
        }
    }
}
