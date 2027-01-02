using PanguEngine.Graphics;
using PanguEngine.Input;
using PanguEngine.Windowing;
using Silk.NET.Maths;

namespace PanguEngine.Tests.Windowing;

#pragma warning disable CS0067
/// <summary>Provides a window with controllable input and geometry for tests without a native desktop.</summary>
internal sealed class TestWindow(bool isPrimary = false) : PlatformWindow(isPrimary, 0)
{
    private bool _isFocused = true;
    private bool _isVisible = true;
    private WindowState _windowState;
    private Vector2D<int>? _framebufferSize;
    private Vector2D<float> _mousePosition;
    private KeyModifiers _keyModifiers;

    public override string Title { get; set; } = "";
    public override Vector2D<int> Position { get; set; }
    public override Vector2D<int> Size { get; set; }
    public override Vector2D<int> FramebufferSize => _framebufferSize ?? Size;
    public override Vector2D<int> FullSize => Size;
    public override Rectangle<int> BorderSize => default;
    public override bool IsFocused => _isFocused;

    public override bool IsVisible
    {
        get => _isVisible;
        set
        {
            if (_isVisible == value)
                return;
            _isVisible = value;
            RaiseVisibilityChanged(value);
        }
    }

    public override WindowState WindowState
    {
        get => _windowState;
        set
        {
            _windowState = value;
            StateChanged?.Invoke(this, value);
        }
    }

    public override WindowBorder WindowBorder { get; set; } = WindowBorder.Resizable;
    public override bool TopMost { get; set; }
    public override DisplayMonitor? Monitor => null;
    public override VideoMode VideoMode => VideoMode.Default;
    public override CursorState CursorState { get; set; }
    public override CursorShape CursorShape { get; set; }
    public override Vector2D<float> MousePosition => _mousePosition;
    public override KeyModifiers KeyModifiers => _keyModifiers;
    public override IReadOnlyList<Key> SupportedKeys => [];
    public override IReadOnlyList<MouseButton> SupportedMouseButtons => [];

    /// <summary>The error to report when enabling window events.</summary>
    internal Exception? EventRegistrationError { get; init; }

    /// <summary>The error to report when assigning window icons.</summary>
    internal Exception? IconError { get; init; }

    public override event Action<PlatformWindow, ResizeEventArgs>? Resize;
    public override event Action<PlatformWindow, FramebufferResizeEventArgs>? FramebufferResize;
    public override event Action<PlatformWindow, Vector2D<int>>? Move;
    public override event Action<PlatformWindow, WindowState>? StateChanged;
    public override event Action<PlatformWindow, FileDropEventArgs>? FileDrop;
    public override event Action<PlatformWindow, bool>? FocusChanged;
    public override event Action<PlatformWindow, KeyEventArgs>? KeyDown;
    public override event Action<PlatformWindow, KeyEventArgs>? KeyUp;
    public override event Action<PlatformWindow, MouseMoveEventArgs>? MouseMove;
    public override event Action<PlatformWindow, MouseClickEventArgs>? MouseDown;
    public override event Action<PlatformWindow, MouseClickEventArgs>? MouseUp;
    public override event Action<PlatformWindow, ScrollEventArgs>? Scroll;
    public override event Action<PlatformWindow, string>? TextInput;

    public override void Show() => IsVisible = true;
    public override void Hide() => IsVisible = false;

    public override void CenterOnScreen()
    {
    }

    public override void Focus()
    {
    }

    public override Vector2D<int> PointToClient(Vector2D<int> point) => point;
    public override Vector2D<int> PointToScreen(Vector2D<int> point) => point;
    public override Vector2D<int> PointToFramebuffer(Vector2D<int> point) => point;

    public override void SetWindowIcon(WindowIcon icon)
    {
    }

    /// <inheritdoc/>
    public override void SetWindowIcons(WindowIcon[] icons)
    {
        if (IconError is not null)
            throw IconError;
    }

    public override void SetDefaultIcon()
    {
    }

    public override bool IsKeyPressed(Key key) => false;
    public override bool IsMouseButtonPressed(MouseButton button) => false;

    public override void BeginTextInput()
    {
    }

    public override void EndTextInput()
    {
    }

    /// <inheritdoc/>
    internal override void RegisterEvents()
    {
        if (EventRegistrationError is not null)
            throw EventRegistrationError;
    }

    /// <inheritdoc/>
    internal override void StopEvents()
    {
    }

    /// <inheritdoc/>
    internal override void DestroyNativeWindow()
    {
    }

    /// <summary>Creates a window manager using the specified primary window and test presenters.</summary>
    internal static PlatformWindowManager CreateManager(TestWindow primary,
        Func<PlatformWindowOptions, PlatformWindow> createSecondary,
        Action? wake = null) =>
        new(new PlatformWindowOptions(), (options, main) => main ? primary : createSecondary(options),
            static (_, vSync) => new TestPresenter { VSync = vSync }, wake ?? (static () => { }));

    /// <summary>Sets the framebuffer size independently of the window's logical size.</summary>
    internal void SetFramebufferSize(Vector2D<int> size) => _framebufferSize = size;

    /// <summary>Sets the modifier state returned by input queries.</summary>
    internal void SetKeyModifiers(KeyModifiers modifiers) => _keyModifiers = modifiers;

    /// <summary>Sets the pointer position without raising a motion event.</summary>
    internal void SetMousePosition(Vector2D<float> position) => _mousePosition = position;

    /// <summary>Delivers a key press to the window's input subscribers.</summary>
    internal void RaiseKeyDown(KeyEventArgs args) => KeyDown?.Invoke(this, args);

    /// <summary>Delivers a key release to the window's input subscribers.</summary>
    internal void RaiseKeyUp(KeyEventArgs args) => KeyUp?.Invoke(this, args);

    /// <summary>Delivers committed text independently of key events.</summary>
    internal void RaiseTextInput(string text) => TextInput?.Invoke(this, text);

    /// <summary>Updates the pointer position before notifying motion subscribers.</summary>
    internal void RaiseMouseMove(MouseMoveEventArgs args)
    {
        _mousePosition = new Vector2D<float>(args.X, args.Y);
        MouseMove?.Invoke(this, args);
    }

    /// <summary>Updates the pointer position before delivering a button press.</summary>
    internal void RaiseMouseDown(MouseClickEventArgs args)
    {
        _mousePosition = new Vector2D<float>(args.X, args.Y);
        MouseDown?.Invoke(this, args);
    }

    /// <summary>Updates the pointer position before delivering a button release.</summary>
    internal void RaiseMouseUp(MouseClickEventArgs args)
    {
        _mousePosition = new Vector2D<float>(args.X, args.Y);
        MouseUp?.Invoke(this, args);
    }

    /// <summary>Delivers a wheel event at the current pointer position.</summary>
    internal void RaiseScroll(ScrollEventArgs args) => Scroll?.Invoke(this, args);

    /// <summary>Updates the focus state before notifying focus subscribers.</summary>
    internal void RaiseFocusChanged(bool focused)
    {
        _isFocused = focused;
        FocusChanged?.Invoke(this, focused);
    }

    private sealed class TestPresenter : Presenter
    {
        private bool _destroyed;

        public override bool IsDestroyed => _destroyed;
        public override uint Width => 1;
        public override uint Height => 1;
        public override TextureFormat ColorFormat => throw new NotSupportedException();
        public override uint MaxFramesInFlight => 1;
        internal override bool VSync { get; set; }

        public override Frame BeginFrame() => throw new NotSupportedException();
        public override bool TryBeginFrame(out Frame frame) => throw new NotSupportedException();
        public override void EndFrame(Frame frame) => throw new NotSupportedException();

        /// <summary>Frame submission is unavailable for test windows.</summary>
        internal override bool TryEndFrame(Frame frame) => throw new NotSupportedException();

        /// <inheritdoc/>
        internal override void Destroy() => _destroyed = true;
    }
}
#pragma warning restore CS0067