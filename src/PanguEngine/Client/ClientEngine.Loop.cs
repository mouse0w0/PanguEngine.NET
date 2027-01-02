using System.Diagnostics;
using PanguEngine.Desktop;
using PanguEngine.Graphics;
using PanguEngine.Windowing;

namespace PanguEngine.Client;

public sealed partial class ClientEngine
{
    private const double DefaultUpdatesPerSecond = 20;
    private const int MaxWaitMilliseconds = 50;

    private double _updatesPerSecond = DefaultUpdatesPerSecond;
    private FixedUpdateTiming _updates;

    /// <summary>Gets or sets the fixed update rate. Nonpositive values suspend updates.</summary>
    /// <remarks>Resuming preserves the accumulated update time and excludes the suspended period.</remarks>
    public double UpdatesPerSecond
    {
        get => _updatesPerSecond;
        set
        {
            _updatesPerSecond = value;
            if (IsRunning)
                _updates.SetRate(value, GetTimeMilliseconds());
        }
    }

    /// <summary>Gets whether the client main loop is running.</summary>
    public bool IsRunning { get; private set; }

    private void RunLoop()
    {
        IsRunning = true;
        try
        {
            _updates = new FixedUpdateTiming(GetTimeMilliseconds(), UpdatesPerSecond);
            while (ShouldContinue())
            {
                PumpClientEvents();
                if (_updates.TryAdvance(GetTimeMilliseconds()))
                    OnUpdate();

                RenderFrame(Windows, _graphics, _updates);
                if (!ShouldContinue())
                    break;
                if (HasPendingWork())
                    continue;

                WaitForEvents(_desktop, Windows, _updates.NextTime);
            }
        }
        finally
        {
            IsRunning = false;
        }
    }

    private bool ShouldContinue()
    {
        if (Windows.VisibleWindows.Count == 0)
            RequestShutdown();
        return (!_shutdownRequested && Windows.VisibleWindows.Count > 0) ||
               _runningGame is not null || FileDialogs.HasPendingNativeRequests;
    }

    private bool HasPendingWork() => _workQueue.PendingCount != 0 || _gameTask is { IsCompleted: true };

    private void PumpClientEvents()
    {
        Input.BeginEventPump();
        try
        {
            if (_desktop.PumpEvents())
                Windows.HideAll();
        }
        finally
        {
            Input.EndEventPump();
        }

        if (Windows.VisibleWindows.Count == 0)
            RequestShutdown();
        _workQueue.RunPending();
        if (_gameTask is { IsCompleted: true })
            CompleteGame();
    }

    private void OnUpdate()
    {
        Game?.Update();
        Audio.Update();
        Ui.Update();
    }

    /// <summary>Reads the monotonic time used for update and frame deadlines.</summary>
    /// <returns>The current timestamp in milliseconds.</returns>
    internal static double GetTimeMilliseconds() =>
        Stopwatch.GetTimestamp() * (1000d / Stopwatch.Frequency);

    /// <summary>Processes window cleanup, due frames and graphics maintenance for one iteration.</summary>
    /// <param name="windows">The windows sharing the graphics backend.</param>
    /// <param name="graphics">The graphics backend to service even when no window draws.</param>
    /// <param name="updates">The fixed update timing used to interpolate the frame.</param>
    internal static void RenderFrame(PlatformWindowManager windows, GraphicsBackend graphics,
        in FixedUpdateTiming updates)
    {
        if (windows.HasPendingDestructions)
            windows.DrainPendingDestructions();
        var frameTime = GetTimeMilliseconds();
        var alpha = updates.GetInterpolation(frameTime);
        windows.PreRenderWindows(alpha, frameTime);
        graphics.PumpUploads();
        windows.RenderWindows(alpha);
        graphics.CollectDeferredReleases();
    }

    /// <summary>Waits for events until the next update, frame or graphics maintenance deadline.</summary>
    /// <param name="desktop">The desktop that receives events and wake requests.</param>
    /// <param name="windows">The windows with frame deadlines and pending cleanup.</param>
    /// <param name="nextUpdateTime">The next update time in milliseconds, or positive infinity while suspended.</param>
    internal static void WaitForEvents(DesktopBackend desktop, PlatformWindowManager windows, double nextUpdateTime)
    {
        if (windows.HasPendingDestructions)
            return;

        var timeout = GetWaitMilliseconds(nextUpdateTime, windows.GetNextFrameTime(), GetTimeMilliseconds());
        if (timeout > 0)
            desktop.WaitEvents(timeout);
    }

    /// <summary>Calculates the bounded wait until the earliest deadline.</summary>
    /// <param name="nextUpdateTime">The next update deadline in milliseconds.</param>
    /// <param name="nextFrameTime">The earliest window deadline in milliseconds.</param>
    /// <param name="now">The current monotonic time in milliseconds.</param>
    /// <returns>The timeout in whole milliseconds, or zero if work is already due.</returns>
    internal static int GetWaitMilliseconds(double nextUpdateTime, double nextFrameTime, double now)
    {
        var remaining = Math.Min(nextUpdateTime, nextFrameTime) - now;
        return remaining > 0 ? (int)Math.Ceiling(Math.Min(MaxWaitMilliseconds, remaining)) : 0;
    }

    /// <summary>Tracks fixed update boundaries and the time available for interpolation.</summary>
    /// <param name="startTime">The monotonic start time in milliseconds.</param>
    /// <param name="updatesPerSecond">The initial update rate, or a nonpositive value to start suspended.</param>
    internal struct FixedUpdateTiming(double startTime, double updatesPerSecond = DefaultUpdatesPerSecond)
    {
        private double _lastUpdate = startTime;
        private double _disabledAt = startTime;
        private double _interval = GetInterval(updatesPerSecond);

        /// <summary>The next update time in milliseconds, or positive infinity while suspended.</summary>
        internal readonly double NextTime => _interval > 0 ? _lastUpdate + _interval : double.PositiveInfinity;

        /// <summary>Changes the update rate while preserving elapsed time outside suspended periods.</summary>
        /// <param name="rate">The new rate in updates per second, or a nonpositive value to suspend.</param>
        /// <param name="now">The time of the change in monotonic milliseconds.</param>
        internal void SetRate(double rate, double now)
        {
            var interval = GetInterval(rate);
            if (_interval > 0 && interval == 0)
                _disabledAt = now;
            else if (_interval == 0 && interval > 0)
                _lastUpdate += now - _disabledAt;
            _interval = interval;
        }

        /// <summary>Advances by one due update, retaining any remaining backlog.</summary>
        /// <param name="now">The current monotonic time in milliseconds.</param>
        /// <returns>Whether the caller should perform a fixed update.</returns>
        internal bool TryAdvance(double now)
        {
            if (now < NextTime)
                return false;
            _lastUpdate += _interval;
            return true;
        }

        /// <summary>Gets the interpolation factor at the frame snapshot, or zero while suspended.</summary>
        /// <param name="frameTime">The frame snapshot time in monotonic milliseconds.</param>
        internal readonly double GetInterpolation(double frameTime) =>
            _interval > 0 ? Math.Clamp((frameTime - _lastUpdate) / _interval, 0, 1) : 0;

        private static double GetInterval(double rate) => rate > 0 ? 1000d / rate : 0;
    }
}