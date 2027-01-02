using PanguEngine.Graphics;
using PanguEngine.Input;
using Silk.NET.Maths;

namespace PanguEngine.Windowing;

/// <summary>
/// Abstract base class for platform windows, providing properties and events for window management, input, and rendering.
/// </summary>
public abstract class PlatformWindow
{
    private PlatformWindowManager? _manager;

    /// <summary>Sets the window's role and target frame rate before the presenter is attached.</summary>
    internal PlatformWindow(bool isPrimary, double framesPerSecond)
    {
        IsPrimary = isPrimary;
        FramesPerSecond = framesPerSecond;
    }

    ~PlatformWindow() => _manager?.EnqueueFinalized(this);

    /// <summary>Whether this window is the primary window.</summary>
    public bool IsPrimary { get; }

    /// <summary>Whether the window has been destroyed.</summary>
    public bool IsDestroyed { get; private set; }

    /// <summary>The window title.</summary>
    public abstract string Title { get; set; }

    /// <summary>The window position in screen coordinates.</summary>
    public abstract Vector2D<int> Position { get; set; }

    /// <summary>The window size in screen coordinates.</summary>
    public abstract Vector2D<int> Size { get; set; }

    /// <summary>The framebuffer size in pixels.</summary>
    public abstract Vector2D<int> FramebufferSize { get; }

    /// <summary>The full window size including platform decorations.</summary>
    public abstract Vector2D<int> FullSize { get; }

    /// <summary>The platform decoration border sizes around the client area.</summary>
    public abstract Rectangle<int> BorderSize { get; }

    /// <summary>Whether the window has input focus.</summary>
    public abstract bool IsFocused { get; }

    /// <summary>Whether the window is visible.</summary>
    public abstract bool IsVisible { get; set; }

    /// <summary>The current window state.</summary>
    public abstract WindowState WindowState { get; set; }

    /// <summary>The window border style.</summary>
    public abstract WindowBorder WindowBorder { get; set; }

    /// <summary>Whether the window should stay above other windows.</summary>
    public abstract bool TopMost { get; set; }

    /// <summary>The monitor that currently contains the window, if available.</summary>
    public abstract DisplayMonitor? Monitor { get; }

    /// <summary>The current monitor video mode for the window.</summary>
    public abstract VideoMode VideoMode { get; }

    /// <summary>The presenter associated with this window for its lifetime.</summary>
    public Presenter Presenter { get; private set; } = null!;

    /// <summary>The target frames per second for rendering.</summary>
    public double FramesPerSecond { get; set; }

    /// <summary>Whether vertical synchronization is requested for presentation.</summary>
    public bool VSync
    {
        get => Presenter.VSync;
        set => Presenter.VSync = value;
    }

    /// <summary>The cursor visibility and behavior mode.</summary>
    public abstract CursorState CursorState { get; set; }

    /// <summary>The standard cursor shape.</summary>
    public abstract CursorShape CursorShape { get; set; }

    /// <summary>The current mouse position in window coordinates.</summary>
    public abstract Vector2D<float> MousePosition { get; }

    /// <summary>The key modifiers currently pressed.</summary>
    public abstract KeyModifiers KeyModifiers { get; }

    /// <summary>The keyboard keys supported by the current input backend.</summary>
    public abstract IReadOnlyList<Key> SupportedKeys { get; }

    /// <summary>The mouse buttons supported by the current input backend.</summary>
    public abstract IReadOnlyList<MouseButton> SupportedMouseButtons { get; }

    /// <summary>Raised when the window or framebuffer is resized.</summary>
    public abstract event Action<PlatformWindow, ResizeEventArgs>? Resize;

    /// <summary>Raised when the framebuffer size changes.</summary>
    public abstract event Action<PlatformWindow, FramebufferResizeEventArgs>? FramebufferResize;

    /// <summary>Raised when the window position changes.</summary>
    public abstract event Action<PlatformWindow, Vector2D<int>>? Move;

    /// <summary>Raised when the window state changes.</summary>
    public abstract event Action<PlatformWindow, WindowState>? StateChanged;

    /// <summary>Raised after the window visibility changes.</summary>
    public event Action<PlatformWindow, bool>? VisibilityChanged;

    /// <summary>Raised when files are dropped onto the window.</summary>
    public abstract event Action<PlatformWindow, FileDropEventArgs>? FileDrop;

    /// <summary>Raised when the window gains or loses focus.</summary>
    public abstract event Action<PlatformWindow, bool>? FocusChanged;

    /// <summary>Raised when a key is pressed.</summary>
    public abstract event Action<PlatformWindow, KeyEventArgs>? KeyDown;

    /// <summary>Raised when a key is released.</summary>
    public abstract event Action<PlatformWindow, KeyEventArgs>? KeyUp;

    /// <summary>Raised when the mouse cursor moves.</summary>
    public abstract event Action<PlatformWindow, MouseMoveEventArgs>? MouseMove;

    /// <summary>Raised when a mouse button is pressed.</summary>
    public abstract event Action<PlatformWindow, MouseClickEventArgs>? MouseDown;

    /// <summary>Raised when a mouse button is released.</summary>
    public abstract event Action<PlatformWindow, MouseClickEventArgs>? MouseUp;

    /// <summary>Raised when the mouse wheel is scrolled.</summary>
    public abstract event Action<PlatformWindow, ScrollEventArgs>? Scroll;

    /// <summary>Raised when committed text is entered.</summary>
    public abstract event Action<PlatformWindow, string>? TextInput;

    /// <summary>Raised during frame preparation before any due window is rendered.</summary>
    public event Action<PlatformWindow, double>? PreRender;

    /// <summary>Raised each frame for rendering with the interpolation factor since the last fixed update.</summary>
    public event Action<PlatformWindow, double>? Render;

    /// <summary>Shows the window.</summary>
    public abstract void Show();

    /// <summary>Hides the window.</summary>
    public abstract void Hide();

    /// <summary>Centers the window on the primary monitor.</summary>
    public abstract void CenterOnScreen();

    /// <summary>Requests input focus for the window.</summary>
    public abstract void Focus();

    /// <summary>Converts a screen-space point to window client coordinates.</summary>
    /// <param name="point">The point in screen coordinates.</param>
    /// <returns>The point in window client coordinates.</returns>
    public abstract Vector2D<int> PointToClient(Vector2D<int> point);

    /// <summary>Converts a window client point to screen coordinates.</summary>
    /// <param name="point">The point in window client coordinates.</param>
    /// <returns>The point in screen coordinates.</returns>
    public abstract Vector2D<int> PointToScreen(Vector2D<int> point);

    /// <summary>Converts a window client point to framebuffer coordinates.</summary>
    /// <param name="point">The point in window client coordinates.</param>
    /// <returns>The point in framebuffer coordinates.</returns>
    public abstract Vector2D<int> PointToFramebuffer(Vector2D<int> point);

    /// <summary>Sets a single platform window icon.</summary>
    /// <param name="icon">The icon to assign.</param>
    public abstract void SetWindowIcon(WindowIcon icon);

    /// <summary>Sets the platform window icons, or restores the default icon when empty.</summary>
    /// <param name="icons">The icons to assign.</param>
    public abstract void SetWindowIcons(WindowIcon[] icons);

    /// <summary>Restores the platform default window icon.</summary>
    public abstract void SetDefaultIcon();

    /// <summary>Gets whether the specified key is currently pressed.</summary>
    /// <param name="key">The key to query.</param>
    /// <returns><see langword="true" /> if the key is pressed; otherwise, <see langword="false" />.</returns>
    public abstract bool IsKeyPressed(Key key);

    /// <summary>Gets whether the specified mouse button is currently pressed.</summary>
    /// <param name="button">The mouse button to query.</param>
    /// <returns><see langword="true" /> if the button is pressed; otherwise, <see langword="false" />.</returns>
    public abstract bool IsMouseButtonPressed(MouseButton button);

    /// <summary>Begins platform text input for the window.</summary>
    public abstract void BeginTextInput();

    /// <summary>Ends platform text input for the window.</summary>
    public abstract void EndTextInput();

    /// <summary>Raises <see cref="VisibilityChanged"/> after the visibility state is committed.</summary>
    protected void RaiseVisibilityChanged(bool isVisible) =>
        VisibilityChanged?.Invoke(this, isVisible);

    /// <summary>Associates the window with its presenter and the manager responsible for its lifetime.</summary>
    internal void Attach(PlatformWindowManager manager, Presenter presenter)
    {
        Presenter = presenter;
        _manager = manager;
    }

    /// <summary>Performs a pre-render event for this window.</summary>
    /// <param name="alpha">The interpolation factor since the last fixed update.</param>
    internal void DoPreRender(double alpha)
    {
        if (!IsDestroyed)
            PreRender?.Invoke(this, alpha);
    }

    /// <summary>Performs a render event for this window.</summary>
    /// <param name="alpha">The interpolation factor since the last fixed update.</param>
    internal void DoRender(double alpha)
    {
        if (!IsDestroyed)
            Render?.Invoke(this, alpha);
    }

    /// <summary>Stops input and releases presentation resources before destroying the native window.</summary>
    internal void Destroy()
    {
        if (IsDestroyed)
            return;

        StopEvents();
        Presenter.Destroy();
        DestroyNativeWindow();
        IsDestroyed = true;
        GC.SuppressFinalize(this);
    }

    /// <summary>Starts input and enables event delivery after the manager takes ownership of the window.</summary>
    internal abstract void RegisterEvents();

    /// <summary>Stops event delivery and text input before the presenter is released.</summary>
    internal abstract void StopEvents();

    /// <summary>Releases the native window after its presentation resources have been destroyed.</summary>
    internal abstract void DestroyNativeWindow();
}