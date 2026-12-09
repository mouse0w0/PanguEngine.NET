namespace PanguEngine.Graphics;

/// <summary>
/// Describes color blending state for a graphics pipeline.
/// </summary>
public readonly record struct ColorBlendDescription
{
    public ColorBlendDescription()
    {
    }

    /// <summary>
    /// Whether additive blending with the specified factors is enabled.
    /// </summary>
    public bool Enabled { get; init; }

    /// <summary>The factor applied to source color.</summary>
    public ColorBlendFactor SourceColorFactor { get; init; } = ColorBlendFactor.One;

    /// <summary>The factor applied to destination color.</summary>
    public ColorBlendFactor DestinationColorFactor { get; init; } = ColorBlendFactor.Zero;

    /// <summary>The factor applied to source alpha.</summary>
    public ColorBlendFactor SourceAlphaFactor { get; init; } = ColorBlendFactor.One;

    /// <summary>The factor applied to destination alpha.</summary>
    public ColorBlendFactor DestinationAlphaFactor { get; init; } = ColorBlendFactor.Zero;

    /// <summary>Gets standard blending for straight-alpha source colors.</summary>
    public static ColorBlendDescription Alpha => new()
    {
        Enabled = true,
        SourceColorFactor = ColorBlendFactor.SourceAlpha,
        DestinationColorFactor = ColorBlendFactor.OneMinusSourceAlpha,
        SourceAlphaFactor = ColorBlendFactor.One,
        DestinationAlphaFactor = ColorBlendFactor.OneMinusSourceAlpha
    };
}