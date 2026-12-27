namespace PanguEngine.UI;

public partial class Window
{
    private const int MaxLayoutPasses = 16;
    private bool _isClosing;

    private UIElement? _root;
    private int _operationDepth;
    private bool _isInteractionActive;
    private bool _isTransitioning;
    private bool _isPreparingStyleSheets;

    /// <summary>
    /// Initializes a logical window with optional content.
    /// </summary>
    /// <param name="root">The initial root element, or null to create an empty window.</param>
    public Window(UIElement? root = null)
    {
        OwnedWindows = _ownedWindows.AsReadOnly();
        _scale = UIToolkit.DefaultScale;
        Content = root;
    }

    /// <summary>
    /// Gets or sets the root element of this window.
    /// </summary>
    /// <remarks>
    /// Assigning an element moves it from its current parent or window. Closing preserves ownership.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// Thrown during conflicting layout or drawing operations, or in Debug builds when an involved open window
    /// is accessed from outside the host UI thread.
    /// </exception>
    public UIElement? Content
    {
        get => _root;
        set => SetRoot(value);
    }

    /// <summary>
    /// Invoked before the window starts accepting input.
    /// </summary>
    protected virtual void OnOpening()
    {
    }

    /// <summary>
    /// Invoked after the window opens.
    /// </summary>
    protected virtual void OnOpened()
    {
    }

    /// <summary>
    /// Invoked before the window closes.
    /// </summary>
    protected virtual void OnClosing()
    {
    }

    /// <summary>
    /// Invoked after the window closes.
    /// </summary>
    protected virtual void OnClosed()
    {
    }

    internal void OpenCore(Surface surface, Window? owner = null, DialogSession? dialog = null)
    {
        _isTransitioning = true;
        try
        {
            Owner = owner;
            owner?._ownedWindows.Add(this);
            ModalSession = dialog;
            RequestVisibility(true);
            IsVisible = true;
            AttachSurface(surface);
            if (FillSurface)
                AssignBounds(surface.Bounds);
            BeginOpening();
            RaisePropertyChanged(SurfaceProperty, null, surface);
            if (owner is not null)
                RaisePropertyChanged(OwnerProperty, null, owner);
            if (dialog is not null)
                RaisePropertyChanged(IsModalProperty, false, true);
            OnOpening();
            ActivateInteraction();
            OnOpened();
            if (FillSurface && Bounds != surface.Bounds)
                AssignBounds(surface.Bounds);
            NotifyVisibilityChanged(false);
            NotifyFocusChanged(false);
        }
        finally
        {
            EndLifecycleTransition();
        }
    }

    internal void CloseCore(bool wasFocused)
    {
        var wasVisible = IsVisible;
        try
        {
            BeginClosing();
            NotifyFocusChanged(wasFocused);
            OnClosing();
            CancelPendingPointerInput();
            OnClosed();
            var owner = Owner;
            var surface = Surface!;
            var wasModal = IsModal;
            ReleasePresentation();
            if (wasModal)
                RaisePropertyChanged(IsModalProperty, true, false);
            if (owner is not null)
                RaisePropertyChanged(OwnerProperty, owner, null);
            RaisePropertyChanged(SurfaceProperty, surface, null);
            NotifyVisibilityChanged(wasVisible);
        }
        finally
        {
            if (IsModal)
                ReleasePresentation();
            EndLifecycleTransition();
        }
    }

    private void ReleasePresentation()
    {
        _windowFocus = null;
        OutputBounds = null;
        RequestVisibility(false);
        IsVisible = false;
        Owner?._ownedWindows.Remove(this);
        Owner = null;
        ModalSession = null;
        DetachSurface(Surface!);
        ResetOpenState();
    }

    internal bool IsUpdating { get; private set; }

    /// <summary>
    /// Updates styles and layout for this window.
    /// </summary>
    /// <param name="viewportSize">The viewport size in output coordinates.</param>
    /// <remarks>
    /// Call on the host UI thread after the toolkit update and game frame callbacks, before recording drawing commands.
    /// The client host prepares all windows on its shared surface automatically.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the window is not open, is changing lifecycle state, is already updating or drawing,
    /// or its layout does not stabilize. Also thrown in Debug builds when accessed from outside the host UI thread.
    /// </exception>
    public void PrepareFrame(Size viewportSize) => PrepareFrame(viewportSize, usePlacement: false);

    internal void PrepareLayout()
    {
        if (PrepareFrame(Surface!.OutputSize, usePlacement: !FillSurface) is not { } bounds)
            return;

        OutputBounds = ToOutputBounds(bounds);
        AssignBounds(bounds);
    }

    private static double ResolveDimension(double requested, double automatic, double minimum, double maximum) =>
        Math.Clamp(double.IsNaN(requested) ? automatic : requested, minimum, Math.Max(minimum, maximum));

    private protected Size GetRequestedLayoutSize(Size available)
    {
        return new Size(
            MeasureConstraint(Width, available.Width, MinWidth, MaxWidth),
            MeasureConstraint(Height, available.Height, MinHeight, MaxHeight));

        double MeasureConstraint(double requested, double space, double minimum, double maximum)
        {
            var length = ResolveDimension(requested, space, minimum, maximum);
            if (!UseLayoutRounding || (double.IsNaN(requested) && length == space))
                return length;
            return LayoutHelper.RoundLayoutValueUp(length, Scale);
        }
    }

    private protected virtual Size? GetWindowConstraint(Size viewport) => GetRequestedLayoutSize(viewport);

    internal virtual Rect PlaceWindow(Size desired, Size viewport)
    {
        var bounds = new Rect(
            double.IsNaN(X) ? 0 : X,
            double.IsNaN(Y) ? 0 : Y,
            ResolveDimension(Width, desired.Width, MinWidth, MaxWidth),
            ResolveDimension(Height, desired.Height, MinHeight, MaxHeight));
        return UseLayoutRounding ? LayoutHelper.RoundLayoutRect(bounds, Scale) : bounds;
    }

    private Rect? PrepareFrame(Size viewportSize, bool usePlacement)
    {
        CreateViewportBounds(viewportSize);
        BeginUpdate();
        try
        {
            if (!IsWindowActive())
                return null;

            if (UIToolkit.WindowManager.IsDirect && Owner is null)
                Surface!.Resize(viewportSize);

            return UpdateLayout(viewportSize, usePlacement);
        }
        finally
        {
            EndUpdate();
        }
    }

    /// <summary>Begins an update operation on this window.</summary>
    private protected void BeginUpdate()
    {
        VerifyNotTransitioningOrUpdatingLayout();
        if (IsUpdating)
            throw new InvalidOperationException("The UI window is already updating.");

        BeginRuntimeOperation();
        IsUpdating = true;
    }

    /// <summary>Ends the current update operation.</summary>
    private protected void EndUpdate()
    {
        IsUpdating = false;
        EndRuntimeOperation();
    }

    private Rect? UpdateLayout(Size viewportSize, bool usePlacement)
    {
        for (var pass = 0; pass < MaxLayoutPasses; pass++)
        {
            if (!IsWindowActive())
                return Rect.Zero;

            if (UIToolkit.WindowManager.IsDirect && Owner is null)
                AssignBounds(Surface!.Bounds);

            var scale = Scale;
            var logicalViewportSize = new Size(viewportSize.Width / scale, viewportSize.Height / scale);
            var measureConstraint = usePlacement ? GetWindowConstraint(logicalViewportSize) : logicalViewportSize;
            if (measureConstraint is not { } availableSize)
                return null;
            if (Content is not { } root)
                return usePlacement
                    ? PlaceWindow(default, logicalViewportSize)
                    : CreateViewportBounds(logicalViewportSize);

            Rect slot;

            IsUpdatingLayout = true;
            try
            {
                root.UpdateStyles();
                var reference = usePlacement
                    ? new Size(
                        double.IsNaN(Width) && MinWidth < MaxWidth ? double.PositiveInfinity : availableSize.Width,
                        double.IsNaN(Height) && MinHeight < MaxHeight ? double.PositiveInfinity : availableSize.Height)
                    : logicalViewportSize;
                root.Measure(availableSize, reference);
                if (!root.IsStyleSubtreeValid || !root.IsMeasureValid) continue;

                slot = usePlacement
                    ? PlaceWindow(root.DesiredSize, logicalViewportSize)
                    : CreateViewportBounds(logicalViewportSize);
                root.Arrange(new Rect(0, 0, slot.Size));
            }
            finally
            {
                IsUpdatingLayout = false;
            }

            if (!root.IsStyleSubtreeValid || !root.IsMeasureValid || !root.IsArrangeValid)
                continue;

            if (UIToolkit.WindowManager.IsDirect)
                RefreshPointerAfterLayout();
            if (!IsWindowActive() || Content is null || ReferenceEquals(Content, root) && root.IsStyleSubtreeValid &&
                root.IsMeasureValid && root.IsArrangeValid)
                return slot;
        }

        var stage = Content switch
        {
            { IsStyleSubtreeValid: false } => "Style",
            { IsMeasureValid: false } => "Measure",
            { IsArrangeValid: false } => "Arrange",
            _ => "Root/Scale coordination"
        };
        throw new InvalidOperationException(
            $"UI layout did not stabilize for {GetType().FullName} after {MaxLayoutPasses} passes ({stage}).");
    }

    internal void VerifyOwnerThread() => VerifyOwnerThreadCore();

    internal void VerifyTreeAccess()
    {
        if (IsOpen || _isClosing)
            VerifyOwnerThreadCore();
    }

    internal virtual void VerifyCanClose()
    {
        VerifyOwnerThread();
        VerifyNotTransitioningOrUpdatingLayout();
    }

    internal bool IsUpdatingLayout { get; private set; }

    private void SetRoot(UIElement? root)
    {
        if (ReferenceEquals(_root, root))
            return;

        var sourceWindow = root?.Window;
        var rootOriginalParent = root?.Parent;
        var targetOperation = false;
        var sourceOperation = false;
        InputStateCleanupSnapshot? targetSnapshot = null;
        InputStateCleanupSnapshot? sourceSnapshot = null;
        try
        {
            targetOperation = BeginRootTransferOperation();
            if (sourceWindow is not null && !ReferenceEquals(sourceWindow, this))
                sourceOperation = sourceWindow.BeginRootTransferOperation();

            if (root is not null)
            {
                if (rootOriginalParent is not null)
                {
                    rootOriginalParent.Children.Remove(root);
                    if (root.Parent is not null || root.Window is not null)
                        throw new InvalidOperationException("The UI node was attached during removal notification.");
                }

                if (sourceWindow is not null && ReferenceEquals(sourceWindow._root, root))
                    sourceWindow._root = null;
            }

            var oldRoot = _root;
            var oldRootWindow = oldRoot?.Window;
            _root = null;
            oldRoot?.SetWindowRecursive(null);
            _root = root;
            root?.SetWindowRecursive(this);
            var notifications = new UIElement.ReferenceNotifications(defer: true);
            if (oldRoot is not null && !ReferenceEquals(oldRootWindow, oldRoot.Window))
                oldRoot.ResetLayoutSubtree(ref notifications);
            if (root is not null && !ReferenceEquals(sourceWindow, root.Window))
                root.ResetLayoutSubtree(ref notifications);
            oldRoot?.InvalidateTreeStructure();
            root?.InvalidateTreeStructure();

            oldRoot?.InvalidateStyleSubtree();
            root?.InvalidateStyleSubtree();

            if (targetOperation)
                targetSnapshot = CommitInputStateAfterTreeChange();
            if (sourceOperation)
                sourceSnapshot = sourceWindow!.CommitInputStateAfterTreeChange();

            if (targetSnapshot is not null)
                NotifyInputStateLoss(targetSnapshot);

            if (sourceSnapshot is not null)
                sourceWindow!.NotifyInputStateLoss(sourceSnapshot);

            if (sourceWindow is not null && rootOriginalParent is null && !ReferenceEquals(sourceWindow, this))
                sourceWindow.ContentChanged(root, null);
            ContentChanged(oldRoot, root);
            notifications.Flush();
        }
        finally
        {
            if (sourceOperation)
                sourceWindow!.EndRuntimeOperation();
            if (targetOperation)
                EndRuntimeOperation();
        }
    }

    private void ContentChanged(UIElement? previous, UIElement? current)
    {
        _windowFocus = null;
        NeedsPlacement = true;
        if (Surface is not null)
            UIToolkit.WindowManager.OnContentChanged(this);
        RaisePropertyChanged(ContentProperty, previous, current);
    }

    private bool BeginRootTransferOperation()
    {
        VerifyNotPreparingStyleSheets();
        if (IsOpen || _isClosing)
            VerifyOwnerThreadCore();
        if (IsDrawing)
        {
            throw new InvalidOperationException(
                "Window content cannot change while drawing commands are generated.");
        }

        if (IsUpdatingLayout)
            throw new InvalidOperationException("Window content cannot change during layout.");
        if (!IsOpen && !_isClosing)
            return false;
        _operationDepth++;
        return true;
    }

    private void BeginOpening()
    {
        _isInteractionActive = false;
        _isClosing = false;
        IsOpen = true;
        RaisePropertyChanged(IsOpenProperty, false, true);
    }

    internal virtual void VerifyCanRegister()
    {
        UIToolkit.VerifyInitialized();
        UIToolkit.VerifyAccess();
        VerifyNotPreparingStyleSheets();
        if (IsUpdatingLayout)
            throw new InvalidOperationException("The UI window cannot open during layout or style application.");
        if (Surface is not null || _isClosing)
            throw new InvalidOperationException("The UI window is already open or has not completed closing.");
        if (_isTransitioning || _operationDepth != 0)
            throw new InvalidOperationException("The previous UI window operation has not completed.");
    }

    private void VerifyOwnerThreadCore()
    {
        if (!IsOpen && !_isClosing)
            throw new InvalidOperationException("The UI window is not open or closing.");
        UIToolkit.VerifyAccess();
    }

    private void BeginRuntimeOperation()
    {
        VerifyOwnerThreadCore();
        _operationDepth++;
    }

    internal bool BeginRuntimeOperationIfOpen()
    {
        if (!IsOpen && !_isClosing)
            return false;

        VerifyOwnerThreadCore();
        _operationDepth++;
        return true;
    }

    internal void EndRuntimeOperation() => _operationDepth--;

    private void EndLifecycleTransition() => _isTransitioning = false;

    private void ActivateInteraction() => _isInteractionActive = true;

    private void BeginClosing()
    {
        _isTransitioning = true;
        _isInteractionActive = false;
        MarkClosing();
    }

    internal void DeactivateForClose()
    {
        VerifyOwnerThreadCore();
        MarkClosing();
    }

    private void MarkClosing()
    {
        var wasOpen = IsOpen;
        _isClosing = true;
        IsOpen = false;
        if (wasOpen)
            RaisePropertyChanged(IsOpenProperty, true, false);
    }

    private void ResetOpenState()
    {
        _isInteractionActive = false;
        _isClosing = false;
    }

    private void VerifyNotTransitioningOrUpdatingLayout()
    {
        VerifyNotPreparingStyleSheets();
        if (_isTransitioning)
            throw new InvalidOperationException("The UI window is already changing lifecycle state.");
        if (IsUpdatingLayout)
            throw new InvalidOperationException("The UI window cannot change lifecycle state during layout.");
        if (IsDrawing)
        {
            throw new InvalidOperationException(
                "The UI window cannot change lifecycle state while drawing commands are generated.");
        }
    }

    internal static Rect CreateViewportBounds(Size viewportSize) =>
        new(0, 0, viewportSize);
}