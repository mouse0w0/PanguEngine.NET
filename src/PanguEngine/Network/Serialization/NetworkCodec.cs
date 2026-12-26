namespace PanguEngine.Network.Serialization;

/// <summary>Pairs the reader and writer for one complete value in a network payload.</summary>
/// <typeparam name="TValue">The value represented on the wire.</typeparam>
/// <remarks>Shared codecs must not retain per-message or per-connection state.</remarks>
public sealed class NetworkCodec<TValue>
{
    /// <summary>Reads one value, reporting malformed input with an invalid-data exception.</summary>
    /// <param name="reader">The source of the value.</param>
    /// <returns>The decoded value.</returns>
    public delegate TValue Decoder(ref Reader reader);

    /// <summary>Writes one value in the format expected by the corresponding decoder.</summary>
    /// <param name="writer">The destination for the value.</param>
    /// <param name="value">The value to encode.</param>
    public delegate void Encoder(ref Writer writer, TValue value);

    private readonly Decoder _decode;
    private readonly Encoder _encode;

    /// <summary>Defines a network representation for a complete value.</summary>
    /// <param name="decode">Reads the representation.</param>
    /// <param name="encode">Writes the same representation.</param>
    public NetworkCodec(Decoder decode, Encoder encode)
    {
        _decode = decode;
        _encode = encode;
    }

    /// <summary>Reads one value and advances the reader.</summary>
    /// <param name="reader">The payload at the start of the value.</param>
    /// <returns>The decoded value.</returns>
    public TValue Decode(ref Reader reader) => _decode(ref reader);

    /// <summary>Appends one value to the payload.</summary>
    /// <param name="writer">The destination for the value.</param>
    /// <param name="value">The value to encode.</param>
    public void Encode(ref Writer writer, TValue value) => _encode(ref writer, value);
}
