using System.Collections.Concurrent;
using PanguEngine.Graphics;

namespace PanguEngine.Windowing;

/// <summary>
/// Creates and manages engine windows.
/// </summary>
public sealed class PlatformWindowManager
{
    private readonly Func<PlatformWindowOptions, bool, PlatformWindow> _createWindow;
    private readonly Func<PlatformWindow, bool, Presenter> _createPresenter;
    private readonly Action _wake;

    private readonly List<WindowEntry> _windows = [];
    private readonly List<PlatformWindow> _visibleWindows = [];
    private readonly List<(PlatformWindow Window, WindowEntry Entry)> _dueWindows = [];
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
    /// <param name="wake">Notifies the main thread when a finalizer queues a window for destruction.</param>
    internal PlatformWindowManager(PlatformWindowOptions primaryOptions,
        Func<PlatformWindowOptions, bool, PlatformWindow> createWindow,
        Func<PlatformWindow, bool, Presenter> createPresenter,
        Action wake)
    {
        _createWindow = createWindow;
        _createPresenter = createPresenter;
        _wake = wake;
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
        window.StateChanged += OnWindowStateChanged;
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

    /// <summary>Gets the earliest frame time in monotonic milliseconds, or positive infinity if none can draw.</summary>
    internal double GetNextFrameTime()
    {
        var next = double.PositiveInfinity;
        foreach (var entry in _windows)
        {
            if (!entry.Reference.TryGetTarget(out var window))
                continue;

            next = Math.Min(next, entry.GetFrameTime(window));
            if (next == 0)
                break;
        }

        return next;
    }

    /// <summary>Captures the windows due for a frame and performs their pre-render events.</summary>
    /// <param name="alpha">The interpolation factor since the last fixed update.</param>
    /// <param name="frameTime">The monotonic time in milliseconds shared by this snapshot.</param>
    /// <remarks>Pair each completed call with <see cref="RenderWindows"/> to release the snapshot.</remarks>
    internal void PreRenderWindows(double alpha, double frameTime)
    {
        PruneDeadWindows();
        _renderTime = frameTime;
        foreach (var entry in _windows)
        {
            if (entry.Reference.TryGetTarget(out var window) && entry.GetFrameTime(window) <= frameTime)
                _dueWindows.Add((window, entry));
        }

        foreach (var (window, _) in _dueWindows)
            window.DoPreRender(alpha);
    }

    /// <summary>Renders windows from the most recent pre-render snapshot that remain renderable.</summary>
    /// <param name="alpha">The interpolation factor since the last fixed update.</param>
    internal void RenderWindows(double alpha)
    {
        foreach (var (window, entry) in _dueWindows)
        {
            if (!CanRender(window))
                continue;

            window.DoRender(alpha);
            entry.RecordFrame(_renderTime);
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
            _wake();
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
            window.StateChanged -= OnWindowStateChanged;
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

    private static bool CanRender(PlatformWindow window) =>
        !window.IsDestroyed && window.IsVisible && window.WindowState != WindowState.Minimized;

    private void OnWindowVisibilityChanged(PlatformWindow window, bool isVisible)
    {
        if (isVisible)
        {
            FindEntry(window)!.ResetFrameTime();
            AddVisibleWindow(window);
        }
        else
            RemoveVisibleWindow(window);
    }

    private void OnWindowStateChanged(PlatformWindow window, WindowState state)
    {
        if (state == WindowState.Minimized)
            FindEntry(window)!.ResetFrameTime();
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
                window.StateChanged -= OnWindowStateChanged;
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

    private sealed class WindowEntry(PlatformWindow window)
    {
        private double? _lastRenderTime;
        private double _scheduledRate;
        private double _timelineStart;
        private double _nextFrameTime;

        internal WeakReference<PlatformWindow> Reference { get; } = new(window);

        /// <summary>Allows the next visible frame to establish a fresh timeline.</summary>
        internal void ResetFrameTime()
        {
            _lastRenderTime = null;
            _nextFrameTime = 0;
        }

        /// <summary>Gets the next target in monotonic milliseconds, with zero indicating an immediate frame.</summary>
        internal double GetFrameTime(PlatformWindow target)
        {
            if (!CanRender(target))
            {
                ResetFrameTime();
                return double.PositiveInfinity;
            }

            var rate = target.FramesPerSecond;
            if (rate != _scheduledRate)
            {
                _scheduledRate = rate;
                if (_lastRenderTime is { } last)
                    StartTimeline(last);
            }

            return _nextFrameTime;
        }

        /// <summary>Advances past missed frames without shifting future targets by the wake-up delay.</summary>
        internal void RecordFrame(double now)
        {
            if (!_lastRenderTime.HasValue)
                StartTimeline(now);
            else if (_scheduledRate > 0)
            {
                var nextFrame = Math.Floor((now - _timelineStart) * _scheduledRate / 1000d) + 1;
                var next = _timelineStart + nextFrame * 1000d / _scheduledRate;
                _nextFrameTime = next > now ? next : now + 1000d / _scheduledRate;
            }

            _lastRenderTime = now;
        }

        private void StartTimeline(double start)
        {
            _timelineStart = start;
            _nextFrameTime = _scheduledRate > 0 ? start + 1000d / _scheduledRate : 0;
        }
    }
}