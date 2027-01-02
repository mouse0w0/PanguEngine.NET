using System.Collections.Concurrent;
using System.Diagnostics;
using PanguEngine.Graphics;

namespace PanguEngine.Windowing;

/// <summary>
/// Creates and manages engine windows.
/// </summary>
public sealed class PlatformWindowManager
{
    private readonly Func<PlatformWindowOptions, bool, PlatformWindow> _createWindow;
    private readonly Func<PlatformWindow, bool, Presenter> _createPresenter;
    private readonly Func<double> _getTime;

    private readonly List<WindowEntry> _windows = [];
    private readonly List<PlatformWindow> _visibleWindows = [];
    private readonly List<PlatformWindow> _dueWindows = [];
    private double _renderTime;

    private readonly List<WeakReference<PlatformWindow>> _lifetimeWindows = [];
    private readonly ConcurrentQueue<PlatformWindow> _finalizedWindows = new();
    private int _acceptingFinalizers = 1;
    private int _inFlightFinalizerEnqueues;
    private bool _destroyed;

    /// <summary>Creates the primary window and pairs each new window with its own presenter.</summary>
    /// <param name="primaryOptions">The initial settings for the primary window.</param>
    /// <param name="createWindow">Creates a window with the requested settings and primary status.</param>
    /// <param name="createPresenter">Creates the window's presenter with its initial vertical sync setting.</param>
    /// <param name="getTime">A monotonic clock in seconds, or null to use the system's monotonic clock.</param>
    internal PlatformWindowManager(PlatformWindowOptions primaryOptions,
        Func<PlatformWindowOptions, bool, PlatformWindow> createWindow,
        Func<PlatformWindow, bool, Presenter> createPresenter,
        Func<double>? getTime = null)
    {
        _createWindow = createWindow;
        _createPresenter = createPresenter;
        _getTime = getTime ?? GetCurrentTime;
        VisibleWindows = _visibleWindows.AsReadOnly();
        PrimaryWindow = CreateWindow(primaryOptions, true);
    }

    /// <summary>The primary window retained until the window manager shuts down.</summary>
    public PlatformWindow PrimaryWindow { get; }

    /// <summary>The currently visible windows held by the manager.</summary>
    public IReadOnlyList<PlatformWindow> VisibleWindows { get; }

    /// <summary>Whether any finalized windows need to be released on the main thread.</summary>
    internal bool HasPendingDestructions => !_finalizedWindows.IsEmpty;

    /// <summary>Creates a non-primary window.</summary>
    public PlatformWindow CreateWindow(PlatformWindowOptions options)
    {
        ThrowIfDestroyed();
        return CreateWindow(options, false);
    }

    private PlatformWindow CreateWindow(PlatformWindowOptions options, bool isPrimary)
    {
        var window = _createWindow(options, isPrimary);
        var presenter = _createPresenter(window, options.VSync);
        window.Attach(this, presenter);
        _lifetimeWindows.Add(new WeakReference<PlatformWindow>(window, trackResurrection: true));

        window.RegisterEvents();
        if (options.Icons.Length > 0)
            window.SetWindowIcons(options.Icons);

        _windows.Add(new WindowEntry(window));
        window.VisibilityChanged += OnWindowVisibilityChanged;
        if (window.IsVisible)
            AddVisibleWindow(window);
        return window;
    }

    /// <summary>Hides all windows.</summary>
    public void HideAll()
    {
        foreach (var window in GetWindowsSnapshot())
        {
            if (!window.IsDestroyed)
                window.Hide();
        }
    }

    /// <summary>Captures the windows due for a frame and performs their pre-render events.</summary>
    /// <param name="alpha">The interpolation factor since the last fixed update.</param>
    /// <remarks>Pair each completed call with <see cref="RenderWindows"/> to release the snapshot.</remarks>
    internal void PreRenderWindows(double alpha)
    {
        PruneDeadWindows();
        _renderTime = _getTime();
        foreach (var entry in _windows)
        {
            if (!entry.Reference.TryGetTarget(out var window) ||
                window.IsDestroyed || !window.IsVisible ||
                window.WindowState == WindowState.Minimized)
                continue;

            var interval = window.FramesPerSecond <= 0 ? 0 : 1d / window.FramesPerSecond;
            if (interval > 0 && _renderTime - entry.LastRenderTime < interval)
                continue;

            _dueWindows.Add(window);
        }

        foreach (var window in _dueWindows)
            window.DoPreRender(alpha);
    }

    /// <summary>Renders windows from the most recent pre-render snapshot that remain renderable.</summary>
    /// <param name="alpha">The interpolation factor since the last fixed update.</param>
    internal void RenderWindows(double alpha)
    {
        foreach (var window in _dueWindows)
        {
            if (window.IsDestroyed || !window.IsVisible ||
                window.WindowState == WindowState.Minimized)
                continue;

            window.DoRender(alpha);
            FindEntry(window)!.LastRenderTime = _renderTime;
        }

        _dueWindows.Clear();
    }

    /// <summary>Requests main-thread destruction from a window finalizer while the manager accepts requests.</summary>
    internal void EnqueueFinalized(PlatformWindow window)
    {
        Interlocked.Increment(ref _inFlightFinalizerEnqueues);
        try
        {
            if (Volatile.Read(ref _acceptingFinalizers) == 0)
                return;
            _finalizedWindows.Enqueue(window);
        }
        finally
        {
            Interlocked.Decrement(ref _inFlightFinalizerEnqueues);
        }
    }

    /// <summary>Releases finalized windows on the main thread between frames, even when no drawing is due.</summary>
    internal void DrainPendingDestructions()
    {
        while (_finalizedWindows.TryDequeue(out var window))
            DestroyWindow(window);
        PruneDeadWindows();
    }

    /// <summary>Stops accepting finalizer requests and releases all windows on the main thread.</summary>
    internal void Destroy()
    {
        if (_destroyed) return;
        _destroyed = true;

        var windows = GetLifetimeWindowsSnapshot();
        Interlocked.Exchange(ref _acceptingFinalizers, 0);
        WaitForFinalizerEnqueues();
        DrainPendingDestructions();
        foreach (var window in windows)
        {
            window.VisibilityChanged -= OnWindowVisibilityChanged;
            window.Destroy();
        }

        _windows.Clear();
        _visibleWindows.Clear();
        _dueWindows.Clear();
        _lifetimeWindows.Clear();
    }

    private void WaitForFinalizerEnqueues()
    {
        var spinWait = new SpinWait();
        while (Volatile.Read(ref _inFlightFinalizerEnqueues) != 0)
            spinWait.SpinOnce();
    }

    private void DestroyWindow(PlatformWindow window)
    {
        window.Destroy();
        for (var i = _lifetimeWindows.Count - 1; i >= 0; i--)
        {
            if (!_lifetimeWindows[i].TryGetTarget(out var candidate) || ReferenceEquals(candidate, window))
                _lifetimeWindows.RemoveAt(i);
        }
    }

    private void OnWindowVisibilityChanged(PlatformWindow window, bool isVisible)
    {
        if (isVisible)
            AddVisibleWindow(window);
        else
            RemoveVisibleWindow(window);
    }

    private void PruneDeadWindows()
    {
        List<WindowEntry>? windowsToRemove = null;
        foreach (var entry in _windows)
        {
            if (!entry.Reference.TryGetTarget(out var window) || window.IsDestroyed)
            {
                windowsToRemove ??= [];
                windowsToRemove.Add(entry);
            }
        }

        if (windowsToRemove is null)
            return;

        foreach (var entry in windowsToRemove)
        {
            if (entry.Reference.TryGetTarget(out var window))
            {
                RemoveVisibleWindow(window);
                window.VisibilityChanged -= OnWindowVisibilityChanged;
            }

            _windows.Remove(entry);
        }
    }

    private void AddVisibleWindow(PlatformWindow window)
    {
        if (!_visibleWindows.Contains(window))
            _visibleWindows.Add(window);
    }

    private void RemoveVisibleWindow(PlatformWindow window) => _visibleWindows.Remove(window);

    private List<PlatformWindow> GetWindowsSnapshot()
    {
        var windows = new List<PlatformWindow>(_windows.Count);
        foreach (var entry in _windows)
        {
            if (entry.Reference.TryGetTarget(out var window) && !window.IsDestroyed)
                windows.Add(window);
        }

        return windows;
    }

    /// <summary>Includes windows pending finalization whose short references have already been cleared.</summary>
    private List<PlatformWindow> GetLifetimeWindowsSnapshot()
    {
        var windows = new List<PlatformWindow>(_lifetimeWindows.Count);
        foreach (var reference in _lifetimeWindows)
        {
            if (reference.TryGetTarget(out var window) && !window.IsDestroyed)
                windows.Add(window);
        }

        return windows;
    }

    private WindowEntry? FindEntry(PlatformWindow window)
    {
        foreach (var entry in _windows)
        {
            if (entry.Reference.TryGetTarget(out var candidate) && ReferenceEquals(candidate, window))
                return entry;
        }

        return null;
    }

    private void ThrowIfDestroyed()
    {
        if (_destroyed)
            throw new InvalidOperationException("Window manager is destroyed.");
    }

    private static double GetCurrentTime() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    private sealed class WindowEntry(PlatformWindow window)
    {
        internal WeakReference<PlatformWindow> Reference { get; } = new(window);
        internal double LastRenderTime { get; set; }
    }
}