namespace PanguEngine.UI.Styling;

internal sealed record CornerRadiusExpression(CornerRadius<Length> Value) : LengthExpression
{
    internal override bool Uses(LengthUnit unit) =>
        Value.TopLeft.Unit == unit || Value.TopRight.Unit == unit ||
        Value.BottomRight.Unit == unit || Value.BottomLeft.Unit == unit;
}