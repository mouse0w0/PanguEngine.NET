namespace PanguEngine.UI.Styling;

internal interface ILayoutPercentages
{
}

internal sealed record DimensionPercentage(double Value) : StyleExpression, ILayoutPercentages;

internal sealed record EdgePercentages(double? Left, double? Top, double? Right, double? Bottom) : ILayoutPercentages;