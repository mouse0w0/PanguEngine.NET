using System.Buffers;
using System.Text;
using System.Text.Json;

namespace PanguEngine.Serialization;

/// <summary>Reads and writes one value as JSON text using the supplied codec.</summary>
public static class JsonDataSerializer
{
    /// <summary>Encodes a value into a JSON string.</summary>
    public static string Serialize<T>(Codec<T> codec, T value)
    {
        var output = new ArrayBufferWriter<byte>();
        using var jsonWriter = new Utf8JsonWriter(output, new JsonWriterOptions { MaxDepth = SerializationDefaults.MaxContainerDepth });
        var writer = new JsonDataWriter(jsonWriter);
        codec.Encode(ref writer, value);
        jsonWriter.Flush();
        return Encoding.UTF8.GetString(output.WrittenSpan);
    }

    /// <summary>Decodes exactly one value from a JSON string.</summary>
    public static T Deserialize<T>(Codec<T> codec, string input)
    {
        var utf8 = Encoding.UTF8.GetBytes(input);
        var reader = new JsonDataReader(utf8);
        var value = DecodeErrors.Read(codec, ref reader);
        reader.EnsureEnd();
        return value;
    }
}
