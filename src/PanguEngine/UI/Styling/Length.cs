namespace PanguEngine.UI.Styling;

internal enum LengthUnit
{
    Px,
    Em,
    Rem,
    Percent,
    Auto,
    None
}

/// <summary>A length declaration in logical pixels, font units or percentage points.</summary>
public readonly record struct Length
{
    private Length(double value, LengthUnit unit)
    {
        if (!double.IsFinite(value))
            throw new ArgumentOutOfRangeException(nameof(value), "A length must be finite.");
        Value = value;
        Unit = unit;
    }

    internal double Value { get; }
    internal LengthUnit Unit { get; }

    /// <summary>Requests content or alignment based sizing.</summary>
    public static Length Auto => new(0, LengthUnit.Auto);

    /// <summary>Removes the upper size limit.</summary>
    public static Length None => new(0, LengthUnit.None);

    /// <summary>Creates a length in logical pixels.</summary>
    public static Length Px(double value) => new(value, LengthUnit.Px);

    /// <summary>Creates a length in inches.</summary>
    public static Length In(double value) => Px(value * 96);

    /// <summary>Creates a length in centimeters.</summary>
    public static Length Cm(double value) => Px(value * (96 / 2.54));

    /// <summary>Creates a length in millimeters.</summary>
    public static Length Mm(double value) => Px(value * (96 / 25.4));

    /// <summary>Creates a length in quarter millimeters.</summary>
    public static Length Q(double value) => Px(value * (96 / 101.6));

    /// <summary>Creates a length in points.</summary>
    public static Length Pt(double value) => Px(value * (96d / 72));

    /// <summary>Creates a length in picas.</summary>
    public static Length Pc(double value) => Px(value * 16);

    /// <summary>Creates a multiple of the applicable font size.</summary>
    public static Length Em(double value) => new(value, LengthUnit.Em);

    /// <summary>Creates a multiple of the root font size.</summary>
    public static Length Rem(double value) => new(value, LengthUnit.Rem);

    /// <summary>Creates a percentage, with 100 representing the entire reference.</summary>
    public static Length Percent(double value) => new(value, LengthUnit.Percent);

    internal double ToPixels(double em, double rem) => Unit switch
    {
        LengthUnit.Px => Value,
        LengthUnit.Em => em * Value,
        LengthUnit.Rem => rem * Value,
        _ => throw new InvalidOperationException($"Cannot resolve '{Unit}' using font sizes alone.")
    };

    internal static double ResolvePercentage(double basis, double percentage) => basis * (percentage / 100);
}