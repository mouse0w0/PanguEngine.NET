using PanguEngine.ComponentModel;

namespace PanguEngine.UI.Styling;

internal enum PercentageBasis
{
    Width,
    Height
}

internal abstract class LengthValueEvaluator<TValue, TDeclaredValue>(bool nonNegative, LengthUnit? keyword = null)
    : StyleValueEvaluator<TValue, TDeclaredValue>
{
    protected virtual bool AcceptsPercent => IsLayoutRequest;

    protected void Validate(Length length)
    {
        if (length.Unit is LengthUnit.Auto or LengthUnit.None && length.Unit != keyword ||
            length.Unit == LengthUnit.Percent && !AcceptsPercent)
            throw new ArgumentException($"The length unit '{length.Unit}' is not supported by this property.");
        if (length.Value < 0 && (nonNegative || length.Unit == LengthUnit.Percent))
            throw new ArgumentOutOfRangeException(nameof(length.Value), "This length must be non-negative.");
    }

    protected override StyleDependencies GetDependencies(StyleExpression input)
    {
        if (input is not LengthExpression lengths)
            return StyleDependencies.None;
        var dependencies = lengths.Uses(LengthUnit.Em) ? StyleDependencies.Font : StyleDependencies.None;
        if (lengths.Uses(LengthUnit.Rem))
            dependencies |= StyleDependencies.RootFont;
        return dependencies;
    }

    protected static double Pixels(Length length, in StyleContext context) =>
        FinitePixels(length.ToPixels(context.Em, context.Rem));

    protected static double PercentagePixels(double basis, double percentage) =>
        FinitePixels(Length.ResolvePercentage(basis, percentage));

    private static double FinitePixels(double result)
    {
        if (!double.IsFinite(result))
            throw new ArgumentOutOfRangeException("multiplier", "The computed length is not finite.");
        return result;
    }
}

internal sealed class LengthEvaluator(
    PercentageBasis? basis = null,
    LengthUnit? keyword = null,
    bool nonNegative = false)
    : LengthValueEvaluator<double, Length>(nonNegative, keyword)
{
    internal static readonly LengthEvaluator Standard = new();
    internal static readonly LengthEvaluator NonNegative = new(nonNegative: true);

    internal override bool IsLayoutRequest => basis.HasValue;

    internal override object Prepare(in Length input)
    {
        Validate(input);
        return input.Unit switch
        {
            LengthUnit.Px => input.Value,
            LengthUnit.Auto => double.NaN,
            LengthUnit.None => double.PositiveInfinity,
            LengthUnit.Percent => new DimensionPercentage(input.Value),
            _ => new ScalarLengthExpression(input)
        };
    }

    protected override double Compute(StyleExpression input, in StyleContext context,
        out ILayoutPercentages? percentages)
    {
        percentages = input as DimensionPercentage;
        return percentages is null ? Pixels(((ScalarLengthExpression)input).Value, context) : 0;
    }

    internal override double ResolveLayout(Property<double> property, double value, ILayoutPercentages percentages,
        Size reference)
    {
        var size = basis == PercentageBasis.Width ? reference.Width : reference.Height;
        return double.IsFinite(size)
            ? PercentagePixels(size, ((DimensionPercentage)percentages).Value)
            : property.DefaultValue;
    }
}

internal sealed class FontSizeEvaluator() : LengthValueEvaluator<double, Length>(nonNegative: false)
{
    internal static readonly FontSizeEvaluator Instance = new();

    protected override bool AcceptsPercent => true;

    internal override object Prepare(in Length input)
    {
        Validate(input);
        return input.Unit == LengthUnit.Px ? input.Value : new ScalarLengthExpression(input);
    }

    protected override StyleDependencies GetDependencies(StyleExpression input) =>
        ((ScalarLengthExpression)input).Value.Unit == LengthUnit.Rem
            ? StyleDependencies.RootFont
            : StyleDependencies.ParentFont;

    protected override double Compute(StyleExpression input, in StyleContext context,
        out ILayoutPercentages? percentages)
    {
        percentages = null;
        var length = ((ScalarLengthExpression)input).Value;
        return length.Unit == LengthUnit.Percent ? PercentagePixels(context.Em, length.Value) : Pixels(length, context);
    }
}