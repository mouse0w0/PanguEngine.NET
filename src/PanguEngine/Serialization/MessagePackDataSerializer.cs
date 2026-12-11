using System.Buffers;

namespace PanguEngine.Serialization;

/// <summary>Reads and writes one value as MessagePack using the supplied codec.</summary>
public static class MessagePackDataSerializer
{
    /// <summary>Encodes a value into a new byte array.</summary>
    public static byte[] Serialize<T>(Codec<T> codec, T value)
    {
        var output = new ArrayBufferWriter<byte>();
        var writer = new MessagePackDataWriter(output);
        codec.Encode(ref writer, value);
        writer.Flush();
        return output.WrittenSpan.ToArray();
    }

    /// <summary>Decodes exactly one value from complete binary input.</summary>
    public static T Deserialize<T>(Codec<T> codec, ReadOnlyMemory<byte> input)
    {
        var reader = new MessagePackDataReader(input);
        var value = DecodeErrors.Read(codec, ref reader);
        reader.EnsureEnd();
        return value;
    }
}
