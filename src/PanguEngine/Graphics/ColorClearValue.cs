namespace PanguEngine.Graphics;

/// <summary>Specifies a floating-point, signed integer or unsigned integer color attachment clear value.</summary>
/// <remarks>
/// The numeric type must match the attachment. Only channels present in the format are used, and
/// their integer values must fit the channel widths. The default value is transparent floating-point black.
/// </remarks>
public readonly record struct ColorClearValue
{
    private ColorClearValue(TextureValueType valueType, uint rBits, uint gBits, uint bBits, uint aBits)
    {
        ValueType = valueType;
        RBits = rBits;
        GBits = gBits;
        BBits = bBits;
        ABits = aBits;
    }

    private TextureValueType ValueType { get; }
    internal uint RBits { get; }
    internal uint GBits { get; }
    internal uint BBits { get; }
    internal uint ABits { get; }

    /// <summary>Creates a linear clear color for floating-point, normalized and sRGB attachments.</summary>
    public static ColorClearValue FromColor(Color color) => new(TextureValueType.Float,
        BitConverter.SingleToUInt32Bits(color.R), BitConverter.SingleToUInt32Bits(color.G),
        BitConverter.SingleToUInt32Bits(color.B), BitConverter.SingleToUInt32Bits(color.A));

    /// <summary>Creates a signed integer clear value in RGBA order. Omitted channels are zero.</summary>
    public static ColorClearValue FromInt(int r, int g = 0, int b = 0, int a = 0) => new(TextureValueType.Int,
        unchecked((uint)r), unchecked((uint)g), unchecked((uint)b), unchecked((uint)a));

    /// <summary>Creates an unsigned integer clear value in RGBA order. Omitted channels are zero.</summary>
    public static ColorClearValue FromUInt(uint r, uint g = 0, uint b = 0, uint a = 0) =>
        new(TextureValueType.UInt, r, g, b, a);

    /// <summary>Converts a linear color to a floating-point clear value.</summary>
    public static implicit operator ColorClearValue(Color color) => FromColor(color);

    internal void Validate(TextureFormat format)
    {
        var info = TextureFormatInfo.Get(format);
        if (ValueType != info.ValueType)
            throw new ArgumentException($"A {ValueType} clear value cannot be used with '{format}'.");
        if (ValueType == TextureValueType.Float || info.ChannelBits == 32)
            return;

        var signed = ValueType == TextureValueType.Int;
        var limit = 1 << (signed ? info.ChannelBits - 1 : info.ChannelBits);
        var minimum = signed ? -limit : 0;
        ReadOnlySpan<uint> channels = [RBits, GBits, BBits, ABits];
        for (var i = 0; i < info.ChannelCount; i++)
        {
            long value = signed ? unchecked((int)channels[i]) : channels[i];
            if (value < minimum || value >= limit)
                throw new ArgumentOutOfRangeException(nameof(channels), value,
                    $"Clear value for channel {i} is outside the range of '{format}'.");
        }
    }
}