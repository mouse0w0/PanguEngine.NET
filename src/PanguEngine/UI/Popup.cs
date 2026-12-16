using PanguEngine.ComponentModel;
using PanguEngine.Input;

namespace PanguEngine.UI;

/// <summary>
/// Presents temporary content positioned relative to a window or element on its owner's surface.
/// </summary>
public sealed class Popup : Window
{
    /// <summary>Identifies whether the owner window supplies the positioning bounds.</summary>
    public static readonly DirectProperty<Popup, bool> UseWindowBoundsProperty =
        Property.RegisterDirect<Popup, bool>(nameof(UseWindowBounds),
            static popup => popup.UseWindowBounds, static (popup, value) => popup.UseWindowBounds = value,
            onChanged: static (popup, _, _) => popup.InvalidatePlacement());

    /// <summary>Identifies the preferred corner of the positioning target.</summary>
    public static readonly DirectProperty<Popup, AnchorLocation?> TargetLocationProperty =
        Property.RegisterDirect<Popup, AnchorLocation?>(nameof(TargetLocation),
            static popup => popup.TargetLocation, static (popup, value) => popup.TargetLocation = value,
            onChanged: static (popup, _, _) => popup.InvalidatePlacement());

    /// <summary>Identifies the preferred corner of the popup.</summary>
    public static readonly DirectProperty<Popup, AnchorLocation> PopupLocationProperty =
        Property.RegisterDirect<Popup, AnchorLocation>(nameof(PopupLocation),
            static popup => popup.PopupLocation, static (popup, value) => popup.PopupLocation = value,
            unsetValue: AnchorLocation.TopLeft,
            onChanged: static (popup, _, _) => popup.InvalidatePlacement());

    /// <summary>Identifies the horizontal placement offset.</summary>
    public static readonly DirectProperty<Popup, double> OffsetXProperty =
        Property.RegisterDirect<Popup, double>(nameof(OffsetX),
            static popup => popup.OffsetX, static (popup, value) => popup.OffsetX = value,
            onChanged: static (popup, _, _) => popup.InvalidatePlacement());

    /// <summary>Identifies the vertical placement offset.</summary>
    public static readonly DirectProperty<Popup, double> OffsetYProperty =
        Property.RegisterDirect<Popup, double>(nameof(OffsetY),
            static popup => popup.OffsetY, static (popup, value) => popup.OffsetY = value,
            onChanged: static (popup, _, _) => popup.InvalidatePlacement());

    private PlacementAxis _horizontalPlacement;
    private PlacementAxis _verticalPlacement;

    /// <summary>Gets the element associated with this opening, if any.</summary>
    public UIElement? OwnerElement { get; internal set; }

    /// <summary>Gets or sets whether to position against the owner window's bounds instead of the associated element's bounds.</summary>
    /// <remarks>A popup without an associated element always uses the owner window's bounds.</remarks>
    public bool UseWindowBounds
    {
        get;
        set
        {
            VerifyPlacementChange();
            SetField(UseWindowBoundsProperty, ref field, value);
        }
    }

    /// <summary>Gets or sets the preferred target corner, or null to use bottom-left for elements and top-left for windows.</summary>
    public AnchorLocation? TargetLocation
    {
        get;
        set
        {
            VerifyPlacementChange();
            SetField(TargetLocationProperty, ref field, value);
        }
    }

    /// <summary>Gets or sets the preferred popup corner to align with the target. Defaults to top-left.</summary>
    public AnchorLocation PopupLocation
    {
        get;
        set
        {
            VerifyPlacementChange();
            SetField(PopupLocationProperty, ref field, value);
        }
    } = AnchorLocation.TopLeft;

    /// <summary>Gets or sets the horizontal offset in logical pixels.</summary>
    public double OffsetX
    {
        get;
        set => SetOffset(OffsetXProperty, ref field, value);
    }

    /// <summary>Gets or sets the vertical offset in logical pixels.</summary>
    public double OffsetY
    {
        get;
        set => SetOffset(OffsetYProperty, ref field, value);
    }

    /// <summary>Gets or sets whether a pointer press outside the popup closes it. Defaults to true.</summary>
    /// <remarks>When automatic closing is disabled, outside clicks can reach the underlying windows.</remarks>
    public bool AutoClose { get; set; } = true;

    /// <summary>Shows the popup with the given owner element.</summary>
    public void Show(UIElement element) => UIToolkit.WindowManager.OpenPopup(this, element);

    /// <summary>Shows the popup relative to the owner window without an associated element.</summary>
    public new void Show(Window owner) => UIToolkit.WindowManager.OpenPopup(this, owner);

    internal bool HasAvailableOwner => Owner is { IsVisible: true } owner &&
                                       (OwnerElement is not { } element || owner.IsInputStateCurrent(element));

    internal bool HitsFocusedOwnerElement(Point position)
    {
        var owner = Owner!;
        if (OwnerElement is not { IsFocusWithin: true } element || !owner.Contains(position))
            return false;

        var local = owner.ToLocalOutput(position);
        var result = owner.HitTest(new Point(local.X / owner.Scale, local.Y / owner.Scale));
        for (var node = result; node is not null; node = node.Parent)
        {
            if (ReferenceEquals(node, element))
                return true;
        }

        return false;
    }

    /// <inheritdoc />
    protected override void OnClosed() => OwnerElement = null;

    /// <inheritdoc />
    protected override bool OnKeyDown(Key key, KeyModifiers modifiers, bool isRepeat)
    {
        if (key != Key.Escape)
            return base.OnKeyDown(key, modifiers, isRepeat);

        Close();
        return true;
    }

    private protected override Size? GetWindowConstraint(Size viewport)
    {
        if (!HasAvailableOwner)
            return null;

        var available = viewport;
        var autoX = double.IsNaN(X);
        var autoY = double.IsNaN(Y);
        if (autoX || autoY)
        {
            var element = UseWindowBounds ? null : OwnerElement;
            var bounds = GetTargetBounds(element);
            var target = TargetLocation ?? (element is null ? AnchorLocation.TopLeft : AnchorLocation.BottomLeft);
            var offset = new Point(autoX ? OffsetX : 0, autoY ? OffsetY : 0);
            if (UseLayoutRounding)
                offset = LayoutHelper.RoundLayoutPoint(offset, Scale);

            _horizontalPlacement = new PlacementAxis(bounds.X, bounds.X + bounds.Width, viewport.Width,
                IsRight(target), IsRight(PopupLocation), offset.X);
            _verticalPlacement = new PlacementAxis(bounds.Y, bounds.Y + bounds.Height, viewport.Height,
                IsBottom(target), IsBottom(PopupLocation), offset.Y);
            available = new Size(autoX ? _horizontalPlacement.Available : viewport.Width,
                autoY ? _verticalPlacement.Available : viewport.Height);
        }

        var requested = GetRequestedLayoutSize(available);
        return new Size(Math.Min(requested.Width, available.Width), Math.Min(requested.Height, available.Height));
    }

    private Rect GetTargetBounds(UIElement? element)
    {
        var ownerBounds = Owner!.Bounds;
        if (element is null)
            return ownerBounds;

        var local = element.LocalToWindow(Point.Zero);
        var origin = new Point(local.X + ownerBounds.X, local.Y + ownerBounds.Y);
        if (UseLayoutRounding)
            origin = LayoutHelper.RoundLayoutPoint(origin, Scale);

        return new Rect(origin.X, origin.Y, element.Bounds.Size);
    }

    private void SetOffset(DirectProperty<Popup, double> property, ref double offset, double value)
    {
        VerifyPlacementChange();
        if (!double.IsFinite(value))
            throw new ArgumentOutOfRangeException(nameof(value), "Popup offsets must be finite.");
        SetField(property, ref offset, value);
    }

    internal override Rect PlaceWindow(Size desired, Size viewport)
    {
        var requested = base.PlaceWindow(desired, viewport);
        var (x, width) = double.IsNaN(X)
            ? _horizontalPlacement.Place(requested.Width)
            : PlaceAt(requested.X, requested.Width, viewport.Width);
        var (y, height) = double.IsNaN(Y)
            ? _verticalPlacement.Place(requested.Height)
            : PlaceAt(requested.Y, requested.Height, viewport.Height);
        return new Rect(x, y, width, height);
    }

    private static (double Origin, double Extent) PlaceAt(double origin, double desired, double viewport)
    {
        var extent = Math.Min(desired, viewport);
        return (Math.Clamp(origin, 0, viewport - extent), extent);
    }

    private static bool IsRight(AnchorLocation location) =>
        location is AnchorLocation.TopRight or AnchorLocation.BottomRight;

    private static bool IsBottom(AnchorLocation location) =>
        location is AnchorLocation.BottomLeft or AnchorLocation.BottomRight;

    private readonly record struct PlacementAxis(
        double Leading,
        double Trailing,
        double Viewport,
        bool TargetEnd,
        bool PopupEnd,
        double Offset)
    {
        private bool CanFlip => TargetEnd != PopupEnd;
        private double Before => Math.Clamp(Leading + (TargetEnd ? -Offset : Offset), 0, Viewport);
        private double AfterStart => Math.Clamp(Trailing + (TargetEnd ? Offset : -Offset), 0, Viewport);
        private double After => Viewport - AfterStart;

        internal double Available => CanFlip ? Math.Max(Before, After) : Viewport;

        internal (double Origin, double Extent) Place(double desired)
        {
            if (!CanFlip)
            {
                var extent = Math.Min(desired, Viewport);
                var origin = TargetEnd ? Trailing - extent : Leading;
                return (Math.Clamp(origin + Offset, 0, Viewport - extent), extent);
            }

            var before = Before;
            var after = After;
            var preferred = PopupEnd ? before : after;
            var opposite = PopupEnd ? after : before;
            var flip = desired > preferred && opposite > preferred;
            if (PopupEnd == flip)
                return (AfterStart, Math.Min(desired, after));

            var beforeExtent = Math.Min(desired, before);
            return (before - beforeExtent, beforeExtent);
        }
    }
}
