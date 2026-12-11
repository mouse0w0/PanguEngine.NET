using System.Text;
using System.Text.Json;
using MessagePack;

namespace PanguEngine.Serialization;

/// <summary>Reports a value that cannot be read according to its format or codec.</summary>
public sealed class DataFormatException : FormatException
{
    private readonly string _reason;

    /// <summary>Reports an invalid value at the current decoding position.</summary>
    public DataFormatException(string reason, Exception? innerException = null)
        : this(reason, "$", innerException)
    {
    }

    private DataFormatException(string reason, string path, Exception? innerException)
        : base($"{path}: {reason}", innerException)
    {
        _reason = reason;
        Path = path;
    }

    /// <summary>The path from the root value to the failure.</summary>
    public string Path { get; }

    internal DataFormatException AtField(string name) => At($"[{JsonSerializer.Serialize(name)}]");

    internal DataFormatException AtIndex(int index) => At($"[{index}]");

    internal DataFormatException WithContext(string context) => new($"{context}: {_reason}", Path, InnerException);

    private DataFormatException At(string segment) => new(_reason, "$" + segment + Path[1..], InnerException);
}

internal static class DecodeErrors
{
    internal static bool IsInputError(Exception exception) =>
        exception is JsonException or MessagePackSerializationException or EndOfStreamException or OverflowException or
            DecoderFallbackException or FormatException and not DataFormatException;

    internal static T Read<T, TReader>(Codec<T> codec, ref TReader reader)
        where TReader : IDataReader, allows ref struct
    {
        try
        {
            return codec.Decode(ref reader);
        }
        catch (Exception exception) when (IsInputError(exception))
        {
            throw new DataFormatException(exception.Message, exception);
        }
    }
}
