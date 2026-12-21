using PanguEngine.Graphics;

namespace PanguEngine.UI;

/// <summary>Describes one layer of shadow outside or inside a region's border.</summary>
public readonly record struct BoxShadow
{
    /// <summary>Initializes a box shadow in logical pixels.</summary>
    /// <param name="offsetX">The horizontal offset, positive to the right.</param>
    /// <param name="offsetY">The vertical offset, positive downward.</param>
    /// <param name="blurRadius">The non-negative blur radius.</param>
    /// <param name="spreadRadius">The distance by which the shadow expands before blurring.</param>
    /// <param name="color">The shadow color, or null to use the foreground color.</param>
    /// <param name="inset">Whether to cast the shadow inside the border.</param>
    /// <exception cref="ArgumentOutOfRangeException">A length is not finite or the blur radius is negative.</exception>
    public BoxShadow(double offsetX, double offsetY, double blurRadius = 0, double spreadRadius = 0,
        Color? color = null, bool inset = false)
    {
        if (!double.IsFinite(offsetX))
            throw new ArgumentOutOfRangeException(nameof(offsetX), "The horizontal offset must be finite.");
        if (!double.IsFinite(offsetY))
            throw new ArgumentOutOfRangeException(nameof(offsetY), "The vertical offset must be finite.");
        if (!double.IsFinite(blurRadius) || blurRadius < 0)
            throw new ArgumentOutOfRangeException(nameof(blurRadius), "The blur radius must be finite and non-negative.");
        if (!double.IsFinite(spreadRadius))
            throw new ArgumentOutOfRangeException(nameof(spreadRadius), "The spread radius must be finite.");
        OffsetX = offsetX;
        OffsetY = offsetY;
        BlurRadius = blurRadius;
        SpreadRadius = spreadRadius;
        Color = color;
        Inset = inset;
    }

    /// <summary>Gets the horizontal offset in logical pixels.</summary>
    public double OffsetX { get; }
    /// <summary>Gets the vertical offset in logical pixels.</summary>
    public double OffsetY { get; }
    /// <summary>Gets the blur radius in logical pixels.</summary>
    public double BlurRadius { get; }
    /// <summary>Gets the spread in logical pixels. Negative values shrink the shadow.</summary>
    public double SpreadRadius { get; }
    /// <summary>Gets the shadow color, or null for the current foreground color.</summary>
    public Color? Color { get; }
    /// <summary>Gets whether the shadow is cast inside the border.</summary>
    public bool Inset { get; }
}
