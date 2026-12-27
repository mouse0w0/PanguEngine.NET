using PanguEngine.ComponentModel;

namespace PanguEngine.UI.Styling;

internal sealed class ThicknessEvaluator(bool allowPercent)
    : LengthValueEvaluator<Thickness, Thickness<Length>>(nonNegative: true)
{
    internal static readonly ThicknessEvaluator Standard = new(allowPercent: false);
    internal static readonly ThicknessEvaluator WithPercentages = new(allowPercent: true);

    internal override bool IsLayoutRequest => allowPercent;

    internal override object Prepare(in Thickness<Length> input)
    {
        Validate(input.Left);
        Validate(input.Top);
        Validate(input.Right);
        Validate(input.Bottom);
        return ThicknessExpression.Pack(input);
    }

    internal object PrepareEdge(Length value)
    {
        Validate(value);
        return value.Unit == LengthUnit.Px ? new Thickness(value.Value) : new ScalarLengthExpression(value);
    }

    protected override StyleDependencies GetDependencies(StyleExpression input)
    {
        var dependencies = base.GetDependencies(input);
        if (((ThicknessExpression)input).InheritMask != InheritedEdges.None)
            dependencies |= StyleDependencies.Inherited;
        return dependencies;
    }

    protected override Thickness Compute(StyleExpression input, in StyleContext context,
        out ILayoutPercentages? percentages)
    {
        var expression = (ThicknessExpression)input;
        var lengths = expression.Value;
        var em = context.Em;
        var rem = context.Rem;
        var inherited = context.Inherited is Thickness edges ? edges : default;
        var parent = context.InheritedPercentages as EdgePercentages;
        var value = new Thickness(
            Edge(InheritedEdges.Left, lengths.Left, inherited.Left, parent?.Left, out var left),
            Edge(InheritedEdges.Top, lengths.Top, inherited.Top, parent?.Top, out var top),
            Edge(InheritedEdges.Right, lengths.Right, inherited.Right, parent?.Right, out var right),
            Edge(InheritedEdges.Bottom, lengths.Bottom, inherited.Bottom, parent?.Bottom, out var bottom));
        percentages = left.HasValue || top.HasValue || right.HasValue || bottom.HasValue
            ? new EdgePercentages(left, top, right, bottom)
            : null;
        return value;

        double Edge(InheritedEdges edge, Length length, double pixels, double? inheritedPercent, out double? percent)
        {
            if ((expression.InheritMask & edge) != 0)
            {
                percent = inheritedPercent;
                return pixels;
            }

            percent = length.Unit == LengthUnit.Percent ? length.Value : null;
            return percent.HasValue ? 0 : length.ToPixels(em, rem);
        }
    }

    internal override Thickness ResolveLayout(Property<Thickness> property, Thickness value,
        ILayoutPercentages percentages, Size reference)
    {
        var edges = (EdgePercentages)percentages;
        var basis = double.IsPositiveInfinity(reference.Width) ? 0 : reference.Width;
        return new Thickness(
            edges.Left is { } left ? Length.ResolvePercentage(basis, left) : value.Left,
            edges.Top is { } top ? Length.ResolvePercentage(basis, top) : value.Top,
            edges.Right is { } right ? Length.ResolvePercentage(basis, right) : value.Right,
            edges.Bottom is { } bottom ? Length.ResolvePercentage(basis, bottom) : value.Bottom);
    }
}