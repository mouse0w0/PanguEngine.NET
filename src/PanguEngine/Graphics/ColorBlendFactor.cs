namespace PanguEngine.Graphics;

/// <summary>Specifies a factor used by additive color or alpha blending.</summary>
public enum ColorBlendFactor
{
    /// <summary>Multiplies the contribution by zero.</summary>
    Zero,

    /// <summary>Preserves the contribution.</summary>
    One,

    /// <summary>Uses the source alpha component.</summary>
    SourceAlpha,

    /// <summary>Uses one minus the source alpha component.</summary>
    OneMinusSourceAlpha,

    /// <summary>Uses one minus each source color component.</summary>
    OneMinusSourceColor
}