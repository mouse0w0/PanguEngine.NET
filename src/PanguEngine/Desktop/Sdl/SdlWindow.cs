using PanguEngine.Windowing;
using SDL;

namespace PanguEngine.Desktop.Sdl;

/// <summary>Owns the native SDL window and translates its events into engine window and input events.</summary>
internal sealed unsafe partial class SdlWindow : PlatformWindow
{
    private readonly SdlBackend _desktop;
    private readonly SdlWindowEventState _eventState = new();

    /// <summary>Takes ownership of an SDL window and captures its initial focus and visibility.</summary>
    internal SdlWindow(SdlBackend desktop, SDL_Window* window, bool isPrimary,
        PlatformWindowOptions options) : base(isPrimary, options.FramesPerSecond)
    {
        _desktop = desktop;
        NativeWindow = window;
        WindowId = SDL3.SDL_GetWindowID(window);
        _requestedVideoMode = options.VideoMode;
        var flags = SDL3.SDL_GetWindowFlags(window);
        _isFocused = (flags & SDL_WindowFlags.SDL_WINDOW_INPUT_FOCUS) != 0;
        _isVisible = (flags & SDL_WindowFlags.SDL_WINDOW_HIDDEN) == 0;
    }

    /// <summary>Gets the native handle for use while the window is alive.</summary>
    internal SDL_Window* NativeWindow { get; }

    /// <summary>Gets the identifier used to route SDL events to this window.</summary>
    internal SDL_WindowID WindowId { get; }

    /// <inheritdoc/>
    internal override void RegisterEvents()
    {
        InitializeInput();
        _desktop.RegisterWindow(this);
    }

    /// <inheritdoc/>
    internal override void StopEvents()
    {
        _desktop.EnsureMainThread();
        _desktop.UnregisterWindow(this);
        EndTextInput();
    }

    /// <inheritdoc/>
    internal override void DestroyNativeWindow() => SDL3.SDL_DestroyWindow(NativeWindow);
}