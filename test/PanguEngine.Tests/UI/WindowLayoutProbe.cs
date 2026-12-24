using PanguEngine.UI;
using PanguEngine.UI.Drawing;

namespace PanguEngine.Tests.UI;

internal sealed class WindowLayoutProbe : UIElement
{
    internal Size CoreDesiredSize { get; set; }
    internal Size LastMeasureConstraint { get; private set; }
    internal Size LastArrangeSize { get; private set; }
    internal Action? MeasureAction { get; set; }
    internal Action? ArrangeAction { get; set; }
    internal Action<DrawingContext>? DrawAction { get; set; }
    internal int MeasureCalls { get; private set; }
    internal int ArrangeCalls { get; private set; }

    protected override Size MeasureCore(Size availableSize)
    {
        MeasureCalls++;
        LastMeasureConstraint = availableSize;
        MeasureAction?.Invoke();
        return CoreDesiredSize;
    }

    protected override void ArrangeCore(Size finalSize)
    {
        ArrangeCalls++;
        LastArrangeSize = finalSize;
        ArrangeAction?.Invoke();
    }

    protected override void DrawCore(DrawingContext context) => DrawAction?.Invoke(context);
}
