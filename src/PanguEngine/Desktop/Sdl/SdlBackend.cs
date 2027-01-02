using SDL;

namespace PanguEngine.Desktop.Sdl;

/// <summary>Owns SDL video and the services shared by all SDL windows.</summary>
internal sealed unsafe partial class SdlBackend : DesktopBackend
{
    private readonly SDL_WindowFlags _graphicsFlags;

    /// <summary>Initializes SDL video and desktop services on the client main thread.</summary>
    /// <param name="graphicsFlags">The window flags required by the selected graphics backend.</param>
    internal SdlBackend(SDL_WindowFlags graphicsFlags)
    {
        _graphicsFlags = graphicsFlags;
        if (!SDL3.SDL_InitSubSystem(SDL_InitFlags.SDL_INIT_VIDEO))
            throw CreateSdlException("SDL video initialization");

        Clipboard = new SdlClipboard();
        FileDialogs = new SdlFileDialogService();
    }

    /// <inheritdoc/>
    internal override Clipboard Clipboard { get; }

    /// <inheritdoc/>
    internal override FileDialogService FileDialogs { get; }

    /// <inheritdoc/>
    internal override void Destroy()
    {
        EnsureMainThread();
        Clipboard.Destroy();
        foreach (var cursor in _cursors.Values)
            SDL3.SDL_DestroyCursor((SDL_Cursor*)cursor);
        _cursors.Clear();
        _eventWindows.Clear();
        SDL3.SDL_QuitSubSystem(SDL_InitFlags.SDL_INIT_VIDEO);
        SDL3.SDL_Quit();
    }

    private static InvalidOperationException CreateSdlException(string operation) =>
        new($"{operation} failed: {SDL3.SDL_GetError()}");
}