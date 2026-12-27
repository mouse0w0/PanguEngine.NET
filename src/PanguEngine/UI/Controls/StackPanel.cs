using PanguEngine.ComponentModel;
using PanguEngine.UI.Styling;

namespace PanguEngine.UI.Controls;

/// <summary>
/// Arranges child elements sequentially along one axis.
/// </summary>
public sealed class StackPanel : Panel
{
    /// <summary>
    /// Identifies the <see cref="Orientation"/> property.
    /// </summary>
    public static readonly Property<Orientation> OrientationProperty =
        Property.Register<StackPanel, Orientation>(
            nameof(Orientation),
            Orientation.Vertical,
            onChanged: static (node, _, _) => node.InvalidateMeasure());

    /// <summary>
    /// Identifies the <see cref="Spacing"/> property.
    /// </summary>
    public static readonly StyleProperty<double, Length> SpacingProperty =
        StyleProperty.RegisterLength<StackPanel>(
            nameof(Spacing),
            onChanged: static (node, _, _) => node.InvalidateMeasure(),
            validate: IsFiniteNonNegative,
            validationMessage: "Spacing must be a finite non-negative value.", cssName: "spacing");

    static StackPanel()
    {
        CssRegistry.RegisterElement<StackPanel>("StackPanel");
        CssRegistry.RegisterProperty<StackPanel, Orientation>(
            "orientation",
            OrientationProperty,
            CssValueConverters.ParseOrientation);
    }

    /// <summary>
    /// Gets or sets the axis along which children are arranged.
    /// </summary>
    public Orientation Orientation
    {
        get => GetValue(OrientationProperty);
        set => SetValue(OrientationProperty, value);
    }

    /// <summary>
    /// Gets or sets the finite non-negative spacing between participating children.
    /// </summary>
    /// <exception cref="ArgumentException">Thrown when the value is not finite and non-negative.</exception>
    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    /// <inheritdoc />
    protected override Size MeasureContent(Size availableSize)
    {
        const string overflowMessage = "StackPanel measurement overflowed the main axis.";
        var (orientation, spacing) = GetLayoutProperties();
        var childConstraint = CreateSize(
            orientation,
            double.PositiveInfinity,
            GetCross(availableSize, orientation));
        var stretchSlot = CreateSize(orientation, double.PositiveInfinity, GetCross(ContentReference, orientation));
        var desiredMain = 0d;
        var desiredCross = 0d;
        var hasParticipant = false;

        foreach (var child in Children)
        {
            child.Measure(childConstraint, ContentReference, stretchSlot);
            if (child.Visibility == Visibility.Collapsed)
                continue;

            if (hasParticipant)
                desiredMain = LayoutHelper.AddFinite(desiredMain, spacing, overflowMessage);

            desiredMain = LayoutHelper.AddFinite(desiredMain, GetMain(child.DesiredSize, orientation), overflowMessage);
            desiredCross = Math.Max(desiredCross, GetCross(child.DesiredSize, orientation));
            hasParticipant = true;
        }

        return CreateSize(orientation, desiredMain, desiredCross);
    }

    /// <inheritdoc />
    protected override void ArrangeContent(Rect contentBounds)
    {
        var (orientation, spacing) = GetLayoutProperties();
        var cursor = GetMainOrigin(contentBounds, orientation);
        var crossOrigin = GetCrossOrigin(contentBounds, orientation);
        var crossExtent = GetCrossExtent(contentBounds, orientation);
        var hasParticipant = false;

        foreach (var child in Children)
        {
            if (child.Visibility == Visibility.Collapsed)
            {
                child.Arrange(Rect.Zero);
                continue;
            }

            if (hasParticipant)
            {
                cursor = LayoutHelper.AddFinite(
                    cursor,
                    spacing,
                    "StackPanel arrangement produced a non-finite child slot origin.");
            }

            var childMain = GetMain(child.DesiredSize, orientation);
            child.ArrangeMeasured(CreateRect(orientation, cursor, crossOrigin, childMain, crossExtent));
            cursor += childMain;
            hasParticipant = true;
        }
    }

    private (Orientation Orientation, double Spacing) GetLayoutProperties()
    {
        var orientation = Orientation;
        var spacing = Spacing;

        var window = Window;
        if (window?.UseLayoutRounding ?? true)
            spacing = LayoutHelper.RoundLayoutValue(spacing, window?.Scale ?? 1);

        return (orientation, spacing);
    }

    private static double GetMain(Size size, Orientation orientation) =>
        orientation == Orientation.Vertical ? size.Height : size.Width;

    private static double GetCross(Size size, Orientation orientation) =>
        orientation == Orientation.Vertical ? size.Width : size.Height;

    private static double GetMainOrigin(Rect rect, Orientation orientation) =>
        orientation == Orientation.Vertical ? rect.Y : rect.X;

    private static double GetCrossOrigin(Rect rect, Orientation orientation) =>
        orientation == Orientation.Vertical ? rect.X : rect.Y;

    private static double GetCrossExtent(Rect rect, Orientation orientation) =>
        orientation == Orientation.Vertical ? rect.Width : rect.Height;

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
}