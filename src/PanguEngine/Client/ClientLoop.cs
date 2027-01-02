using System.Diagnostics;
using PanguEngine.Graphics;
using PanguEngine.Windowing;

namespace PanguEngine.Client;

/// <summary>
/// Runs the client update and render loop.
/// </summary>
public sealed class ClientLoop(Func<bool> shouldContinue, Action pumpEvents, Action update, Action<double> render)
{
    private double _updatesPerSecond = 20;
    private double _updateInterval = 1d / 20;

    /// <summary>The global update events per second.</summary>
    public double UpdatesPerSecond
    {
        get => _updatesPerSecond;
        set
        {
            _updatesPerSecond = value;
            _updateInterval = value > 0 ? 1d / value : 0d;
        }
    }

    /// <summary>Whether the loop is running.</summary>
    public bool IsRunning { get; private set; }

    /// <summary>Runs the client loop while the continuation predicate returns true.</summary>
    public void Run()
    {
        if (IsRunning)
            throw new InvalidOperationException("Client loop is already running.");

        IsRunning = true;
        var stopwatch = Stopwatch.StartNew();
        var previous = stopwatch.Elapsed.TotalSeconds;
        var lag = 0d;

        try
        {
            while (shouldContinue())
            {
                pumpEvents();

                var current = stopwatch.Elapsed.TotalSeconds;
                var elapsed = current - previous;
                previous = current;

                var alpha = 0d;
                if (_updateInterval > 0)
                {
                    lag += elapsed;

                    if (lag >= _updateInterval)
                    {
                        update();
                        lag -= _updateInterval;
                    }

                    alpha = Math.Min(lag * _updatesPerSecond, 1d);
                }

                render(alpha);
            }
        }
        finally
        {
            IsRunning = false;
        }
    }

    /// <summary>Processes pending window destruction, drawing and graphics maintenance on the render thread.</summary>
    /// <param name="windows">The native windows managed by the host.</param>
    /// <param name="graphics">The graphics backend shared by the windows.</param>
    /// <param name="alpha">The interpolation factor since the last fixed update.</param>
    internal static void Render(PlatformWindowManager windows, GraphicsBackend graphics, double alpha)
    {
        if (windows.HasPendingDestructions)
            windows.DrainPendingDestructions();
        windows.PreRenderWindows(alpha);
        graphics.PumpUploads();
        windows.RenderWindows(alpha);
        graphics.CollectDeferredReleases();
    }
}