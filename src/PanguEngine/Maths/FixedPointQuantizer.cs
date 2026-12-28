namespace PanguEngine.Maths;

/// <summary>Converts double-precision values to fixed-point units and relative changes at a shared scale.</summary>
/// <remarks>
/// The scaled value is rounded to the nearest integer, with ties going to the even integer.
/// Accepted integers have magnitude at most 2^53 - 1 and retain their value after a round trip
/// through double precision. Instances are immutable and can be shared.
/// </remarks>
public sealed class FixedPointQuantizer
{
    private const long Limit = (1L << 53) - 1;
    private readonly bool _binaryScale;

    /// <summary>Creates a quantizer with the specified number of steps per unit.</summary>
    /// <param name="scale">The positive number of steps per unit.</param>
    /// <exception cref="ArgumentOutOfRangeException">The scale is zero or negative.</exception>
    public FixedPointQuantizer(int scale)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(scale);
        Scale = scale;
        _binaryScale = (scale & (scale - 1)) == 0;
    }

    /// <summary>The number of fixed-point steps per unit.</summary>
    public int Scale { get; }

    /// <summary>Rounds a bounded value to signed 32-bit units.</summary>
    internal int QuantizeInt32(double value) => checked((int)Round(value));

    /// <summary>Rounds a value to a stable fixed-point integer.</summary>
    /// <param name="value">The value to quantize.</param>
    /// <param name="units">The signed number of steps from zero on success.</param>
    /// <returns>Whether the value is finite and the rounded integer can be restored reliably.</returns>
    public bool TryQuantize(double value, out long units)
    {
        var rounded = Round(value);
        if (rounded >= -Limit && rounded <= Limit && CanRestore(rounded))
        {
            units = (long)rounded;
            return true;
        }

        units = 0;
        return false;
    }

    /// <summary>Restores a value that quantizes back to the supplied integer.</summary>
    /// <param name="units">The signed number of steps from zero.</param>
    /// <param name="value">The restored value on success.</param>
    /// <returns>Whether the integer is in range and stable at this scale.</returns>
    public bool TryDequantize(long units, out double value)
    {
        if (units is >= -Limit and <= Limit && CanRestore(units))
        {
            value = (double)units / Scale;
            return true;
        }

        value = 0;
        return false;
    }

    /// <summary>Finds the signed difference between two independently quantized values.</summary>
    /// <param name="start">The starting value.</param>
    /// <param name="value">The target value.</param>
    /// <param name="delta">The change in fixed-point steps on success.</param>
    /// <param name="hasError">Whether restoring the target would change its value on success.</param>
    /// <returns>Whether both endpoints are representable and the change fits in a signed 32-bit integer.</returns>
    public bool TryGetDelta(double start, double value, out int delta, out bool hasError)
    {
        delta = 0;
        hasError = false;
        if (!TryQuantize(start, out var a) || !TryQuantize(value, out var b))
            return false;
        var difference = b - a;
        if (difference is < int.MinValue or > int.MaxValue)
            return false;
        delta = (int)difference;
        hasError = _binaryScale ? value * Scale != b : (double)b / Scale != value;
        return true;
    }

    /// <summary>Restores the target of a relative change from a quantized starting value.</summary>
    /// <param name="start">The original or previously restored starting value.</param>
    /// <param name="delta">The change in fixed-point steps.</param>
    /// <param name="value">The restored target on success.</param>
    /// <returns>Whether both endpoints have stable fixed-point representations.</returns>
    public bool TryApplyDelta(double start, int delta, out double value)
    {
        value = 0;
        return TryQuantize(start, out var units) && TryDequantize(units + delta, out value);
    }

    private double Round(double value) => Math.Round(value * Scale, MidpointRounding.ToEven);

    private bool CanRestore(double units) =>
        _binaryScale || Math.Round(units / Scale * Scale, MidpointRounding.ToEven) == units;
}
