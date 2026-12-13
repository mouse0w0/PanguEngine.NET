namespace PanguEngine.UI;

/// <summary>
/// Presents temporary content anchored to an element on its parent window's surface.
/// </summary>
public sealed class Popup : Window
{
    private Rect _layoutAnchor;

    /// <summary>Gets the element anchoring the popup in its owner window.</summary>
    public UIElement? Anchor { get; internal set; }

    /// <summary>Gets the owner-relative anchor point, used when no surface position is specified.</summary>
    public Point? AnchorPosition { get; internal set; }

    /// <summary>Shows the popup beside an element in its owning window.</summary>
    public void Show(UIElement anchor, UIElement? initialFocus = null) =>
        UIToolkit.WindowManager.OpenPopup(this, anchor, initialFocus);

    /// <summary>Shows the popup at a fixed point in the anchor window's logical coordinates.</summary>
    public void Show(UIElement anchor, Point position, UIElement? initialFocus = null) =>
        UIToolkit.WindowManager.OpenPopup(this, anchor, position, initialFocus);

    private bool UsesSidePlacement => Owner is Popup && AnchorPosition is null;

    internal bool HasAvailableAnchor => Owner is { IsVisible: true } owner &&
                                        owner.IsInputStateCurrent(Anchor!);

    /// <inheritdoc />
    protected override void OnClosed()
    {
        Anchor = null;
        AnchorPosition = null;
    }

    private protected override Size? GetWindowConstraint(Size viewport)
    {
        if (!HasAvailableAnchor)
            return null;

        var available = viewport;
        if (Position is null)
        {
            _layoutAnchor = GetAnchor();
            available = GetMeasureConstraint(_layoutAnchor, viewport);
        }

        if (RequestedLayoutSize is not { } requested)
            return available;
        return new Size(Math.Min(requested.Width, available.Width), Math.Min(requested.Height, available.Height));
    }

    private Rect GetAnchor()
    {
        var element = Anchor!;
        var parentBounds = Owner!.OutputBounds.GetValueOrDefault();
        var local = AnchorPosition ?? element.LocalToWindow(Point.Zero);
        var origin = new Point(local.X + parentBounds.X / Scale, local.Y + parentBounds.Y / Scale);
        if (UseLayoutRounding)
            origin = LayoutHelper.RoundLayoutPoint(origin, Scale);

        return new Rect(origin.X, origin.Y, AnchorPosition is null ? element.LayoutBounds.Size : default);
    }

    private Size GetMeasureConstraint(Rect anchor, Size viewport)
    {
        var width = viewport.Width;
        if (UsesSidePlacement || AnchorPosition is not null)
        {
            var (left, rightStart) = ClampAxis(anchor.X, anchor.X + anchor.Width, viewport.Width);
            width = Math.Max(left, viewport.Width - rightStart);
        }

        if (UsesSidePlacement)
            return new Size(width, viewport.Height);

        var (above, belowStart) = ClampAxis(anchor.Y, anchor.Y + anchor.Height, viewport.Height);
        return new Size(width, Math.Max(above, viewport.Height - belowStart));
    }

    internal override Rect PlaceWindow(Size desired, Size viewport)
    {
        var requested = base.PlaceWindow(desired, viewport);
        if (Position is not null)
        {
            var extent = new Size(Math.Min(requested.Width, viewport.Width),
                Math.Min(requested.Height, viewport.Height));
            return new Rect(Math.Clamp(requested.X, 0, viewport.Width - extent.Width),
                Math.Clamp(requested.Y, 0, viewport.Height - extent.Height), extent);
        }

        var anchor = _layoutAnchor;
        desired = requested.Size;
        if (UsesSidePlacement)
        {
            var (sideX, sideWidth) = PlaceAxis(anchor.X, anchor.X + anchor.Width, desired.Width, viewport.Width);
            var sideHeight = Math.Min(desired.Height, viewport.Height);
            var alignedY = Math.Clamp(anchor.Y, 0, viewport.Height - sideHeight);
            return new Rect(sideX, alignedY, sideWidth, sideHeight);
        }

        var (y, height) = PlaceAxis(anchor.Y, anchor.Y + anchor.Height, desired.Height, viewport.Height);
        if (AnchorPosition is not null)
        {
            var (x, width) = PlaceAxis(anchor.X, anchor.X, desired.Width, viewport.Width);
            return new Rect(x, y, width, height);
        }

        var widthAtOwner = Math.Min(desired.Width, viewport.Width);
        var alignedX = Math.Clamp(anchor.X, 0, viewport.Width - widthAtOwner);
        return new Rect(alignedX, y, widthAtOwner, height);
    }

    private static (double Origin, double Extent) PlaceAxis(
        double leading, double trailing, double desired, double viewport)
    {
        var (before, afterStart) = ClampAxis(leading, trailing, viewport);
        var after = viewport - afterStart;
        if (desired <= after || (desired > before && after >= before))
            return (afterStart, Math.Min(desired, after));

        var extent = Math.Min(desired, before);
        return (before - extent, extent);
    }

    private static (double Before, double AfterStart) ClampAxis(double leading, double trailing, double viewport) =>
        (Math.Clamp(leading, 0, viewport), Math.Clamp(trailing, 0, viewport));
}