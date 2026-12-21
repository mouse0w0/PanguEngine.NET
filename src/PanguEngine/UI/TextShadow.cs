using PanguEngine.Graphics;

namespace PanguEngine.UI;

/// <summary>Describes one layer of shadow behind a text layout.</summary>
public readonly record struct TextShadow
{
    /// <summary>Initializes a text shadow in logical pixels.</summary>
    /// <param name="offsetX">The horizontal offset, positive to the right.</param>
    /// <param name="offsetY">The vertical offset, positive downward.</param>
    /// <param name="blurRadius">The non-negative blur radius.</param>
    /// <param name="color">The shadow color, or null to use the foreground color.</param>
    /// <exception cref="ArgumentOutOfRangeException">A length is not finite or the blur radius is negative.</exception>
    public TextShadow(double offsetX, double offsetY, double blurRadius = 0, Color? color = null)
    {
        if (!double.IsFinite(offsetX))
            throw new ArgumentOutOfRangeException(nameof(offsetX), "The horizontal offset must be finite.");
        if (!double.IsFinite(offsetY))
            throw new ArgumentOutOfRangeException(nameof(offsetY), "The vertical offset must be finite.");
        if (!double.IsFinite(blurRadius) || blurRadius < 0)
            throw new ArgumentOutOfRangeException(nameof(blurRadius), "The blur radius must be finite and non-negative.");
        OffsetX = offsetX;
        OffsetY = offsetY;
        BlurRadius = blurRadius;
        Color = color;
    }

    /// <summary>Gets the horizontal offset in logical pixels.</summary>
    public double OffsetX { get; }
    /// <summary>Gets the vertical offset in logical pixels.</summary>
    public double OffsetY { get; }
    /// <summary>Gets the blur radius in logical pixels.</summary>
    public double BlurRadius { get; }
    /// <summary>Gets the shadow color, or null for the current foreground color.</summary>
    public Color? Color { get; }
}
