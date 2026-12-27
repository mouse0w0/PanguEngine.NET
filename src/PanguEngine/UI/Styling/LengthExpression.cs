namespace PanguEngine.UI.Styling;

/// <summary>Unresolved scalar, edge or corner inputs. Edge order matches Thickness.</summary>
internal abstract record LengthExpression : StyleExpression
{
    internal abstract bool Uses(LengthUnit unit);
}

internal sealed record ScalarLengthExpression(Length Value) : LengthExpression
{
    internal override bool Uses(LengthUnit unit) => Value.Unit == unit;
}