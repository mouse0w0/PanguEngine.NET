using PanguEngine.Windowing;

namespace PanguEngine.Desktop;

/// <summary>Provides desktop services, creates native windows and dispatches platform events.</summary>
internal abstract class DesktopBackend
{
    private readonly int _mainThreadId = Environment.CurrentManagedThreadId;

    /// <summary>Gets a snapshot of the available displays on the main thread.</summary>
    internal abstract IReadOnlyList<DisplayMonitor> Monitors { get; }

    /// <summary>Gets the primary display on the main thread, or null if it is unavailable.</summary>
    internal abstract DisplayMonitor? MainMonitor { get; }

    /// <summary>Gets the clipboard shared by all windows on this desktop.</summary>
    internal abstract Clipboard Clipboard { get; }

    /// <summary>Gets the native file and folder dialog service.</summary>
    internal abstract FileDialogService FileDialogs { get; }

    /// <summary>Creates a native window on the main thread before a presenter is attached.</summary>
    /// <param name="options">The initial window settings.</param>
    /// <param name="isPrimary">Whether this is the host's primary window.</param>
    internal abstract PlatformWindow CreateWindow(PlatformWindowOptions options, bool isPrimary);

    /// <summary>Dispatches available events on the main thread without waiting.</summary>
    /// <returns>Whether the platform has requested global exit since startup.</returns>
    internal abstract bool PumpEvents();

    /// <summary>Waits on the main thread, leaving events available to the next event pump.</summary>
    /// <param name="timeoutMilliseconds">The positive timeout in milliseconds.</param>
    internal abstract void WaitEvents(int timeoutMilliseconds);

    /// <summary>Requests that the current or next event wait return, from any thread.</summary>
    /// <remarks>Publish work first so the loop can find it on timeout if the notification fails.</remarks>
    internal abstract void Wake();

    /// <summary>Releases desktop services on the main thread after the windows and graphics backend shut down.</summary>
    internal abstract void Destroy();

    /// <summary>Verifies that the caller is on the thread that initialized the desktop.</summary>
    internal void EnsureMainThread()
    {
        if (Environment.CurrentManagedThreadId != _mainThreadId)
            throw new InvalidOperationException("Desktop access requires the main thread.");
    }
}