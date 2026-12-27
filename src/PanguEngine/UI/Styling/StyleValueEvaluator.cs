using PanguEngine.ComponentModel;

namespace PanguEngine.UI.Styling;

internal abstract class StyleValueEvaluator
{
    internal virtual bool IsLayoutRequest => false;

    internal static StyleDependencies GetDependencies(Property property, StyleExpression input) =>
        input is StyleExpression.Inherited
            ? StyleDependencies.Inherited
            : StyleProperty.GetEvaluator(property).GetDependencies(input);

    internal static StyleResult Evaluate(Property property, StyleExpression input,
        IReadOnlyList<StyleValueSource>? sources, in StyleContext context)
    {
        object? value;
        ILayoutPercentages? percentages;
        try
        {
            if (input is StyleExpression.Inherited)
            {
                percentages = context.InheritedPercentages;
                value = percentages is null
                    ? context.Inherited
                    : StyleProperty.GetEvaluator(property)
                        .ResolveLayout(property, context.Inherited!, percentages, context.Reference);
            }
            else
                value = StyleProperty.GetEvaluator(property).EvaluateCore(property, input, context, out percentages);
        }
        catch (ArgumentOutOfRangeException error) when (sources is not null)
        {
            throw StyleSnapshot.Rejection(property, error, sources);
        }

        if (property.GetBoxedValidationError(value) is { } rejection)
            throw StyleSnapshot.Rejection(property, rejection, sources);
        return new StyleResult(value, percentages, context.References);
    }

    protected abstract StyleDependencies GetDependencies(StyleExpression input);

    protected abstract object? EvaluateCore(Property property, StyleExpression input, in StyleContext context,
        out ILayoutPercentages? percentages);

    internal abstract object ResolveLayout(Property property, object value, ILayoutPercentages percentages,
        Size reference);
}

internal abstract class StyleValueEvaluator<TValue, TDeclaredValue> : StyleValueEvaluator
{
    internal abstract object? Prepare(in TDeclaredValue input);

    protected abstract TValue Compute(StyleExpression input, in StyleContext context,
        out ILayoutPercentages? percentages);

    protected sealed override object? EvaluateCore(Property property, StyleExpression input, in StyleContext context,
        out ILayoutPercentages? percentages)
    {
        var value = Compute(input, context, out percentages);
        return percentages is null
            ? value
            : ResolveLayout((Property<TValue>)property, value, percentages, context.Reference);
    }

    internal sealed override object ResolveLayout(Property property, object value, ILayoutPercentages percentages,
        Size reference) => ResolveLayout((Property<TValue>)property, (TValue)value, percentages, reference)!;

    internal virtual TValue ResolveLayout(Property<TValue> property, TValue value, ILayoutPercentages percentages,
        Size reference) =>
        throw new InvalidOperationException($"'{property.Name}' does not support layout percentages.");
}