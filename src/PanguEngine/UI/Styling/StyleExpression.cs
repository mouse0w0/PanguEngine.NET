namespace PanguEngine.UI.Styling;

internal abstract record StyleExpression
{
    internal sealed record Inherited : StyleExpression;

    internal static readonly StyleExpression Inherit = new Inherited();
}