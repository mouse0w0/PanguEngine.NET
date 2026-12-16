using PanguEngine.ComponentModel;

namespace PanguEngine.UI;

/// <summary>
/// A logical window owning a tree of UI elements on a presentation surface.
/// </summary>
public partial class Window : ObservableObject
{
    /// <summary>Identifies the root of this window's element tree.</summary>
    public static readonly DirectProperty<Window, UIElement?> ContentProperty =
        Property.RegisterDirect<Window, UIElement?>(nameof(Content),
            static window => window.Content, static (window, content) => window.Content = content);

    /// <summary>Identifies the read-only presentation surface.</summary>
    public static readonly DirectProperty<Window, Surface?> SurfaceProperty =
        Property.RegisterDirect<Window, Surface?>(nameof(Surface), static window => window.Surface);

    /// <summary>Identifies the read-only owner of the window.</summary>
    public static readonly DirectProperty<Window, Window?> OwnerProperty =
        Property.RegisterDirect<Window, Window?>(nameof(Owner), static window => window.Owner);

    /// <summary>Identifies the requested horizontal position on the surface.</summary>
    public static readonly DirectProperty<Window, double> XProperty =
        Property.RegisterDirect<Window, double>(nameof(X),
            static window => window.X, static (window, value) => window.X = value,
            unsetValue: double.NaN, onChanged: static (window, _, _) => window.InvalidatePlacement());

    /// <summary>Identifies the requested vertical position on the surface.</summary>
    public static readonly DirectProperty<Window, double> YProperty =
        Property.RegisterDirect<Window, double>(nameof(Y),
            static window => window.Y, static (window, value) => window.Y = value,
            unsetValue: double.NaN, onChanged: static (window, _, _) => window.InvalidatePlacement());

    /// <summary>Identifies the requested logical width.</summary>
    public static readonly DirectProperty<Window, double> WidthProperty =
        Property.RegisterDirect<Window, double>(nameof(Width),
            static window => window.Width, static (window, value) => window.Width = value,
            unsetValue: double.NaN, onChanged: static (window, _, _) => window.InvalidatePlacement());

    /// <summary>Identifies the requested logical height.</summary>
    public static readonly DirectProperty<Window, double> HeightProperty =
        Property.RegisterDirect<Window, double>(nameof(Height),
            static window => window.Height, static (window, value) => window.Height = value,
            unsetValue: double.NaN, onChanged: static (window, _, _) => window.InvalidatePlacement());

    /// <summary>Identifies the minimum logical width.</summary>
    public static readonly DirectProperty<Window, double> MinWidthProperty =
        Property.RegisterDirect<Window, double>(nameof(MinWidth),
            static window => window.MinWidth, static (window, value) => window.MinWidth = value,
            onChanged: static (window, _, _) => window.InvalidatePlacement());

    /// <summary>Identifies the minimum logical height.</summary>
    public static readonly DirectProperty<Window, double> MinHeightProperty =
        Property.RegisterDirect<Window, double>(nameof(MinHeight),
            static window => window.MinHeight, static (window, value) => window.MinHeight = value,
            onChanged: static (window, _, _) => window.InvalidatePlacement());

    /// <summary>Identifies the maximum logical width.</summary>
    public static readonly DirectProperty<Window, double> MaxWidthProperty =
        Property.RegisterDirect<Window, double>(nameof(MaxWidth),
            static window => window.MaxWidth, static (window, value) => window.MaxWidth = value,
            unsetValue: double.PositiveInfinity, onChanged: static (window, _, _) => window.InvalidatePlacement());

    /// <summary>Identifies the maximum logical height.</summary>
    public static readonly DirectProperty<Window, double> MaxHeightProperty =
        Property.RegisterDirect<Window, double>(nameof(MaxHeight),
            static window => window.MaxHeight, static (window, value) => window.MaxHeight = value,
            unsetValue: double.PositiveInfinity, onChanged: static (window, _, _) => window.InvalidatePlacement());

    /// <summary>Identifies the <see cref="FillSurface"/> property.</summary>
    public static readonly DirectProperty<Window, bool> FillSurfaceProperty =
        Property.RegisterDirect<Window, bool>(nameof(FillSurface),
            static window => window.FillSurface, static (window, value) => window.FillSurface = value,
            onChanged: static (window, _, _) => window.InvalidatePlacement());

    /// <summary>Identifies the read-only layout bounds.</summary>
    public static readonly DirectProperty<Window, Rect> BoundsProperty =
        Property.RegisterDirect<Window, Rect>(nameof(Bounds), static window => window.Bounds);

    /// <summary>Identifies the <see cref="TopMost"/> property.</summary>
    public static readonly DirectProperty<Window, bool> TopMostProperty =
        Property.RegisterDirect<Window, bool>(nameof(TopMost),
            static window => window.TopMost, static (window, value) => window.TopMost = value);

    /// <summary>Identifies the read-only <see cref="IsOpen"/> property.</summary>
    public static readonly DirectProperty<Window, bool> IsOpenProperty =
        Property.RegisterDirect<Window, bool>(nameof(IsOpen), static window => window.IsOpen);

    /// <summary>Identifies the read-only <see cref="IsModal"/> property.</summary>
    public static readonly DirectProperty<Window, bool> IsModalProperty =
        Property.RegisterDirect<Window, bool>(nameof(IsModal), static window => window.IsModal);

    /// <summary>Identifies the read-only <see cref="IsVisible"/> property.</summary>
    public static readonly DirectProperty<Window, bool> IsVisibleProperty =
        Property.RegisterDirect<Window, bool>(nameof(IsVisible), static window => window.IsVisible);

    /// <summary>Identifies the read-only <see cref="IsFocused"/> property.</summary>
    public static readonly DirectProperty<Window, bool> IsFocusedProperty =
        Property.RegisterDirect<Window, bool>(nameof(IsFocused), static window => window.IsFocused);

    private Rect _bounds;
    private bool _topMost;
    private readonly List<Window> _ownedWindows = [];

    /// <summary>Gets the owner for this lifetime, or null for an independent window.</summary>
    public Window? Owner { get; private set; }

    /// <summary>Gets the directly owned windows, including hidden windows and popups.</summary>
    public IReadOnlyList<Window> OwnedWindows { get; }

    /// <summary>Gets the surface assigned while the window is open.</summary>
    public Surface? Surface { get; private set; }

    /// <summary>Gets or sets the horizontal surface coordinate. NaN uses zero for ordinary windows and automatic placement for popups.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The specified coordinate is infinite.</exception>
    public double X
    {
        get;
        set => SetCoordinate(XProperty, ref field, value);
    } = double.NaN;

    /// <summary>Gets or sets the vertical surface coordinate. NaN uses zero for ordinary windows and automatic placement for popups.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The specified coordinate is infinite.</exception>
    public double Y
    {
        get;
        set => SetCoordinate(YProperty, ref field, value);
    } = double.NaN;

    /// <summary>Gets or sets the requested logical width, or NaN to use the measured content width.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The specified width is negative or infinite.</exception>
    public double Width
    {
        get;
        set => SetDimension(WidthProperty, ref field, value);
    } = double.NaN;

    /// <summary>Gets or sets the requested logical height, or NaN to use the measured content height.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The specified height is negative or infinite.</exception>
    public double Height
    {
        get;
        set => SetDimension(HeightProperty, ref field, value);
    } = double.NaN;

    /// <summary>Gets or sets the minimum logical width, which takes precedence over <see cref="MaxWidth"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The minimum width is negative or not finite.</exception>
    public double MinWidth
    {
        get;
        set => SetMinimumDimension(MinWidthProperty, ref field, value);
    }

    /// <summary>Gets or sets the minimum logical height, which takes precedence over <see cref="MaxHeight"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The minimum height is negative or not finite.</exception>
    public double MinHeight
    {
        get;
        set => SetMinimumDimension(MinHeightProperty, ref field, value);
    }

    /// <summary>Gets or sets the maximum logical width, or positive infinity for no upper limit.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The maximum width is negative or NaN.</exception>
    public double MaxWidth
    {
        get;
        set => SetMaximumDimension(MaxWidthProperty, ref field, value);
    } = double.PositiveInfinity;

    /// <summary>Gets or sets the maximum logical height, or positive infinity for no upper limit.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The maximum height is negative or NaN.</exception>
    public double MaxHeight
    {
        get;
        set => SetMaximumDimension(MaxHeightProperty, ref field, value);
    } = double.PositiveInfinity;

    /// <summary>Gets or sets whether this window fills its entire presentation surface.</summary>
    /// <remarks>The requested position, size and size limits apply again when this setting is disabled.</remarks>
    public bool FillSurface
    {
        get;
        set
        {
            VerifyPlacementChange();
            SetField(FillSurfaceProperty, ref field, value);
        }
    }

    /// <summary>Gets the actual layout rectangle in logical surface coordinates.</summary>
    public Rect Bounds => _bounds;

    /// <summary>Gets or sets whether the window stays above ordinary windows on its surface.</summary>
    /// <remarks>Owned windows stay above a topmost owner without changing their own setting. Popups remain above both layers.</remarks>
    /// <exception cref="InvalidOperationException">The window is a popup, the current background window, or controlled by its host.</exception>
    public bool TopMost
    {
        get => _topMost;
        set
        {
            var manager = Surface is null ? null : UIToolkit.WindowManager;
            if (this is Popup || ReferenceEquals(this, manager?.BackgroundWindow))
                throw new InvalidOperationException("The window has a fixed stacking order.");
            if (_topMost == value)
                return;

            if (manager is not null)
                manager.SetTopMost(this, value);
            else
                AssignTopMost(value);
        }
    }

    /// <summary>Gets whether the window is open, including while hidden.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>Gets whether this lifetime is modal, including while temporarily hidden.</summary>
    public bool IsModal => ModalSession is not null;

    /// <summary>Gets whether the window is shown.</summary>
    public bool IsVisible { get; internal set; }

    /// <summary>Gets whether the window has input focus.</summary>
    public bool IsFocused => IsOpen && IsVisible && ReferenceEquals(UIToolkit.WindowManager.FocusedWindow, this);

    internal DialogSession? ModalSession { get; private set; }
    internal bool WantsToBeVisible { get; private set; }
    internal Window? RequestedDialog { get; private set; }

    internal Rect? OutputBounds { get; set; }
    internal bool NeedsPlacement { get; private set; }

    /// <summary>Opens an independent window, restores a hidden window or activates a visible window.</summary>
    public void Show() => UIToolkit.WindowManager.Show(this);

    /// <summary>Shows this window on its owner's surface. Ownership lasts until the window closes.</summary>
    /// <param name="owner">The window that owns this window.</param>
    public void Show(Window owner) => UIToolkit.WindowManager.Show(this, owner);

    /// <summary>Shows this window modally and waits asynchronously for it to close.</summary>
    /// <param name="owner">The window whose input is blocked while this dialog is visible.</param>
    public virtual Task ShowModal(Window owner) => UIToolkit.WindowManager.ShowModal<object?>(this, owner);

    /// <summary>Hides the window without closing it.</summary>
    public void Hide()
    {
        if (Surface is not null)
            UIToolkit.WindowManager.Hide(this);
    }

    /// <summary>Requests keyboard focus for the visible window.</summary>
    public void Focus() => UIToolkit.WindowManager.Focus(this);

    /// <summary>Closes the window while retaining its content.</summary>
    public void Close()
    {
        if (Surface is not null)
            UIToolkit.WindowManager.Close(this);
    }

    private void SetCoordinate(DirectProperty<Window, double> property, ref double coordinate, double value)
    {
        VerifyPlacementChange();
        if (double.IsInfinity(value))
            throw new ArgumentOutOfRangeException(nameof(value), "Window coordinates must be NaN or finite.");
        SetField(property, ref coordinate, value);
    }

    private void SetDimension(DirectProperty<Window, double> property, ref double dimension, double value)
    {
        VerifyPlacementChange();
        if (value < 0 || double.IsInfinity(value))
            throw new ArgumentOutOfRangeException(nameof(value), "Window dimensions must be NaN or finite and non-negative.");
        SetField(property, ref dimension, value);
    }

    private void SetMinimumDimension(DirectProperty<Window, double> property, ref double dimension, double value)
    {
        VerifyPlacementChange();
        if (!double.IsFinite(value) || value < 0)
            throw new ArgumentOutOfRangeException(nameof(value), "Minimum window dimensions must be finite and non-negative.");
        SetField(property, ref dimension, value);
    }

    private void SetMaximumDimension(DirectProperty<Window, double> property, ref double dimension, double value)
    {
        VerifyPlacementChange();
        if (double.IsNaN(value) || value < 0)
            throw new ArgumentOutOfRangeException(nameof(value), "Maximum window dimensions must be non-negative or positive infinity.");
        SetField(property, ref dimension, value);
    }

    private protected void VerifyPlacementChange()
    {
        if (Surface is not null && UIToolkit.WindowManager.IsRegistered(this))
            UIToolkit.WindowManager.VerifyCanChange();
        VerifyNotTransitioningOrUpdatingLayout();
    }

    private protected void InvalidatePlacement() => NeedsPlacement = true;

    private void AssignBounds(Rect bounds)
    {
        NeedsPlacement = false;
        SetField(BoundsProperty, ref _bounds, bounds);
    }

    internal void AssignTopMost(bool value) => SetField(TopMostProperty, ref _topMost, value);

    internal void RequestVisibility(bool visible)
    {
        if (WantsToBeVisible == visible)
            return;

        if (IsModal)
        {
            var owner = Owner!;
            if (visible && owner.RequestedDialog is not null)
                throw new InvalidOperationException("The owner already has a modal dialog awaiting display.");
            owner.RequestedDialog = visible ? this : null;
        }

        WantsToBeVisible = visible;
    }

    internal void NotifyFocusChanged(bool previouslyFocused)
    {
        var focused = IsFocused;
        if (previouslyFocused != focused)
            RaisePropertyChanged(IsFocusedProperty, previouslyFocused, focused);
    }

    internal void NotifyVisibilityChanged(bool wasVisible)
    {
        if (wasVisible != IsVisible)
            RaisePropertyChanged(IsVisibleProperty, wasVisible, IsVisible);
    }

    /// <inheritdoc />
    protected override void VerifyMutationAccess()
    {
        if (Surface is not null)
            UIToolkit.VerifyAccess();
    }

    internal bool Contains(Point point) => OutputBounds is { } bounds &&
                                           point.X >= bounds.X && point.X < bounds.X + bounds.Width &&
                                           point.Y >= bounds.Y && point.Y < bounds.Y + bounds.Height;

    internal Point ToLocalOutput(Point point)
    {
        var bounds = OutputBounds.GetValueOrDefault();
        return new Point(point.X - bounds.X, point.Y - bounds.Y);
    }

    internal Rect ToOutputBounds(Rect bounds) => FillSurface
        ? CreateViewportBounds(Surface!.OutputSize)
        : new Rect(bounds.X * Scale, bounds.Y * Scale, bounds.Width * Scale, bounds.Height * Scale);
}
