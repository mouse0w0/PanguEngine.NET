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
            return blocked || ActivePopup is not null;

        var handled = window.ProcessPointerMoved(window.ToLocalOutput(position));
        return handled || ConsumesUnhandledInput(window);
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

        if (ActivePopup is { } popup && window is null)
        {
            if (popup.OutputBounds is not null)
                Close(RootPopup!);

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

        var content = window.Content;
        var switched = !ReferenceEquals(window, InputWindow);
        if (switched)
        {
            ChangeWindows(() =>
            {
                if (window is Popup && FindChildPopup(window) is { } child)
                    CloseWindow(child, restoreFocus: false);
                ActivateCore(window, restoreFocus: false);
            });
        }

        if (!ReferenceEquals(window, InputWindow) || !ReferenceEquals(window.Content, content))
            return true;

        SelectHoverWindow(window);
        if (!ReferenceEquals(window, InputWindow) || !ReferenceEquals(window.Content, content))
            return true;

        _pressedWindows[GetButtonIndex(button)] = window;
        var handled = window.ProcessPointerPressed(window.ToLocalOutput(position), button, modifiers);
        if (switched && ReferenceEquals(window, FocusedWindow) && ReferenceEquals(content, window.Content))
        {
            window.RestoreWindowFocus();
        }

        return handled || ConsumesUnhandledInput(window);
    }

    internal bool ProcessPointerReleased(Point position, MouseButton button, KeyModifiers modifiers)
    {
        UIToolkit.VerifyAccess();
        _pointerPosition = position;
        if (CloseUnavailablePopup())
            return true;

        if (InputWindow is null)
            return false;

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
        return handled || ConsumesUnhandledInput(window);
    }

    internal bool ProcessPointerWheel(Point position, double deltaX, double deltaY, KeyModifiers modifiers)
    {
        UIToolkit.VerifyAccess();
        _pointerPosition = position;
        if (CloseUnavailablePopup())
            return true;

        var window = GetPointerTarget(position, allowDrag: false, out var blocked);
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
        ActivePopup is not null || (window is not null && !ReferenceEquals(window, BackgroundWindow));

    private Window? GetPointerTarget(Point position, bool allowDrag, out bool blocked)
    {
        var target = (allowDrag ? GetDragWindow() : null) ?? HitWindow(position);
        blocked = target is not null && IsBlocked(target);
        return blocked ? null : target;
    }

    internal Window? HitWindow(Point position)
    {
        if (Surface is null || (Surface.OutputSize != Size.Zero && !ContainsOutputPoint(position.X, position.Y)))
        {
            return null;
        }

        var popup = ActivePopup;
        if (popup is { OutputBounds: null })
            return null;

        var backIndex = popup is null ? 0 : PopupStart;
        var windows = StackingOrder;
        for (var index = windows.Length - 1; index >= backIndex; index--)
        {
            var window = windows[index];
            if (window.IsVisible && window.IsOpen && window.Contains(position))
                return window;
        }

        return popup is null && BackgroundWindow is { } background && background.Contains(position) ? background : null;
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