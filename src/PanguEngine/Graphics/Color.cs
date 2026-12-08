namespace PanguEngine.Graphics;

/// <summary>
/// Represents a non-premultiplied linear sRGB color with linear alpha coverage.
/// </summary>
public readonly partial record struct Color
{
    private Color(float r, float g, float b, float a)
    {
        R = r;
        G = g;
        B = b;
        A = a;
    }

    /// <summary>Gets the linear red channel.</summary>
    public float R { get; }

    /// <summary>Gets the linear green channel.</summary>
    public float G { get; }

    /// <summary>Gets the linear blue channel.</summary>
    public float B { get; }

    /// <summary>Gets the linear alpha coverage.</summary>
    public float A { get; }

    /// <summary>Creates a color from linear RGB channels and alpha coverage without clamping.</summary>
    /// <param name="r">The linear red channel.</param>
    /// <param name="g">The linear green channel.</param>
    /// <param name="b">The linear blue channel.</param>
    /// <param name="a">The linear alpha coverage.</param>
    /// <returns>The color with the supplied linear channels.</returns>
    public static Color FromLinear(float r, float g, float b, float a = 1) => new(r, g, b, a);

    /// <summary>Creates a linear color from normalized sRGB channels and linear alpha coverage.</summary>
    /// <param name="r">The normalized sRGB red channel.</param>
    /// <param name="g">The normalized sRGB green channel.</param>
    /// <param name="b">The normalized sRGB blue channel.</param>
    /// <param name="a">The linear alpha coverage.</param>
    /// <returns>The color with decoded RGB channels and the supplied alpha coverage.</returns>
    public static Color FromSrgb(float r, float g, float b, float a = 1) =>
        new(SrgbToLinear(r), SrgbToLinear(g), SrgbToLinear(b), a);

    /// <summary>Creates a linear color from sRGB bytes and an alpha coverage byte.</summary>
    /// <param name="r">The sRGB red channel from zero to 255.</param>
    /// <param name="g">The sRGB green channel from zero to 255.</param>
    /// <param name="b">The sRGB blue channel from zero to 255.</param>
    /// <param name="a">The alpha coverage from zero to 255.</param>
    /// <returns>The color with decoded RGB channels and normalized alpha coverage.</returns>
    public static Color FromSrgbBytes(byte r, byte g, byte b, byte a = byte.MaxValue) =>
        FromSrgb(r / 255f, g / 255f, b / 255f, a / 255f);

    internal static float SrgbToLinear(float channel) => channel <= 0.04045f
        ? channel / 12.92f
        : MathF.Pow((channel + 0.055f) / 1.055f, 2.4f);
}