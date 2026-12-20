using Silk.NET.Maths;

namespace PanguEngine.World.Blocks;

/// <summary>
/// Describes the light behavior of one block state.
/// </summary>
public readonly record struct BlockLightProperties(
    bool AllowsSkyLight,
    bool AllowsBlockLight,
    byte EmissionRed,
    byte EmissionGreen,
    byte EmissionBlue)
{
    public byte EmissionRed { get; } = CheckLevel(EmissionRed, nameof(EmissionRed));
    public byte EmissionGreen { get; } = CheckLevel(EmissionGreen, nameof(EmissionGreen));
    public byte EmissionBlue { get; } = CheckLevel(EmissionBlue, nameof(EmissionBlue));

    private static byte CheckLevel(byte level, string name) =>
        level <= 15 ? level : throw new ArgumentOutOfRangeException(name, level, "Light levels must be in 0..15.");

    /// <summary>The default opaque, non-emitting block properties.</summary>
    public static BlockLightProperties Opaque { get; } = new(false, false, 0, 0, 0);

    /// <summary>The transparent, non-emitting block properties.</summary>
    public static BlockLightProperties Transparent { get; } = new(true, true, 0, 0, 0);

    /// <summary>Returns the packed RGB emission value.</summary>
    public Vector3D<float> Emission => new(EmissionRed / 15f, EmissionGreen / 15f, EmissionBlue / 15f);
}