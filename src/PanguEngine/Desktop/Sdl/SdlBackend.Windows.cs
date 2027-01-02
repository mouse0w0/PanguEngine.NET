using System.Text;
using PanguEngine.Windowing;
using SDL;
using Silk.NET.Maths;

namespace PanguEngine.Desktop.Sdl;

internal sealed unsafe partial class SdlBackend
{
    private readonly Dictionary<CursorShape, nint> _cursors = [];

    /// <inheritdoc/>
    internal override PlatformWindow CreateWindow(PlatformWindowOptions options, bool isPrimary)
    {
        EnsureMainThread();
        var handle = CreateNativeWindow(options);
        return new SdlWindow(this, handle, isPrimary, options);
    }

    /// <summary>Destroys a native window after any wake-up using its handle has finished.</summary>
    internal void DestroyWindow(SDL_Window* window)
    {
        lock (_wakeLock)
            SDL3.SDL_DestroyWindow(window);
    }

    /// <summary>Moves a window to the requested position in screen coordinates.</summary>
    internal void SetWindowPosition(SDL_Window* window, Vector2D<int> position)
    {
        EnsureMainThread();
        if (!SDL3.SDL_SetWindowPosition(window, position.X, position.Y))
            throw CreateSdlException("SDL window position update");
    }

    /// <summary>Requests the closest fullscreen mode on the window's current display, if available.</summary>
    internal void SetFullscreenVideoMode(SDL_Window* window, VideoMode mode)
    {
        EnsureMainThread();
        var displayId = SDL3.SDL_GetDisplayForWindow(window);
        if (displayId == default)
            return;

        var resolution = mode.Resolution;
        if (resolution is null)
        {
            var desktopMode = SDL3.SDL_GetDesktopDisplayMode(displayId);
            if (desktopMode is null)
                throw CreateSdlException("SDL desktop video mode query");
            resolution = new Vector2D<int>(desktopMode->w, desktopMode->h);
        }

        var refreshRate = mode.RefreshRate ?? 0;
        SDL_DisplayMode closest = default;
        if (!SDL3.SDL_GetClosestFullscreenDisplayMode(displayId, resolution.Value.X, resolution.Value.Y, refreshRate,
                true, &closest))
            throw CreateSdlException("SDL fullscreen video mode query");
        if (!SDL3.SDL_SetWindowFullscreenMode(window, &closest))
            throw CreateSdlException("SDL fullscreen video mode update");
    }

    /// <summary>Waits for the window system to process pending changes to a window.</summary>
    internal void SyncWindow(SDL_Window* window)
    {
        EnsureMainThread();
        SDL3.SDL_SyncWindow(window);
    }

    /// <summary>Gets a shared system cursor owned by the desktop until shutdown.</summary>
    internal SDL_Cursor* GetCursor(CursorShape shape)
    {
        EnsureMainThread();
        if (_cursors.TryGetValue(shape, out var cursorHandle))
            return (SDL_Cursor*)cursorHandle;

        var systemCursor = shape switch
        {
            CursorShape.Arrow => SDL_SystemCursor.SDL_SYSTEM_CURSOR_DEFAULT,
            CursorShape.IBeam => SDL_SystemCursor.SDL_SYSTEM_CURSOR_TEXT,
            CursorShape.Crosshair => SDL_SystemCursor.SDL_SYSTEM_CURSOR_CROSSHAIR,
            CursorShape.Hand => SDL_SystemCursor.SDL_SYSTEM_CURSOR_POINTER,
            CursorShape.HResize => SDL_SystemCursor.SDL_SYSTEM_CURSOR_EW_RESIZE,
            CursorShape.VResize => SDL_SystemCursor.SDL_SYSTEM_CURSOR_NS_RESIZE,
            CursorShape.NwseResize => SDL_SystemCursor.SDL_SYSTEM_CURSOR_NWSE_RESIZE,
            CursorShape.NeswResize => SDL_SystemCursor.SDL_SYSTEM_CURSOR_NESW_RESIZE,
            CursorShape.ResizeAll => SDL_SystemCursor.SDL_SYSTEM_CURSOR_MOVE,
            CursorShape.NotAllowed => SDL_SystemCursor.SDL_SYSTEM_CURSOR_NOT_ALLOWED,
            CursorShape.Wait => SDL_SystemCursor.SDL_SYSTEM_CURSOR_WAIT,
            CursorShape.WaitArrow => SDL_SystemCursor.SDL_SYSTEM_CURSOR_PROGRESS,
            _ => SDL_SystemCursor.SDL_SYSTEM_CURSOR_DEFAULT
        };

        var cursor = SDL3.SDL_CreateSystemCursor(systemCursor);
        if (cursor is null)
            throw CreateSdlException("SDL system cursor creation");

        _cursors.Add(shape, (nint)cursor);
        return cursor;
    }

    private SDL_Window* CreateNativeWindow(PlatformWindowOptions options)
    {
        var flags = _graphicsFlags | SDL_WindowFlags.SDL_WINDOW_HIGH_PIXEL_DENSITY;
        if (!options.IsVisible)
            flags |= SDL_WindowFlags.SDL_WINDOW_HIDDEN;
        if (options.WindowBorder == WindowBorder.Hidden)
            flags |= SDL_WindowFlags.SDL_WINDOW_BORDERLESS;
        else if (options.WindowBorder == WindowBorder.Resizable)
            flags |= SDL_WindowFlags.SDL_WINDOW_RESIZABLE;
        if (options.TopMost)
            flags |= SDL_WindowFlags.SDL_WINDOW_ALWAYS_ON_TOP;
        if (options.WindowState == WindowState.Minimized)
            flags |= SDL_WindowFlags.SDL_WINDOW_MINIMIZED;
        if (options.WindowState == WindowState.Maximized)
            flags |= SDL_WindowFlags.SDL_WINDOW_MAXIMIZED;
        if (options.WindowState == WindowState.Fullscreen)
            flags |= SDL_WindowFlags.SDL_WINDOW_FULLSCREEN;

        var titleBytes = Encoding.UTF8.GetBytes(options.Title + "\0");
        SDL_Window* window;
        fixed (byte* title = titleBytes)
        {
            window = SDL3.SDL_CreateWindow(title, options.Size.X, options.Size.Y, flags);
        }

        if (window is null)
            throw CreateSdlException("SDL window creation");

        SetWindowPosition(window, options.Position);
        if (options.WindowState == WindowState.Fullscreen && options.VideoMode != VideoMode.Default)
            SetFullscreenVideoMode(window, options.VideoMode);
        SyncWindow(window);
        return window;
    }
}