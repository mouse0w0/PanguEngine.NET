using PanguEngine.ComponentModel;
using PanguEngine.UI.Styling;

namespace PanguEngine.UI.Controls;

/// <summary>
/// Arranges child elements sequentially along one axis and wraps them onto new lines.
/// </summary>
public sealed class WrapPanel : Panel
{
    private const double LayoutTolerance = 1e-10;

    /// <summary>
    /// Identifies the <see cref="Orientation"/> property.
    /// </summary>
    public static readonly Property<Orientation> OrientationProperty =
        Property.Register<WrapPanel, Orientation>(
            nameof(Orientation),
            Orientation.Horizontal,
            onChanged: static (node, _, _) => node.InvalidateMeasure());

    /// <summary>
    /// Identifies the <see cref="ItemSpacing"/> property.
    /// </summary>
    public static readonly StyleProperty<double, Length> ItemSpacingProperty =
        StyleProperty.RegisterLength<WrapPanel>(
            nameof(ItemSpacing),
            onChanged: static (node, _, _) => node.InvalidateMeasure(),
            validate: IsFiniteNonNegative,
            validationMessage: "ItemSpacing must be a finite non-negative value.", cssName: "item-spacing");

    /// <summary>
    /// Identifies the <see cref="LineSpacing"/> property.
    /// </summary>
    public static readonly StyleProperty<double, Length> LineSpacingProperty =
        StyleProperty.RegisterLength<WrapPanel>(
            nameof(LineSpacing),
            onChanged: static (node, _, _) => node.InvalidateMeasure(),
            validate: IsFiniteNonNegative,
            validationMessage: "LineSpacing must be a finite non-negative value.", cssName: "line-spacing");

    static WrapPanel()
    {
        CssRegistry.RegisterElement<WrapPanel>("WrapPanel");
        CssRegistry.RegisterProperty<WrapPanel, Orientation>(
            "orientation",
            OrientationProperty,
            CssValueConverters.ParseOrientation);
    }

    /// <summary>
    /// Gets or sets the axis along which children are arranged before wrapping.
    /// </summary>
    /// <remarks>
    /// Horizontal orientation wraps onto rows below. Vertical orientation wraps onto columns to the right.
    /// The default is horizontal.
    /// </remarks>
    public Orientation Orientation
    {
        get => GetValue(OrientationProperty);
        set => SetValue(OrientationProperty, value);
    }

    /// <summary>
    /// Gets or sets the finite non-negative spacing between participating children within a row or column.
    /// </summary>
    /// <exception cref="ArgumentException">Thrown when the value is not finite and non-negative.</exception>
    public double ItemSpacing
    {
        get => GetValue(ItemSpacingProperty);
        set => SetValue(ItemSpacingProperty, value);
    }

    /// <summary>
    /// Gets or sets the finite non-negative spacing between rows or columns.
    /// </summary>
    /// <exception cref="ArgumentException">Thrown when the value is not finite and non-negative.</exception>
    public double LineSpacing
    {
        get => GetValue(LineSpacingProperty);
        set => SetValue(LineSpacingProperty, value);
    }

    /// <inheritdoc />
    protected override Size MeasureContent(Size availableSize)
    {
        const string overflowMessage = "WrapPanel measurement overflowed the cross axis.";
        var (orientation, itemSpacing, lineSpacing) = GetLayoutProperties();
        foreach (var child in Children)
            child.Measure(availableSize, ContentReference, Size.Infinite);

        var lines = BuildLines(GetMain(availableSize, orientation), orientation, itemSpacing);
        var desiredMain = 0d;
        var desiredCross = 0d;
        for (var index = 0; index < lines.Count; index++)
        {
            var line = lines[index];
            desiredMain = Math.Max(desiredMain, line.Main);
            if (index != 0)
                desiredCross = LayoutHelper.AddFinite(desiredCross, lineSpacing, overflowMessage);

            desiredCross = LayoutHelper.AddFinite(desiredCross, line.Cross, overflowMessage);
        }

        return CreateSize(orientation, desiredMain, desiredCross);
    }

    /// <inheritdoc />
    protected override void ArrangeContent(Rect contentBounds)
    {
        const string overflowMessage = "WrapPanel arrangement produced a non-finite child slot origin.";
        var (orientation, itemSpacing, lineSpacing) = GetLayoutProperties();
        var lines = BuildLines(GetMain(contentBounds.Size, orientation), orientation, itemSpacing);
        var mainOrigin = GetMainOrigin(contentBounds, orientation);
        var mainOffset = 0d;
        var crossCursor = GetCrossOrigin(contentBounds, orientation);
        var lineIndex = 0;
        var participantCount = 0;

        foreach (var child in Children)
        {
            if (child.Visibility == Visibility.Collapsed)
            {
                child.Arrange(Rect.Zero);
                continue;
            }

            var line = lines[lineIndex];
            if (participantCount == line.Count)
            {
                crossCursor = LayoutHelper.AddFinite(crossCursor, line.Cross, overflowMessage);
                crossCursor = LayoutHelper.AddFinite(crossCursor, lineSpacing, overflowMessage);
                mainOffset = 0;
                participantCount = 0;
                line = lines[++lineIndex];
            }

            if (participantCount != 0)
                mainOffset += itemSpacing;

            var mainCursor = LayoutHelper.AddFinite(mainOrigin, mainOffset, overflowMessage);
            var childMain = GetMain(child.DesiredSize, orientation);
            child.Arrange(CreateRect(orientation, mainCursor, crossCursor, childMain, line.Cross));
            mainOffset += childMain;
            participantCount++;
        }
    }

    private List<Line> BuildLines(double availableMain, Orientation orientation, double itemSpacing)
    {
        var lines = new List<Line>();
        var count = 0;
        var main = 0d;
        var cross = 0d;

        foreach (var child in Children)
        {
            if (child.Visibility == Visibility.Collapsed)
                continue;

            var childMain = GetMain(child.DesiredSize, orientation);
            var nextMain = count == 0 ? childMain : main + itemSpacing + childMain;

            if (count != 0 && (ExceedsConstraint(main, availableMain)
                               || ExceedsConstraint(nextMain, availableMain)))
            {
                lines.Add(new Line(count, main, cross));
                count = 0;
                nextMain = childMain;
                cross = 0;
            }

            if (!double.IsFinite(nextMain))
                throw new InvalidOperationException("WrapPanel line size overflowed the main axis.");

            main = nextMain;
            cross = Math.Max(cross, GetCross(child.DesiredSize, orientation));
            count++;
        }

        if (count != 0)
            lines.Add(new Line(count, main, cross));

        return lines;
    }

    private (Orientation Orientation, double ItemSpacing, double LineSpacing) GetLayoutProperties()
    {
        var orientation = Orientation;
        var itemSpacing = ItemSpacing;
        var lineSpacing = LineSpacing;

        var window = Window;
        if (window?.UseLayoutRounding ?? true)
        {
            var scale = window?.Scale ?? 1;
            itemSpacing = LayoutHelper.RoundLayoutValue(itemSpacing, scale);
            lineSpacing = LayoutHelper.RoundLayoutValue(lineSpacing, scale);
        }

        return (orientation, itemSpacing, lineSpacing);
    }

    private static double GetMain(Size size, Orientation orientation) =>
        orientation == Orientation.Vertical ? size.Height : size.Width;

    private static double GetCross(Size size, Orientation orientation) =>
        orientation == Orientation.Vertical ? size.Width : size.Height;

    private static double GetMainOrigin(Rect rect, Orientation orientation) =>
        orientation == Orientation.Vertical ? rect.Y : rect.X;

    private static double GetCrossOrigin(Rect rect, Orientation orientation) =>
        orientation == Orientation.Vertical ? rect.X : rect.Y;

    private static Size CreateSize(Orientation orientation, double main, double cross) =>
        orientation == Orientation.Vertical
            ? new Size(cross, main)
            : new Size(main, cross);

    private static Rect CreateRect(
        Orientation orientation,
        double mainOrigin,
        double crossOrigin,
        double mainExtent,
        double crossExtent) =>
        orientation == Orientation.Vertical
            ? new Rect(crossOrigin, mainOrigin, crossExtent, mainExtent)
            : new Rect(mainOrigin, crossOrigin, mainExtent, crossExtent);

    private static bool ExceedsConstraint(double value, double constraint) =>
        value - constraint > LayoutTolerance;

    private readonly record struct Line(int Count, double Main, double Cross);
}