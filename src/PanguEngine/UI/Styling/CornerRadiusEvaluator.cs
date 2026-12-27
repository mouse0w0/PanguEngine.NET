namespace PanguEngine.UI.Styling;

internal sealed class CornerRadiusEvaluator()
    : LengthValueEvaluator<CornerRadius, CornerRadius<Length>>(nonNegative: true)
{
    internal static readonly CornerRadiusEvaluator Instance = new();

    internal override object Prepare(in CornerRadius<Length> input)
    {
        Validate(input.TopLeft);
        Validate(input.TopRight);
        Validate(input.BottomRight);
        Validate(input.BottomLeft);
        return input.TopLeft.Unit == LengthUnit.Px && input.TopRight.Unit == LengthUnit.Px &&
               input.BottomRight.Unit == LengthUnit.Px && input.BottomLeft.Unit == LengthUnit.Px
            ? new CornerRadius(input.TopLeft.Value, input.TopRight.Value, input.BottomRight.Value,
                input.BottomLeft.Value)
            : new CornerRadiusExpression(input);
    }

    protected override CornerRadius Compute(StyleExpression input, in StyleContext context,
        out ILayoutPercentages? percentages)
    {
        percentages = null;
        var corners = ((CornerRadiusExpression)input).Value;
        return new CornerRadius(Pixels(corners.TopLeft, context), Pixels(corners.TopRight, context),
            Pixels(corners.BottomRight, context), Pixels(corners.BottomLeft, context));
    }
}