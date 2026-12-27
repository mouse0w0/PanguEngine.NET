namespace PanguEngine.UI.Controls;

public sealed partial class ScrollView
{
    /// <summary>
    /// Holds one resolved layout pass of the scroll view.
    /// </summary>
    private readonly record struct ScrollLayoutSolution(
        Size Viewport,
        Size Extent,
        bool ShowHorizontal,
        bool ShowVertical,
        double HorizontalBarThickness,
        double VerticalBarThickness);

    /// <inheritdoc />
    protected override Size MeasureContent(Size availableSize)
    {
        var solution = ResolveLayout(availableSize, ContentReference);
        var occupiedWidth = AddBarOccupancy(
            solution.Extent.Width,
            solution.ShowVertical,
            solution.VerticalBarThickness);
        var occupiedHeight = AddBarOccupancy(
            solution.Extent.Height,
            solution.ShowHorizontal,
            solution.HorizontalBarThickness);

        return new Size(
            ConstrainDesired(occupiedWidth, availableSize.Width),
            ConstrainDesired(occupiedHeight, availableSize.Height));
    }

    /// <inheritdoc />
    protected override void ArrangeContent(Rect contentBounds)
    {
        if (!_isLayoutSolved || contentBounds.Size != _measuredAvailableSize || ContentReference != _measuredReference)
            ResolveLayout(contentBounds.Size, ContentReference);

        ArrangeViewportAndChrome(contentBounds);
    }

    private ScrollLayoutSolution ResolveLayout(Size availableSize, Size reference)
    {
        _isResolvingLayout = true;
        try
        {
            var solution = Solve(availableSize, reference);
            ApplySolution(solution);
            MeasureScrollChrome(solution);
            _measuredAvailableSize = availableSize;
            _measuredReference = reference;
            _isLayoutSolved = true;
            return solution;
        }
        finally
        {
            _isResolvingLayout = false;
        }
    }

    private ScrollLayoutSolution Solve(Size availableSize, Size reference)
    {
        var horizontalThickness = _horizontalBar.BarThickness;
        var verticalThickness = _verticalBar.BarThickness;
        if (Window?.UseLayoutRounding ?? true)
        {
            var scale = Window?.Scale ?? 1;
            horizontalThickness = LayoutHelper.RoundLayoutValueUp(horizontalThickness, scale);
            verticalThickness = LayoutHelper.RoundLayoutValueUp(verticalThickness, scale);
        }

        var showHorizontal = HorizontalScrollBarVisibility == ScrollBarVisibility.Visible;
        var showVertical = VerticalScrollBarVisibility == ScrollBarVisibility.Visible;
        var viewport = Size.Zero;
        var extent = Size.Zero;

        for (var iteration = 0; iteration < 3; iteration++)
        {
            var constrainedViewport = CreateViewportSize(
                availableSize,
                showHorizontal,
                showVertical,
                horizontalThickness,
                verticalThickness);
            var viewportReference = CreateViewportSize(reference, showHorizontal, showVertical,
                horizontalThickness, verticalThickness);
            extent = MeasureContentNode(constrainedViewport, viewportReference);
            viewport = ResolveFiniteViewport(constrainedViewport, extent);

            var overflowHorizontal = IsHorizontalScrollable && extent.Width > viewport.Width;
            var overflowVertical = IsVerticalScrollable && extent.Height > viewport.Height;
            var nextShowHorizontal = showHorizontal ||
                                     (HorizontalScrollBarVisibility == ScrollBarVisibility.Auto && overflowHorizontal);
            var nextShowVertical = showVertical ||
                                   (VerticalScrollBarVisibility == ScrollBarVisibility.Auto && overflowVertical);

            if (nextShowHorizontal == showHorizontal && nextShowVertical == showVertical)
                break;

            showHorizontal = nextShowHorizontal;
            showVertical = nextShowVertical;
        }

        return new ScrollLayoutSolution(
            viewport,
            extent,
            showHorizontal,
            showVertical,
            Math.Min(availableSize.Height, horizontalThickness),
            Math.Min(availableSize.Width, verticalThickness));
    }

    private Size MeasureContentNode(Size viewport, Size reference)
    {
        var constraint = new Size(
            IsHorizontalScrollable ? double.PositiveInfinity : viewport.Width,
            IsVerticalScrollable ? double.PositiveInfinity : viewport.Height);
        _viewport.Measure(constraint, reference);
        return _viewport.DesiredSize;
    }

    private void ApplySolution(ScrollLayoutSolution solution)
    {
        _solution = solution;

        SetValue(ExtentPropertyKey, solution.Extent);
        SetValue(ViewportPropertyKey, solution.Viewport);

        _horizontalMaximum = IsHorizontalScrollable
            ? Math.Max(0, solution.Extent.Width - solution.Viewport.Width)
            : 0;
        _verticalMaximum = IsVerticalScrollable
            ? Math.Max(0, solution.Extent.Height - solution.Viewport.Height)
            : 0;
        _hasResolvedRange = true;

        _isSynchronizingBars = true;
        try
        {
            Offset = _offset;
            SynchronizeBars(_horizontalBar, _verticalBar, solution, Offset);
        }
        finally
        {
            _isSynchronizingBars = false;
        }

        ApplyScrollChrome(solution);
    }

    private static void SynchronizeBars(
        ScrollBar horizontal,
        ScrollBar vertical,
        ScrollLayoutSolution solution,
        Point offset)
    {
        horizontal.LargeChange = solution.Viewport.Width;
        horizontal.SynchronizeRange(
            0,
            Math.Max(0, solution.Extent.Width - solution.Viewport.Width),
            solution.Viewport.Width,
            offset.X);
        vertical.LargeChange = solution.Viewport.Height;
        vertical.SynchronizeRange(
            0,
            Math.Max(0, solution.Extent.Height - solution.Viewport.Height),
            solution.Viewport.Height,
            offset.Y);
    }

    private void MeasureScrollChrome(ScrollLayoutSolution solution)
    {
        if (solution.ShowHorizontal)
        {
            var size = new Size(
                ClampInfiniteConstraint(solution.Viewport.Width),
                solution.HorizontalBarThickness);
            _horizontalBar.Measure(size, size);
        }
        else
        {
            _horizontalBar.Measure(Size.Zero);
        }

        if (solution.ShowVertical)
        {
            var size = new Size(
                solution.VerticalBarThickness,
                ClampInfiniteConstraint(solution.Viewport.Height));
            _verticalBar.Measure(size, size);
        }
        else
        {
            _verticalBar.Measure(Size.Zero);
        }

        var cornerSize = solution.ShowHorizontal && solution.ShowVertical
            ? new Size(solution.VerticalBarThickness, solution.HorizontalBarThickness)
            : Size.Zero;
        _corner.Measure(cornerSize, cornerSize);
    }

    private void ArrangeViewportAndChrome(Rect contentBounds)
    {
        var viewport = CreateViewportSize(contentBounds.Size, _solution.ShowHorizontal, _solution.ShowVertical,
            _solution.HorizontalBarThickness, _solution.VerticalBarThickness);
        _viewport.ArrangeMeasured(new Rect(contentBounds.X, contentBounds.Y, viewport));

        var horizontalRect = _solution.ShowHorizontal
            ? new Rect(
                contentBounds.X,
                contentBounds.Y + viewport.Height,
                viewport.Width,
                LayoutHelper.SubtractLength(contentBounds.Height, viewport.Height))
            : Rect.Zero;
        var verticalRect = _solution.ShowVertical
            ? new Rect(
                contentBounds.X + viewport.Width,
                contentBounds.Y,
                LayoutHelper.SubtractLength(contentBounds.Width, viewport.Width),
                viewport.Height)
            : Rect.Zero;

        _horizontalBar.Arrange(horizontalRect);
        _verticalBar.Arrange(verticalRect);
        var cornerRect = _solution.ShowHorizontal && _solution.ShowVertical
            ? new Rect(
                contentBounds.X + viewport.Width,
                contentBounds.Y + viewport.Height,
                verticalRect.Width,
                horizontalRect.Height)
            : Rect.Zero;
        _corner.Arrange(cornerRect);
    }

    private static Size CreateViewportSize(
        Size availableSize,
        bool showHorizontal,
        bool showVertical,
        double horizontalThickness,
        double verticalThickness) =>
        LayoutHelper.SubtractSize(availableSize,
            showVertical ? verticalThickness : 0,
            showHorizontal ? horizontalThickness : 0);

    private static Size ResolveFiniteViewport(Size viewport, Size extent) =>
        new(
            double.IsPositiveInfinity(viewport.Width) ? extent.Width : viewport.Width,
            double.IsPositiveInfinity(viewport.Height) ? extent.Height : viewport.Height);

    private static double AddBarOccupancy(double extent, bool showBar, double barThickness) =>
        showBar ? extent + barThickness : extent;

    private static double ConstrainDesired(double occupied, double available)
    {
        if (double.IsPositiveInfinity(available))
            return occupied;
        return occupied < available ? occupied : available;
    }

    private static double ClampInfiniteConstraint(double value) =>
        double.IsPositiveInfinity(value) ? 0 : value;
}