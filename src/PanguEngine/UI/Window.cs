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

    /// <summary>Identifies the requested position in surface coordinates.</summary>
    public static readonly DirectProperty<Window, Point?> PositionProperty =
        Property.RegisterDirect<Window, Point?>(nameof(Position),
            static window => window.Position, static (window, value) => window.Position = value,
            onChanged: static (window, _, _) => window.InvalidatePlacement());

    /// <summary>Identifies the requested logical size.</summary>
    public static readonly DirectProperty<Window, Size?> SizeProperty =
        Property.RegisterDirect<Window, Size?>(nameof(Size),
            static window => window.Size, static (window, value) => window.Size = value,
            onChanged: static (window, _, _) => window.InvalidatePlacement());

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

    /// <summary>Gets or sets the desired surface position, or null for the origin or automatic popup placement.</summary>
    public Point? Position
    {
        get;
        set
        {
            VerifyPlacementChange();
            SetField(PositionProperty, ref field, value);
        }
    }

    /// <summary>Gets or sets the desired logical size, or null to measure the window's content.</summary>
    public Size? Size
    {
        get;
        set
        {
            VerifyPlacementChange();
            if (value is { } size && (!double.IsFinite(size.Width) || !double.IsFinite(size.Height)))
                throw new ArgumentOutOfRangeException(nameof(value), "Window dimensions must be finite.");
            SetField(SizeProperty, ref field, value);
        }
    }

    /// <summary>Gets or sets whether this window fills its entire presentation surface.</summary>
    /// <remarks>The requested position and size are retained and apply again when this setting is disabled.</remarks>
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
            if (this is Popup || ReferenceEquals(this, Manager?.BackgroundWindow))
                throw new InvalidOperationException("The window has a fixed stacking order.");
            if (_topMost == value)
                return;

            if (GetAttachedManager() is { } manager)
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
    public bool IsFocused => IsOpen && IsVisible && ReferenceEquals(Manager?.FocusedWindow, this);

    internal WindowManager? Manager { get; private set; }
    internal DialogSession? ModalSession { get; private set; }
    internal bool WantsToBeVisible { get; private set; }
    internal Window? RequestedDialog { get; private set; }

    internal Rect? OutputBounds { get; set; }
    internal bool NeedsPlacement { get; private set; }

    /// <summary>Opens an independent window, restores a hidden window or activates a visible window.</summary>
    public void Show() => (Manager ?? UIToolkit.WindowManager).Show(this);

    /// <summary>Shows this window on its owner's surface. Ownership lasts until the window closes.</summary>
    /// <param name="owner">The window that owns this window.</param>
    public void Show(Window owner) => GetOwnerManager(owner).Show(this, owner);

    /// <summary>Shows this window modally and waits asynchronously for it to close.</summary>
    /// <param name="owner">The window whose input is blocked while this dialog is visible.</param>
    public virtual Task ShowModal(Window owner) => GetOwnerManager(owner).ShowModal<object?>(this, owner);

    private protected static WindowManager GetOwnerManager(Window owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        return owner.Manager ??
               throw new InvalidOperationException("The owner must be registered with a window manager.");
    }

    /// <summary>Hides the window without closing it.</summary>
    public void Hide() => GetAttachedManager()?.Hide(this);

    /// <summary>Requests keyboard focus for the visible window.</summary>
    public void Focus() => (Manager ?? UIToolkit.WindowManager).Focus(this);

    /// <summary>Closes the window while retaining its content.</summary>
    public void Close() => GetAttachedManager()?.Close(this);

    private WindowManager? GetAttachedManager()
    {
        if (Manager is null && Surface is not null)
            throw new InvalidOperationException("The window is controlled by its host.");
        return Manager;
    }

    private protected void VerifyPlacementChange()
    {
        Manager?.VerifyCanChange();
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
