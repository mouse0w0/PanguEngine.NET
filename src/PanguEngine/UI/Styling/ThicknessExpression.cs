namespace PanguEngine.UI.Styling;

[Flags]
internal enum InheritedEdges : byte
{
    None = 0,
    Left = 1,
    Top = 2,
    Right = 4,
    Bottom = 8
}

internal sealed record ThicknessExpression(Thickness<Length> Value, InheritedEdges InheritMask) : LengthExpression
{
    internal override bool Uses(LengthUnit unit) =>
        Value.Left.Unit == unit || Value.Top.Unit == unit || Value.Right.Unit == unit || Value.Bottom.Unit == unit;

    internal static object Combine(object left, object top, object right, object bottom)
    {
        if (ReferenceEquals(left, top) && ReferenceEquals(left, right) && ReferenceEquals(left, bottom))
            return left;
        if (left is Thickness l && top is Thickness t && right is Thickness r && bottom is Thickness b)
            return new Thickness(l.Left, t.Top, r.Right, b.Bottom);

        var mask = InheritedEdges.None;
        var leftLength = Read(left, InheritedEdges.Left);
        var topLength = Read(top, InheritedEdges.Top);
        var rightLength = Read(right, InheritedEdges.Right);
        var bottomLength = Read(bottom, InheritedEdges.Bottom);
        return Pack(new Thickness<Length>(leftLength, topLength, rightLength, bottomLength), mask);

        Length Read(object input, InheritedEdges edge)
        {
            if (input is Inherited)
            {
                mask |= edge;
                return default;
            }

            if (input is ScalarLengthExpression scalar)
                return scalar.Value;
            var lengths = input as ThicknessExpression;
            return edge switch
            {
                InheritedEdges.Left => lengths?.Value.Left ?? Length.Px(((Thickness)input).Left),
                InheritedEdges.Top => lengths?.Value.Top ?? Length.Px(((Thickness)input).Top),
                InheritedEdges.Right => lengths?.Value.Right ?? Length.Px(((Thickness)input).Right),
                InheritedEdges.Bottom => lengths?.Value.Bottom ?? Length.Px(((Thickness)input).Bottom),
                _ => throw new InvalidOperationException($"Unsupported style component '{edge}'.")
            };
        }
    }

    internal static object Pack(in Thickness<Length> value, InheritedEdges mask = InheritedEdges.None) =>
        mask == InheritedEdges.None && value.Left.Unit == LengthUnit.Px && value.Top.Unit == LengthUnit.Px &&
        value.Right.Unit == LengthUnit.Px && value.Bottom.Unit == LengthUnit.Px
            ? new Thickness(value.Left.Value, value.Top.Value, value.Right.Value, value.Bottom.Value)
            : new ThicknessExpression(value, mask);
}