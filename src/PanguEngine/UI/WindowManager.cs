using PanguEngine.UI.Drawing;

namespace PanguEngine.UI;

/// <summary>Manages presentation, stacking order, focus and input for logical UI windows.</summary>
public sealed partial class WindowManager
{
    private const int MaxLayoutPasses = 16;
    private readonly List<Window> _windows = [];
    private Window[]? _stackingOrder;
    private bool _hostFocused = true;
    private bool _changingWindows;
    private bool _preparingLayout;
    private bool _drawing;
    private bool _destroyed;

    internal WindowManager()
    {
    }

    /// <summary>Gets the presentation surface of the current host, if attached.</summary>
    public Surface? Surface { get; private set; }

    /// <summary>Gets the window displayed beneath all regular windows, if any.</summary>
    public Window? BackgroundWindow { get; private set; }

    /// <summary>Gets the window that currently receives keyboard and text input.</summary>
    public Window? FocusedWindow => _hostFocused ? InputWindow : null;

    internal Window? InputWindow { get; private set; }
    internal bool IsDirect => Surface is null;
    internal event Action<Window?, Window?>? InputWindowChanged;
    internal event Action? BackgroundCloseRequested;

    private Popup? ActivePopup => _windows.Count == 0 ? null : _windows[^1] as Popup;
    private Popup? RootPopup => ActivePopup is null ? null : (Popup)_windows[PopupStart];

    private int PopupStart
    {
        get
        {
            var index = _windows.Count;
            while (index > 0 && _windows[index - 1] is Popup)
                index--;
            return index;
        }
    }

    private Popup? FindChildPopup(Window owner)
    {
        for (var popup = ActivePopup; popup is not null; popup = popup.Owner as Popup)
        {
            if (ReferenceEquals(popup.Owner, owner))
                return popup;
        }

        return null;
    }

    internal Surface CreateSurface()
    {
        UIToolkit.VerifyInitialized();
        VerifyCanChange();
        if (Surface is not null || _windows.Count != 0)
            throw new InvalidOperationException("The UI window manager already has an active host.");

        return Surface = new Surface();
    }

    internal bool Hosts(Surface surface) => ReferenceEquals(Surface, surface);

    internal bool IsRegistered(Window window)
    {
        if (ReferenceEquals(BackgroundWindow, window))
            return true;

        foreach (var candidate in _windows)
        {
            if (ReferenceEquals(candidate, window))
                return true;
        }

        return false;
    }

    /// <summary>Shows a window, preserving its owner if it is already open.</summary>
    public void Show(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        ShowCore(window, window.Owner);
    }

    /// <summary>Shows a window owned by another window on this host.</summary>
    public void Show(Window window, Window owner)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(owner);
        ShowCore(window, owner);
    }

    private void ShowCore(Window window, Window? owner, DialogSession? dialog = null)
    {
        VerifyCanChange();
        if (window is Popup)
            throw new InvalidOperationException("Open a popup using Popup.Show or OpenPopup.");
        if (owner is Popup)
            throw new InvalidOperationException("A popup can only own another popup.");
        if (window.IsOpen && dialog is not null)
            throw new InvalidOperationException("Close the window before starting another dialog.");
        if (window.IsOpen && (!IsRegistered(window) || !ReferenceEquals(window.Owner, owner)))
            throw new InvalidOperationException("Close the window before changing its owner or host.");

        if (window.IsOpen)
        {
            if (!ReferenceEquals(window, BackgroundWindow))
                ChangeWindows(() => RestoreBranch(window));
            return;
        }

        window.VerifyCanRegister();
        if (owner is not null)
            VerifyOwner(owner);
        ChangeWindows(() =>
        {
            if (dialog is not null && RootPopup is { } popup && IsInBranch(popup, owner!))
                CloseWindow(popup, restoreFocus: false);
            var activate = ActivePopup is null ||
                           (dialog is not null && IsInBranch(InputWindow, owner!));
            if (activate && InputWindow is not null)
            {
                SelectWindow(null);
                window.VerifyCanRegister();
            }

            RegisterWindow(window, owner, activate, dialog);
        });
    }

    private void VerifyOwner(Window owner)
    {
        if (!IsRegistered(owner) || !CanActivate(owner))
            throw new InvalidOperationException("The owner must be a visible, unblocked window of this manager.");
    }

    private static void ShowBranch(Window window)
    {
        if (window.IsVisible || !window.WantsToBeVisible)
            return;

        window.IsVisible = true;
        window.NotifyVisibilityChanged(false);
        foreach (var child in window.OwnedWindows)
            ShowBranch(child);
    }

    /// <summary>Hides a regular window without ending its lifetime.</summary>
    public void Hide(Window window)
    {
        VerifyRegularWindow(window);
        if (ReferenceEquals(window, BackgroundWindow))
            throw new InvalidOperationException("The background window cannot be hidden.");
        window.RequestVisibility(false);
        if (!window.IsVisible)
            return;

        ChangeWindows(() =>
        {
            var hadFocus = IsInBranch(InputWindow, window);
            if (RootPopup is { } popup && IsInBranch(popup, window))
                CloseWindow(popup, restoreFocus: false);
            HideBranch(window);
            if (hadFocus && InputWindow is null)
                SelectWindow(FindFallbackWindow(), restoreFocus: true);
        });
    }

    private void HideBranch(Window window)
    {
        foreach (var child in window.OwnedWindows)
        {
            if (child.IsVisible)
                HideBranch(child);
        }

        if (ReferenceEquals(InputWindow, window))
            SelectWindow(null);
        ForgetPointerTarget(window);
        window.ClearWindowHover();
        window.IsVisible = false;
        window.OutputBounds = null;
        window.NotifyVisibilityChanged(true);
    }

    /// <summary>Closes a window and releases its presentation surface.</summary>
    public void Close(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (window.Surface is null)
            return;
        VerifyCanChange();
        if (ReferenceEquals(window, BackgroundWindow))
        {
            if (BackgroundCloseRequested is { } requestClose)
                requestClose();
            else
                SetBackgroundWindow(null);
            return;
        }

        ChangeWindows(() => CloseWindow(window, restoreFocus: true));
    }

    internal void SetTopMost(Window window, bool value)
    {
        if (!IsRegistered(window))
            throw new InvalidOperationException("The window is not registered with this manager.");
        ChangeWindows(() => window.AssignTopMost(value));
    }

    /// <summary>Requests keyboard focus for a visible window and raises it within its layer.</summary>
    public void Focus(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        VerifyCanChange();
        if (!CanFocusWindow(window))
            throw new InvalidOperationException("The UI window cannot receive focus.");

        ChangeWindows(() => ActivateCore(window, restoreFocus: true));
    }

    internal bool TryFocusElement(Window window, UIElement target)
    {
        if (!_hostFocused || !CanChangeWindows || !CanFocusWindow(window))
            return false;

        var previous = InputWindow;
        var focused = false;
        ChangeWindows(() =>
        {
            ActivateCore(window, restoreFocus: false);
            focused = CanFocusWindow(window) && window.FocusElement(target);
            if (!focused)
                SelectWindow(previous, restoreFocus: true);
        }, refreshPointer: false);
        return focused;
    }

    private bool CanFocusWindow(Window window)
    {
        if (!IsRegistered(window) || !CanActivate(window))
            return false;

        for (var current = window; current is Popup popup; current = popup.Owner!)
        {
            if (!popup.HasAvailableOwner)
                return false;
        }

        return RootPopup is not { } root || window is Popup || ReferenceEquals(root.Owner, window);
    }

    /// <summary>Opens a popup with the given owner element without taking keyboard focus.</summary>
    public void OpenPopup(Popup popup, UIElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        var owner = element.Window ??
                    throw new InvalidOperationException("The popup owner element must belong to a window.");
        OpenPopupCore(popup, owner, element);
    }

    /// <summary>Opens a popup relative to the owner window without taking keyboard focus.</summary>
    public void OpenPopup(Popup popup, Window owner) => OpenPopupCore(popup, owner, null);

    private void OpenPopupCore(Popup popup, Window owner, UIElement? ownerElement)
    {
        ArgumentNullException.ThrowIfNull(popup);
        ArgumentNullException.ThrowIfNull(owner);
        VerifyCanChange();
        VerifyTargets();
        ChangeWindows(() =>
        {
            var previous = owner is Popup ? FindChildPopup(owner) : RootPopup;
            if (previous is not null)
            {
                CloseWindow(previous, restoreFocus: true);
                VerifyTargets();
            }

            popup.OwnerElement = ownerElement;
            popup.SetHostedRounding(owner.UseLayoutRounding);
            RegisterWindow(popup, owner, activate: false);
        });
        return;

        void VerifyTargets()
        {
            popup.VerifyCanRegister();
            VerifyOwner(owner);
            if (ownerElement is not null && !owner.IsInputStateCurrent(ownerElement))
                throw new InvalidOperationException("The popup owner element must be available in the owner window.");
        }
    }

    internal void SetBackgroundWindow(Window? window)
    {
        if (ReferenceEquals(window, BackgroundWindow))
            return;

        ChangeWindows(() =>
        {
            if (window is not null && (Surface is null || window is Popup))
                throw new InvalidOperationException(
                    "A background window requires a host surface and a regular window.");
            window?.VerifyCanRegister();
            if (BackgroundWindow is not null)
                CloseBackgroundWindow();

            if (window is not null)
                OpenBackgroundWindow(window);
            else if (InputWindow is null)
                SelectWindow(FindFallbackWindow(), restoreFocus: true);
        }, refreshPointer: false);
    }

    private void OpenBackgroundWindow(Window window)
    {
        InputWindow ??= window;
        try
        {
            window.OpenCore(Surface!);
        }
        catch
        {
            if (ReferenceEquals(InputWindow, window))
                InputWindow = null;
            throw;
        }

        window.PointerCursorChanged += OnWindowPointerCursorChanged;
        BackgroundWindow = window;
    }

    private void CloseBackgroundWindow()
    {
        var window = BackgroundWindow!;
        window.VerifyCanClose();
        BackgroundWindow = null;
        CloseOwnedWindows(window);
        UnregisterWindow(window);
    }

    internal void OnContentChanged(Window window)
    {
        if (FindChildPopup(window) is { OwnerElement: not null } popup)
            Close(popup);
    }

    private void CloseOwnedWindows(Window owner)
    {
        while (owner.OwnedWindows.Count > 0)
            CloseWindow(owner.OwnedWindows[^1], restoreFocus: false);
    }

    private static bool IsInBranch(Window? window, Window root)
    {
        for (var current = window; current is not null; current = current.Owner)
        {
            if (ReferenceEquals(current, root))
                return true;
        }

        return false;
    }

    private void CloseWindow(Window window, bool restoreFocus)
    {
        window.VerifyCanClose();
        var wasActive = restoreFocus && IsInBranch(InputWindow, window);
        var owner = window.Owner;
        CloseOwnedWindows(window);
        _windows.Remove(window);
        try
        {
            UnregisterWindow(window);
        }
        finally
        {
            if (wasActive && InputWindow is null)
            {
                if (owner is not null && CanActivate(owner))
                    ActivateCore(owner, restoreFocus: true);
                else
                    SelectWindow(FindFallbackWindow(), restoreFocus: true);
            }
        }
    }

    private void RegisterWindow(Window window, Window? owner, bool activate, DialogSession? dialog = null)
    {
        _windows.Insert(window is Popup ? _windows.Count : PopupStart, window);
        if (activate)
            InputWindow = window;
        var surface = owner?.Surface ?? Surface ?? new Surface();
        window.OpenCore(surface, owner, dialog);
        window.PointerCursorChanged += OnWindowPointerCursorChanged;
    }

    private void UnregisterWindow(Window window)
    {
        var wasFocused = window.IsFocused;
        if (ReferenceEquals(InputWindow, window))
            InputWindow = null;
        ForgetPointerTarget(window);
        window.PointerCursorChanged -= OnWindowPointerCursorChanged;
        var dialog = window.ModalSession;
        if (dialog is not null)
            _closedDialogs.Add(dialog);

        try
        {
            window.CloseCore(wasFocused);
        }
        catch (Exception error) when (dialog is not null)
        {
            dialog.Error = error;
            throw;
        }
    }

    private static bool CanActivate(Window window) =>
        window.IsVisible && window.IsOpen && !IsBlocked(window);

    private Window[] StackingOrder =>
        _changingWindows ? BuildStackingOrder() : _stackingOrder ??= BuildStackingOrder();

    private Window[] BuildStackingOrder() =>
        _windows.OrderBy(window => window is Popup ? 2 : IsTopMost(window) ? 1 : 0).ToArray();

    private bool IsTopMost(Window window)
    {
        for (var current = window;
             current is not null && !ReferenceEquals(current, BackgroundWindow);
             current = current.Owner)
        {
            if (current.TopMost || (current.IsModal && BlocksTopMostWindow(current)))
                return true;
        }

        return false;
    }

    private static bool BlocksTopMostWindow(Window dialog) =>
        dialog.Owner!.OwnedWindows.Any(sibling =>
            !ReferenceEquals(sibling, dialog) && HasVisibleTopMostWindow(sibling));

    private static bool HasVisibleTopMostWindow(Window window) =>
        window.IsVisible && (window.TopMost || window.OwnedWindows.Any(HasVisibleTopMostWindow));

    private Window? FindFallbackWindow()
    {
        var windows = StackingOrder;
        for (var index = windows.Length - 1; index >= 0; index--)
        {
            var window = windows[index];
            if (CanActivate(window))
                return window;
        }

        return BackgroundWindow is { } background && CanActivate(background) ? background : null;
    }

    private void ActivateCore(Window window, bool restoreFocus)
    {
        BringToFront(window);
        SelectWindow(window, restoreFocus);
    }

    private void BringToFront(Window window)
    {
        if (window is Popup || ReferenceEquals(window, BackgroundWindow))
            return;

        if (window.OwnedWindows.Count > 0)
        {
            var branch = _windows.Where(candidate => IsInBranch(candidate, window)).ToArray();
            foreach (var member in branch)
                _windows.Remove(member);
            _windows.InsertRange(PopupStart, branch);
        }
        else if (_windows.Remove(window))
            _windows.Insert(PopupStart, window);
    }

    private void SelectWindow(Window? window, bool restoreFocus = false)
    {
        var previous = InputWindow;
        if (ReferenceEquals(previous, window))
            return;

        var previouslyFocused = previous?.IsFocused == true;
        InputWindow = window;
        if (previous is not null)
        {
            ForgetPointerTarget(previous);
            previous.SuspendWindowInput();
        }

        if (_hostFocused && restoreFocus)
            window?.RestoreWindowFocus();
        previous?.NotifyFocusChanged(previouslyFocused);
        window?.NotifyFocusChanged(false);
    }

    private void ChangeWindows(Action change, bool refreshPointer = true)
    {
        VerifyCanChange();
        var previousInput = InputWindow;
        var previousCursor = PointerCursor;
        _changingWindows = true;
        try
        {
            change();
        }
        finally
        {
            _stackingOrder = null;
            _changingWindows = false;
            foreach (var dialog in _closedDialogs)
                dialog.Complete();
            _closedDialogs.Clear();
        }

        PublishInputWindowChanged(previousInput);
        if (PointerCursor != previousCursor && (refreshPointer || ReferenceEquals(previousInput, InputWindow)))
            PointerCursorChanged?.Invoke(this, EventArgs.Empty);
        if (refreshPointer)
            RefreshPointer();
    }

    private void PublishInputWindowChanged(Window? previousInput)
    {
        if (!ReferenceEquals(previousInput, InputWindow))
            InputWindowChanged?.Invoke(previousInput, InputWindow);
    }

    internal void PrepareFrame()
    {
        VerifyCanChange();
        var surface = Surface!;
        for (var pass = 0; pass < MaxLayoutPasses; pass++)
        {
            CloseUnavailablePopup();
            var bounds = surface.Bounds;
            _preparingLayout = true;
            try
            {
                BackgroundWindow?.PrepareLayout();
                foreach (var window in _windows)
                {
                    if (!window.IsVisible)
                        continue;
                    if (window is Popup popup)
                        popup.SetHostedRounding(popup.Owner!.UseLayoutRounding);
                    window.PrepareLayout();
                }
            }
            finally
            {
                _preparingLayout = false;
            }

            RefreshPointer();
            CloseUnavailablePopup();
            if (bounds == surface.Bounds && !NeedsWindowLayout())
                return;
        }

        throw new InvalidOperationException($"UI window layout did not stabilize after {MaxLayoutPasses} passes.");
    }

    private bool NeedsWindowLayout()
    {
        if (BackgroundWindow is { } background && NeedsLayout(background))
            return true;

        foreach (var window in _windows)
        {
            if (window.IsVisible && NeedsLayout(window))
                return true;
        }

        return false;
    }

    private static bool NeedsLayout(Window window) =>
        window.NeedsPlacement || window.OutputBounds != window.ToOutputBounds(window.Bounds) ||
        window is Popup popup && popup.UseLayoutRounding != popup.Owner!.UseLayoutRounding ||
        window.Content is { IsStyleSubtreeValid: false } or { IsMeasureValid: false } or { IsArrangeValid: false };

    internal void AppendDrawCommands(DrawCommandList commands)
    {
        VerifyCanChange();
        _drawing = true;
        try
        {
            if (BackgroundWindow is { OutputBounds: { } output } background)
                commands.AppendWindow(background, output);
            foreach (var window in StackingOrder)
            {
                if (window is { IsVisible: true, OutputBounds: { } bounds })
                    commands.AppendWindow(window, bounds);
            }
        }
        finally
        {
            _drawing = false;
        }
    }

    private bool CloseUnavailablePopup()
    {
        for (var index = PopupStart; index < _windows.Count; index++)
        {
            var popup = (Popup)_windows[index];
            if (popup.HasAvailableOwner)
                continue;

            ChangeWindows(() => CloseWindow(popup, restoreFocus: true));
            return true;
        }

        return false;
    }

    internal void DetachSurface() => ChangeWindows(() =>
    {
        if (BackgroundWindow is not null)
            CloseBackgroundWindow();
        while (_windows.Count > 0)
            CloseWindow(_windows[^1], restoreFocus: false);

        Surface = null;
        BackgroundCloseRequested = null;
        _hostFocused = true;
        _hoverWindow = null;
        _pointerPosition = null;
        Array.Clear(_pressedWindows);
    }, refreshPointer: false);

    internal void Shutdown()
    {
        VerifyCanChange();
        if (Surface is not null)
            throw new InvalidOperationException("Detach the client UI surface before shutdown.");
        if (_windows.Count != 0)
            DetachSurface();
        _destroyed = true;
    }

    private void VerifyRegularWindow(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        VerifyCanChange();
        if (!IsRegistered(window) || window is Popup)
            throw new InvalidOperationException("The window is not a regular window of this manager.");
    }

    internal bool CanChangeWindows => !_changingWindows && !_preparingLayout && !_drawing;

    internal void VerifyCanChange()
    {
        ObjectDisposedException.ThrowIf(_destroyed, this);
        UIToolkit.VerifyAccess();
        if (!CanChangeWindows)
            throw new InvalidOperationException("The UI window manager is performing another window operation.");
    }
}
