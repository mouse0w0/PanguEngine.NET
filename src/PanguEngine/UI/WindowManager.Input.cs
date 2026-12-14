using PanguEngine.Input;
using PanguEngine.Windowing;

namespace PanguEngine.UI;

public sealed partial class WindowManager
{
    private readonly Window?[] _pressedWindows =
        new Window?[(int)MouseButton.Button12 - (int)MouseButton.Left + 1];

    private Window? _hoverWindow;
    private Point? _pointerPosition;

    internal CursorShape PointerCursor => _hoverWindow?.PointerCursor ?? CursorShape.Arrow;

    internal event EventHandler? PointerCursorChanged;

    internal void SynchronizePointerPosition(Point position)
    {
        if (Surface is null)
            return;

        UIToolkit.VerifyAccess();
        _pointerPosition = position;
        RefreshPointer();
    }

    internal bool ProcessPointerMoved(Point position)
    {
        UIToolkit.VerifyAccess();
        _pointerPosition = position;
        if (CloseUnavailablePopup())
            return true;

        var window = GetPointerTarget(position, allowDrag: true, out var blocked);
        SelectHoverWindow(window);
        if (window is not { IsOpen: true } || !ReferenceEquals(_hoverWindow, window))
            return blocked || HasAutoClosingPopup();

        var handled = window.ProcessPointerMoved(window.ToLocalOutput(position));
        return handled || ConsumesUnhandledPointerInput(window);
    }

    internal bool ProcessPointerPressed(Point position, MouseButton button, KeyModifiers modifiers)
    {
        UIToolkit.VerifyAccess();
        _pointerPosition = position;
        if (CloseUnavailablePopup())
            return true;

        var window = GetPointerTarget(position, allowDrag: false, out var blocked);
        if (blocked)
        {
            SelectHoverWindow(null);
            return true;
        }

        var content = window?.Content;
        Popup? closing = null;
        for (var popup = ActivePopup; popup is not null; popup = popup.Owner as Popup)
        {
            if (ReferenceEquals(window, popup) ||
                ReferenceEquals(window, popup.Owner) && popup.HitsFocusedOwnerElement(position))
                break;
            if (popup.AutoClose)
                closing = popup;
        }

        if (closing is not null)
        {
            Close(closing);

            if (window is null)
                return true;
        }

        if (window is null)
        {
            if (BackgroundWindow is { FillSurface: true, OutputBounds: null })
                return true;
            if (InputWindow is null)
                return false;

            ChangeWindows(() => SelectWindow(null));
            return true;
        }

        var switched = window is not Popup && !ReferenceEquals(window, InputWindow);
        if (switched)
            ChangeWindows(() => ActivateCore(window, restoreFocus: false));

        if (!StillReceivesPress())
            return true;

        SelectHoverWindow(window);
        if (!StillReceivesPress())
            return true;

        _pressedWindows[GetButtonIndex(button)] = window;
        var handled = window.ProcessPointerPressed(window.ToLocalOutput(position), button, modifiers);
        if (switched && ReferenceEquals(window, FocusedWindow) && ReferenceEquals(content, window.Content))
        {
            window.RestoreWindowFocus();
        }

        return handled || ConsumesUnhandledPointerInput(window);

        bool StillReceivesPress() => ReferenceEquals(window.Content, content) &&
                                     ReferenceEquals(HitWindow(position), window) && !IsBlocked(window);
    }

    internal bool ProcessPointerReleased(Point position, MouseButton button, KeyModifiers modifiers)
    {
        UIToolkit.VerifyAccess();
        _pointerPosition = position;
        if (CloseUnavailablePopup())
            return true;

        var index = GetButtonIndex(button);
        var window = _pressedWindows[index];
        _pressedWindows[index] = null;
        if (window is null && HitWindow(position) is { } hit && IsBlocked(hit))
        {
            SelectHoverWindow(null);
            return true;
        }

        var handled = window?.ProcessPointerReleased(window.ToLocalOutput(position), button, modifiers) ?? false;
        RefreshPointer();
        return handled || ConsumesUnhandledPointerInput(window);
    }

    internal bool ProcessPointerWheel(Point position, double deltaX, double deltaY, KeyModifiers modifiers)
    {
        UIToolkit.VerifyAccess();
        _pointerPosition = position;
        if (CloseUnavailablePopup())
            return true;

        var window = GetPointerTarget(position, allowDrag: false, out var blocked, allowOutsidePopups: false);
        SelectHoverWindow(window);
        if (window is not { IsOpen: true } || !ReferenceEquals(_hoverWindow, window))
            return blocked || ActivePopup is not null;

        var handled = window.ProcessPointerWheel(window.ToLocalOutput(position), deltaX, deltaY, modifiers);
        return handled || ConsumesUnhandledInput(window);
    }

    internal bool ProcessKeyDown(Key key, KeyModifiers modifiers, bool isRepeat)
    {
        UIToolkit.VerifyAccess();
        if (CloseUnavailablePopup())
            return true;

        if (key == Key.Escape && (ActivePopup ?? FindFocusedDialog(FocusedWindow)) is { } dismiss)
        {
            if (!isRepeat)
                Close(dismiss);
            return true;
        }

        var window = FocusedWindow;
        var handled = window?.ProcessKeyDown(key, modifiers, isRepeat) ?? false;
        return handled || ConsumesUnhandledInput(window);
    }

    internal bool ProcessKeyUp(Key key, KeyModifiers modifiers, bool isRepeat)
    {
        UIToolkit.VerifyAccess();
        return CloseUnavailablePopup() || (FocusedWindow?.ProcessKeyUp(key, modifiers, isRepeat) ?? false);
    }

    internal void ProcessTextInput(string text)
    {
        UIToolkit.VerifyAccess();
        if (!CloseUnavailablePopup())
            FocusedWindow?.ProcessTextInput(text);
    }

    internal void ProcessFocusChanged(bool focused)
    {
        VerifyCanChange();
        var previousFocus = FocusedWindow;
        _hostFocused = focused;
        if (focused)
        {
            if (previousFocus is null)
                FocusedWindow?.NotifyFocusChanged(false);
            return;
        }

        _pointerPosition = null;
        var input = InputWindow;
        var hovered = _hoverWindow;
        var previousCursor = PointerCursor;
        _hoverWindow = null;
        Array.Clear(_pressedWindows);
        var popup = RootPopup;
        var popupHadFocus = popup is not null && IsInBranch(input, popup);
        if (popup is not null)
        {
            ChangeWindows(() =>
            {
                var parent = popup.Owner!;
                CloseWindow(popup, restoreFocus: false);
                if (popupHadFocus)
                    SelectWindow(CanActivate(parent) ? parent : FindFallbackWindow());
            });
        }

        if (!popupHadFocus)
            input?.ProcessFocusChanged(false);

        if (hovered is { IsOpen: true } && !ReferenceEquals(hovered, input))
            hovered.ClearWindowHover();
        previousFocus?.NotifyFocusChanged(true);
        if (PointerCursor != previousCursor)
            PointerCursorChanged?.Invoke(this, EventArgs.Empty);
    }

    private bool ConsumesUnhandledInput(Window? window) =>
        ActivePopup is not null || IsForegroundWindow(window);

    private bool ConsumesUnhandledPointerInput(Window? window) =>
        IsForegroundWindow(window) || HasAutoClosingPopup();

    private bool IsForegroundWindow(Window? window) => window is not null && !ReferenceEquals(window, BackgroundWindow);

    private bool HasAutoClosingPopup()
    {
        for (var popup = ActivePopup; popup is not null; popup = popup.Owner as Popup)
        {
            if (popup.AutoClose)
                return true;
        }

        return false;
    }

    private Window? GetPointerTarget(Point position, bool allowDrag, out bool blocked, bool allowOutsidePopups = true)
    {
        var target = (allowDrag ? GetDragWindow() : null) ?? HitWindow(position, allowOutsidePopups);
        blocked = target is not null && IsBlocked(target);
        return blocked ? null : target;
    }

    internal Window? HitWindow(Point position, bool allowOutsidePopups = true)
    {
        if (Surface is null || (Surface.OutputSize != Size.Zero && !ContainsOutputPoint(position.X, position.Y)))
        {
            return null;
        }

        var popupStart = PopupStart;
        var windows = StackingOrder;
        if (HitLayer(popupStart, windows.Length) is { } popupHit)
            return popupHit;

        for (var popup = ActivePopup; popup is not null; popup = popup.Owner as Popup)
        {
            if (popup.HitsFocusedOwnerElement(position))
                return popup.Owner;
        }

        if (ActivePopup is not null && (!allowOutsidePopups || HasAutoClosingPopup()))
            return null;

        return HitLayer(0, popupStart) ??
               (BackgroundWindow is { } background && background.Contains(position) ? background : null);

        Window? HitLayer(int start, int end)
        {
            for (var index = end - 1; index >= start; index--)
            {
                var window = windows[index];
                if (window.IsVisible && window.IsOpen && window.Contains(position))
                    return window;
            }

            return null;
        }
    }

    internal bool ContainsOutputPoint(double x, double y) =>
        Surface is { } surface && x >= 0 && x < surface.OutputSize.Width && y >= 0 && y < surface.OutputSize.Height;

    private Window? GetDragWindow()
    {
        foreach (var window in _pressedWindows)
        {
            if (window is not null)
                return window;
        }

        return null;
    }

    private void RefreshPointer()
    {
        if (_pointerPosition is not { } position)
            return;

        var window = GetPointerTarget(position, allowDrag: true, out _);
        SelectHoverWindow(window);
        if (window is { IsOpen: true } && ReferenceEquals(_hoverWindow, window))
            window.SynchronizePointerPosition(window.ToLocalOutput(position));
    }

    private void SelectHoverWindow(Window? window)
    {
        var previous = _hoverWindow;
        if (ReferenceEquals(previous, window))
            return;

        var previousCursor = PointerCursor;
        _hoverWindow = window;
        previous?.ClearWindowHover();
        if (PointerCursor != previousCursor)
            PointerCursorChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ForgetPointerTarget(Window window)
    {
        if (ReferenceEquals(_hoverWindow, window))
            _hoverWindow = null;

        for (var index = 0; index < _pressedWindows.Length; index++)
        {
            if (ReferenceEquals(_pressedWindows[index], window))
                _pressedWindows[index] = null;
        }
    }

    private void OnWindowPointerCursorChanged(object? sender, EventArgs args)
    {
        if (ReferenceEquals(sender, _hoverWindow))
            PointerCursorChanged?.Invoke(this, EventArgs.Empty);
    }

    private static int GetButtonIndex(MouseButton button)
    {
        Window.VerifyMouseButton(button);
        return (int)button - (int)MouseButton.Left;
    }
}
