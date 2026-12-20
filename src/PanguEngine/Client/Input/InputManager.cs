using PanguEngine.Client.UI;
using PanguEngine.Input;
using PanguEngine.UI;
using PanguEngine.Windowing;
using Silk.NET.Maths;

namespace PanguEngine.Client.Input;

/// <summary>
/// Routes client window input through UI and logical input contexts.
/// </summary>
public sealed class InputManager
{
    private readonly PlatformWindow _platformWindow;
    private readonly WindowManager _windows;
    private readonly UIManager _ui;
    private readonly InputRouter _router;
    private InputContext? _windowContext;
    private IDisposable? _windowActivation;
    private Vector2D<float> _pointerPosition;
    private bool _hasPointerPosition;
    private Vector2D<float> _mouseBaseline;
    private bool _hasMouseBaseline;
    private bool _restorePointerCapture;
    private int _suspendCount;
    private int _uiTopologyVersion;
    private bool _suppressTextInput;
    // Keeps a topology-changing key from producing repeated text in the newly focused input.
    private Key? _suppressTextInputKey;
    private bool _started;
    private bool _destroying;
    private bool _destroyed;

    /// <summary>
    /// Creates a client input manager without subscribing to window events.
    /// </summary>
    /// <param name="window">The client window.</param>
    /// <param name="uiManager">The client UI manager.</param>
    /// <param name="bindings">The runtime input bindings.</param>
    public InputManager(
        PlatformWindow window,
        UIManager uiManager,
        InputBindingMap bindings)
    {
        _platformWindow = window;
        _windows = uiManager.Windows;
        _ui = uiManager;
        Bindings = bindings;
        _router = new InputRouter(bindings);
    }

    /// <summary>The mutable runtime input bindings.</summary>
    public InputBindingMap Bindings { get; }

    /// <summary>Whether the pointer is captured for relative movement.</summary>
    public bool IsPointerCaptured { get; private set; }

    internal event Action? StateInvalidated
    {
        add => _router.StateInvalidated += value;
        remove => _router.StateInvalidated -= value;
    }

    /// <summary>
    /// Starts routing window and UI events.
    /// </summary>
    public void Start()
    {
        VerifyNotDestroyed();
        if (_started)
            throw new InvalidOperationException("The client input manager has already started.");

        _router.FreezeHandlers();
        _platformWindow.KeyDown += OnKeyDown;
        _platformWindow.KeyUp += OnKeyUp;
        _platformWindow.TextInput += OnTextInput;
        _platformWindow.MouseMove += OnMouseMove;
        _platformWindow.MouseDown += OnMouseDown;
        _platformWindow.MouseUp += OnMouseUp;
        _platformWindow.Scroll += OnScroll;
        _platformWindow.FocusChanged += OnFocusChanged;
        _windows.InputWindowChanged += OnInputWindowChanged;
        _windows.PointerCursorChanged += OnPointerCursorChanged;
        _started = true;
        OnInputWindowChanged(null, _windows.InputWindow);
    }

    /// <summary>
    /// Activates an input context until the returned token is disposed.
    /// </summary>
    public IDisposable ActivateContext(InputContext context)
    {
        VerifyNotDestroyed();
        var routerActivation = _router.ActivateContext(context);
        if (context.PointerCapturePolicy == PointerCapturePolicy.Suspend)
            BeginPointerSuspend();

        return new CallbackToken(() =>
        {
            try
            {
                routerActivation.Dispose();
            }
            finally
            {
                if (context.PointerCapturePolicy == PointerCapturePolicy.Suspend)
                    EndPointerSuspend();
            }
        });
    }

    /// <summary>
    /// Registers an input action handler before input routing starts.
    /// </summary>
    public void RegisterHandler(
        InputAction action,
        Func<InputActionEvent, InputHandling> handler,
        int priority = 0)
    {
        VerifyNotDestroyed();
        _router.RegisterHandler(action, handler, priority);
    }

    /// <summary>Gets the current value of a logical input action.</summary>
    public InputActionValue GetValue(InputAction action)
    {
        VerifyNotDestroyed();
        return _router.GetValue(action);
    }

    /// <summary>
    /// Attempts to capture the pointer for relative movement.
    /// </summary>
    /// <returns>Whether the pointer is captured.</returns>
    public bool TryCapturePointer()
    {
        VerifyNotDestroyed();
        if (_destroying || _suspendCount > 0 || !_platformWindow.IsFocused)
            return false;
        if (IsPointerCaptured)
            return true;

        IsPointerCaptured = true;
        _platformWindow.CursorState = CursorState.Disabled;
        if (_hasPointerPosition)
        {
            _mouseBaseline = _pointerPosition;
            _hasMouseBaseline = true;
        }
        else
        {
            _hasMouseBaseline = false;
        }

        return true;
    }

    /// <summary>
    /// Releases the captured pointer and cancels pending suspend restoration.
    /// </summary>
    public void ReleasePointer()
    {
        VerifyNotDestroyed();
        _restorePointerCapture = false;
        ReleasePointerCore();
    }

    /// <summary>
    /// Stops input routing and restores the normal pointer state.
    /// </summary>
    public void Destroy()
    {
        if (_destroyed || _destroying)
            return;

        _destroying = true;
        try
        {
            _restorePointerCapture = false;
            _suspendCount = 0;
            _router.Destroy();
        }
        finally
        {
            _windowActivation?.Dispose();
            _windowActivation = null;
            if (_started)
            {
                _platformWindow.KeyDown -= OnKeyDown;
                _platformWindow.KeyUp -= OnKeyUp;
                _platformWindow.TextInput -= OnTextInput;
                _platformWindow.MouseMove -= OnMouseMove;
                _platformWindow.MouseDown -= OnMouseDown;
                _platformWindow.MouseUp -= OnMouseUp;
                _platformWindow.Scroll -= OnScroll;
                _platformWindow.FocusChanged -= OnFocusChanged;
                _windows.InputWindowChanged -= OnInputWindowChanged;
                _windows.PointerCursorChanged -= OnPointerCursorChanged;
            }

            ReleasePointerCore();
            _started = false;
            _destroying = false;
            _destroyed = true;
        }
    }

    private void OnKeyDown(PlatformWindow window, KeyEventArgs args)
    {
        if (_suppressTextInputKey is { } suppressedKey && suppressedKey != args.Key)
            _suppressTextInputKey = null;

        var source = InputSource.FromKey(args.Key);
        _router.BeginInputEvent();
        _router.RecordPress(source, args.Modifiers);
        var topologyVersion = _uiTopologyVersion;
        var handled = _windows.Hosts(_ui.Surface) && _windows.ProcessKeyDown(args.Key, args.Modifiers, args.IsRepeat);
        _router.RoutePress(source, args.IsRepeat || handled || topologyVersion != _uiTopologyVersion);
        _router.EndInputEvent();
        if (topologyVersion != _uiTopologyVersion)
            _suppressTextInputKey = args.Key;
    }

    private void OnKeyUp(PlatformWindow window, KeyEventArgs args)
    {
        if (_suppressTextInputKey == args.Key)
            _suppressTextInputKey = null;

        var source = InputSource.FromKey(args.Key);
        _router.BeginInputEvent();
        _router.RecordRelease(source, args.Modifiers);
        if (_windows.Hosts(_ui.Surface))
            _ = _windows.ProcessKeyUp(args.Key, args.Modifiers, args.IsRepeat);
        _router.RouteRelease(source);
        _router.EndInputEvent();
    }

    private void OnTextInput(PlatformWindow window, string text)
    {
        if (!_suppressTextInput && _suppressTextInputKey is null && _windows.Hosts(_ui.Surface))
            _windows.ProcessTextInput(text);
    }

    internal void BeginEventPump()
    {
        _suppressTextInput = !_windows.Hosts(_ui.Surface) || _windows.FocusedWindow is null;
    }

    internal void EndEventPump() => _suppressTextInput = false;

    private void OnMouseMove(PlatformWindow window, MouseMoveEventArgs args)
    {
        _router.BeginInputEvent();
        var position = new Vector2D<float>(args.X, args.Y);
        _pointerPosition = position;
        _hasPointerPosition = true;
        var delta = _hasMouseBaseline ? position - _mouseBaseline : Vector2D<float>.Zero;
        _mouseBaseline = position;
        _hasMouseBaseline = true;
        var topologyVersion = _uiTopologyVersion;
        var handled = TryRoutePointer(
            args.X,
            args.Y,
            static (manager, point) => manager.ProcessPointerMoved(point));
        _router.RouteSample(
            InputSource.MouseMove,
            new Vector2D<double>(delta.X, delta.Y),
            _platformWindow.KeyModifiers,
            handled || topologyVersion != _uiTopologyVersion);
        _router.EndInputEvent();
    }

    private void OnMouseDown(PlatformWindow window, MouseClickEventArgs args)
    {
        var source = InputSource.FromMouseButton(args.Button);
        var modifiers = _platformWindow.KeyModifiers;
        _router.BeginInputEvent();
        _pointerPosition = new Vector2D<float>(args.X, args.Y);
        _hasPointerPosition = true;
        _router.RecordPress(source, modifiers);
        var topologyVersion = _uiTopologyVersion;
        var handled = TryRoutePointer(
            args.X,
            args.Y,
            (manager, point) => manager.ProcessPointerPressed(point, args.Button, modifiers));
        _router.RoutePress(source, handled || topologyVersion != _uiTopologyVersion);
        _router.EndInputEvent();
    }

    private void OnMouseUp(PlatformWindow window, MouseClickEventArgs args)
    {
        var source = InputSource.FromMouseButton(args.Button);
        var modifiers = _platformWindow.KeyModifiers;
        _router.BeginInputEvent();
        _pointerPosition = new Vector2D<float>(args.X, args.Y);
        _hasPointerPosition = true;
        _router.RecordRelease(source, modifiers);
        _ = TryRoutePointer(
            args.X,
            args.Y,
            (manager, point) => manager.ProcessPointerReleased(point, args.Button, modifiers));
        _router.RouteRelease(source);
        _router.EndInputEvent();
    }

    private void OnScroll(PlatformWindow window, ScrollEventArgs args)
    {
        _router.BeginInputEvent();
        var topologyVersion = _uiTopologyVersion;
        var mousePosition = _platformWindow.MousePosition;
        var modifiers = _platformWindow.KeyModifiers;
        var handled = TryRoutePointer(
            mousePosition.X,
            mousePosition.Y,
            (manager, point) => manager.ProcessPointerWheel(point, args.X, args.Y, modifiers));
        _router.RouteSample(
            InputSource.MouseWheel,
            new Vector2D<double>(args.X, args.Y),
            modifiers,
            handled || topologyVersion != _uiTopologyVersion);
        _router.EndInputEvent();
    }

    private void OnFocusChanged(PlatformWindow window, bool focused)
    {
        if (!focused)
        {
            _suppressTextInputKey = null;
            _router.Reset();
            _restorePointerCapture = false;
            ReleasePointerCore();
        }

        if (_windows.Hosts(_ui.Surface))
            _windows.ProcessFocusChanged(focused);

        ApplyPointerCursor();
    }

    private void OnInputWindowChanged(Window? previous, Window? current)
    {
        if (!_windows.Hosts(_ui.Surface))
        {
            if (_windowContext is null)
                return;

            current = null;
        }

        var context = current switch
        {
            null => null,
            GameMenu menu when ReferenceEquals(menu, _ui.CurrentMenu) => menu.InputContext,
            _ => BuiltinInputContexts.Ui
        };
        _router.BeginInputEvent();
        _router.NotifyUiTopologyChanged(_windowContext);
        var topologyVersion = ++_uiTopologyVersion;
        if (!ReferenceEquals(context, _windowContext))
        {
            var oldActivation = _windowActivation;
            _windowActivation = null;
            _windowContext = null;
            oldActivation?.Dispose();

            if (topologyVersion == _uiTopologyVersion && context is not null)
            {
                var activation = ActivateContext(context);
                if (topologyVersion == _uiTopologyVersion)
                {
                    _windowActivation = activation;
                    _windowContext = context;
                }
                else
                {
                    activation.Dispose();
                }
            }
        }

        if (topologyVersion == _uiTopologyVersion && !_destroying && !_destroyed)
        {
            ApplyPointerCursor();
            SynchronizePointerCursorPosition();
        }

        _router.EndInputEvent();
    }

    private void OnPointerCursorChanged(object? sender, EventArgs args)
    {
        if (_started && !_destroying && !_destroyed && _windows.Hosts(_ui.Surface))
            ApplyPointerCursor();
    }

    private void ApplyPointerCursor()
    {
        _platformWindow.CursorShape = _started && !_destroying && !_destroyed &&
                                      _platformWindow.IsFocused && _windows.Hosts(_ui.Surface)
            ? _windows.PointerCursor
            : CursorShape.Arrow;
    }

    private bool CanRoutePointer => _windows.Hosts(_ui.Surface) &&
                                    (!IsPointerCaptured || _windows.InputWindow is not null);

    private void SynchronizePointerCursorPosition()
    {
        if (!_started || _destroying || _destroyed || !_platformWindow.IsFocused || !CanRoutePointer)
            return;

        var position = _platformWindow.MousePosition;
        if (TryGetFramebufferPosition(position.X, position.Y, out var framebufferPosition))
            _windows.SynchronizePointerPosition(framebufferPosition);
    }

    private bool TryRoutePointer(
        float x,
        float y,
        Func<WindowManager, Point, bool> route)
    {
        if (!CanRoutePointer || !TryGetFramebufferPosition(x, y, out var position))
            return false;

        return route(_windows, position);
    }

    private bool TryGetFramebufferPosition(float x, float y, out Point position)
    {
        var windowSize = _platformWindow.Size;
        var framebufferSize = _platformWindow.FramebufferSize;
        if (windowSize.X <= 0 || windowSize.Y <= 0
                              || framebufferSize.X <= 0 || framebufferSize.Y <= 0)
        {
            position = default;
            return false;
        }

        position = new Point(
            (double)x * framebufferSize.X / windowSize.X,
            (double)y * framebufferSize.Y / windowSize.Y);
        return true;
    }

    private void BeginPointerSuspend()
    {
        if (_suspendCount++ != 0)
            return;
        _restorePointerCapture = IsPointerCaptured;
        ReleasePointerCore();
    }

    private void EndPointerSuspend()
    {
        if (_destroyed || _destroying || _suspendCount == 0)
            return;
        if (--_suspendCount != 0)
            return;

        var restore = _restorePointerCapture;
        _restorePointerCapture = false;
        if (restore && _platformWindow.IsFocused)
            _ = TryCapturePointer();
    }

    private void ReleasePointerCore()
    {
        var wasCaptured = IsPointerCaptured;
        IsPointerCaptured = false;
        _hasMouseBaseline = false;
        _platformWindow.CursorState = CursorState.Normal;
        ApplyPointerCursor();
        if (wasCaptured)
            SynchronizePointerCursorPosition();
    }

    private void VerifyNotDestroyed()
    {
        ObjectDisposedException.ThrowIf(_destroyed, this);
    }

    private sealed class CallbackToken(Action callback) : IDisposable
    {
        private Action? _callback = callback;

        public void Dispose() => Interlocked.Exchange(ref _callback, null)?.Invoke();
    }
}
