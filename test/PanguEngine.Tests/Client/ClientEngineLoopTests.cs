using System.Reflection;
using PanguEngine.Client;
using PanguEngine.Client.Input;
using PanguEngine.Client.UI;
using PanguEngine.Desktop;
using PanguEngine.Desktop.Sdl;
using PanguEngine.Graphics;
using PanguEngine.Tests.Client.Game;
using PanguEngine.Tests.Client.Input;
using PanguEngine.Tests.UI;
using PanguEngine.Tests.Windowing;
using PanguEngine.Threading;
using PanguEngine.Windowing;

namespace PanguEngine.Tests.Client;

[Collection(UIToolkitCollection.Name)]
public sealed class ClientEngineLoopTests
{
    [Fact]
    [UIThreadTest]
    public void ExitDuringPumpFinishesTheDueFrameInOrderWithoutWaiting()
    {
        using var client = new LoopContext(maxPumps: 1);
        client.Window.FramesPerSecond = 60;
        client.Queue.PostContinuation(client.Engine.RequestShutdown);
        client.Window.PreRender += (_, _) => client.Graphics.Calls.Add("prepare");
        client.Window.Render += (_, _) =>
        {
            Assert.True(client.Engine.IsRunning);
            client.Graphics.Calls.Add("draw");
        };

        client.RunLoop();

        Assert.Equal(["prepare", "upload", "draw", "collect"], client.Graphics.Calls);
        Assert.False(client.Engine.IsRunning);
    }

    [Fact]
    [UIThreadTest]
    public void FrameFailurePropagatesAndClearsRunningState()
    {
        using var client = new LoopContext(maxPumps: 1);
        var failure = new InvalidOperationException("Frame failed.");
        client.Window.Render += (_, _) => throw failure;

        Assert.Same(failure, Assert.Throws<InvalidOperationException>(client.RunLoop));
        Assert.False(client.Engine.IsRunning);
    }

    [Fact]
    public void EarlyWakeKeepsTheFrameDeadlineAndOnlyWaitsForTheRemainingTime()
    {
        var window = new TestWindow(true) { FramesPerSecond = 60 };
        var windows = TestWindow.CreateManager(window, static _ => new TestWindow());
        var draws = 0;
        window.Render += (_, _) => draws++;

        windows.PreRenderWindows(0, 0);
        windows.RenderWindows(0);
        Assert.Equal(11, ClientEngine.GetWaitMilliseconds(50, windows.GetNextFrameTime(), 6.25));

        windows.PreRenderWindows(0, 10);
        windows.RenderWindows(0);

        Assert.Equal(1, draws);
        Assert.Equal(7, ClientEngine.GetWaitMilliseconds(50, windows.GetNextFrameTime(), 10));
        Assert.Equal(0, ClientEngine.GetWaitMilliseconds(50, windows.GetNextFrameTime(), 17));
        windows.Destroy();
    }

    [Fact]
    [UIThreadTest]
    public void MinimizedWindowBoundsTheWaitAndExitDuringWaitSkipsTheNextPump()
    {
        using var client = new LoopContext(maxPumps: 1);
        client.Window.WindowState = WindowState.Minimized;
        var wait = 0;
        client.Desktop.Wait = timeout =>
        {
            wait = timeout;
            client.Engine.RequestShutdown();
        };

        client.RunLoop();

        Assert.Equal(50, wait);
        Assert.Equal(["upload", "collect"], client.Graphics.Calls);
    }

    [Fact]
    public void UpdateBacklogAdvancesOneStepAtATimeAndKeepsTheRemainder()
    {
        var updates = new ClientEngine.FixedUpdateTiming(0);

        Assert.True(updates.TryAdvance(115));
        Assert.Equal(1, updates.GetInterpolation(120));
        Assert.Equal(0, ClientEngine.GetWaitMilliseconds(updates.NextTime, 1000, 120));

        Assert.True(updates.TryAdvance(120));
        Assert.Equal(0.5, updates.GetInterpolation(125));
        Assert.False(updates.TryAdvance(125));
        Assert.Equal(25, ClientEngine.GetWaitMilliseconds(updates.NextTime, 1000, 125));
    }

    [Theory]
    [InlineData(40, 25, 1075)]
    [InlineData(5, 50, 1250)]
    public void EnablingUpdatesAfterAnIdleWaitExcludesTheDisabledTime(double rate, int wait, double firstUpdate)
    {
        var updates = new ClientEngine.FixedUpdateTiming(1000, updatesPerSecond: 0);

        Assert.False(updates.TryAdvance(1050));
        updates.SetRate(rate, 1050);

        Assert.Equal(wait, ClientEngine.GetWaitMilliseconds(updates.NextTime, double.PositiveInfinity, 1050));
        Assert.True(updates.TryAdvance(firstUpdate));
    }

    [Fact]
    public void SuspendingUpdatesClearsInterpolationButKeepsThePartialStep()
    {
        var updates = new ClientEngine.FixedUpdateTiming(0);

        updates.SetRate(0, 20);
        Assert.Equal(0, updates.GetInterpolation(20));
        Assert.False(updates.TryAdvance(60020));

        updates.SetRate(20, 60020);
        Assert.False(updates.TryAdvance(60020));
        Assert.Equal(0.4, updates.GetInterpolation(60020));
    }

    [Fact]
    [UIThreadTest]
    public void WindowQueuedForDestructionDuringRenderIsReleasedBeforeWaiting()
    {
        using var client = new LoopContext(maxPumps: 2);
        var windows = client.Engine.Windows;
        var secondary = windows.CreateWindow(new());
        secondary.Hide();
        client.Window.Render += (window, _) =>
        {
            window.WindowState = WindowState.Minimized;
            windows.EnqueueFinalized(secondary);
        };
        client.Desktop.Wait = _ =>
        {
            Assert.True(secondary.IsDestroyed);
            client.Engine.RequestShutdown();
        };

        client.RunLoop();

        Assert.Equal(2, client.Desktop.PumpCount);
    }

    [Fact]
    [UIThreadTest]
    public void WorkQueuedDuringWaitRunsAfterTimeoutWithoutEarlyWake()
    {
        using var client = new LoopContext(maxPumps: 2);
        client.Window.WindowState = WindowState.Minimized;
        var waits = new List<int>();
        client.Desktop.Wait = timeout =>
        {
            waits.Add(timeout);
            client.Queue.PostContinuation(client.Engine.RequestShutdown);
        };

        client.RunLoop();

        Assert.Equal([50], waits);
        Assert.Equal(2, client.Desktop.PumpCount);
        Assert.Equal(["upload", "collect", "upload", "collect"], client.Graphics.Calls);
    }

    [Fact]
    [UIThreadTest]
    public void WorkRemainingAfterTheFixedBatchSkipsTheWait()
    {
        using var client = new LoopContext(maxPumps: 2);
        client.Window.WindowState = WindowState.Minimized;
        client.Queue.PostContinuation(() => client.Queue.PostContinuation(client.Engine.RequestShutdown));
        client.Queue.PostContinuation(static () => { });

        client.RunLoop();

        Assert.Equal(2, client.Desktop.PumpCount);
        Assert.Equal(1, client.Desktop.WakeCount);
    }

    private sealed class LoopContext : IDisposable
    {
        internal ClientEngine Engine { get; }
        internal TestWindow Window { get; } = new(true);
        internal TestDesktop Desktop { get; }
        internal RecordingGraphicsBackend Graphics { get; } = new();
        internal EngineWorkQueue Queue { get; } = new();
        internal Action RunLoop { get; }

        /// <summary>Sets up a controlled desktop with fixed updates suspended.</summary>
        /// <param name="maxPumps">The number of iterations available to the simulated scenario.</param>
        internal LoopContext(int maxPumps)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            Engine = ClientGameTests.CreateEngine();
            Engine.UpdatesPerSecond = 0;
            Desktop = new TestDesktop(maxPumps);
            var windows = TestWindow.CreateManager(Window, static _ => new TestWindow(), Desktop.Wake);
            var ui = new UIManager();
            var input = new InputManager(Window, ui, InputBindingMapTests.CreateMap());
            Queue.SetWakeCallback(Desktop.Wake);
            typeof(ClientEngine).GetField("_desktop", flags)!.SetValue(Engine, Desktop);
            typeof(ClientEngine).GetField("_graphics", flags)!.SetValue(Engine, Graphics);
            typeof(ClientEngine).GetField("_workQueue", flags)!.SetValue(Engine, Queue);
            typeof(ClientEngine).GetProperty(nameof(ClientEngine.Windows))!.SetValue(Engine, windows);
            typeof(ClientEngine).GetProperty(nameof(ClientEngine.Ui))!.SetValue(Engine, ui);
            typeof(ClientEngine).GetProperty(nameof(ClientEngine.Input))!.SetValue(Engine, input);
            RunLoop = typeof(ClientEngine).GetMethod("RunLoop", flags)!.CreateDelegate<Action>(Engine);
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            Queue.Destroy();
            Desktop.FileDialogs.Destroy();
            Engine.Ui.Destroy();
            Engine.Input.Destroy();
            Engine.Windows.Destroy();
        }
    }

    private sealed class TestDesktop(int maxPumps) : DesktopBackend
    {
        internal Action<int> Wait { get; set; } = static _ => Assert.Fail("The client unexpectedly waited for events.");
        internal int PumpCount { get; private set; }
        internal int WakeCount { get; private set; }

        internal override IReadOnlyList<DisplayMonitor> Monitors => throw new NotSupportedException();
        internal override DisplayMonitor? MainMonitor => throw new NotSupportedException();
        internal override Clipboard Clipboard => throw new NotSupportedException();
        internal override FileDialogService FileDialogs { get; } = new SdlFileDialogService(static () => { });

        /// <inheritdoc/>
        internal override PlatformWindow CreateWindow(PlatformWindowOptions options, bool isPrimary) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        internal override bool PumpEvents()
        {
            PumpCount++;
            Assert.True(PumpCount <= maxPumps, "The client loop continued past the last simulated iteration.");
            return false;
        }

        /// <inheritdoc/>
        internal override void WaitEvents(int timeoutMilliseconds) => Wait(timeoutMilliseconds);

        /// <inheritdoc/>
        internal override void Wake() => WakeCount++;

        /// <inheritdoc/>
        internal override void Destroy() => throw new NotSupportedException();
    }

    private sealed class RecordingGraphicsBackend : GraphicsBackend
    {
        internal List<string> Calls { get; } = [];

        public override GraphicsDevice Device => throw new NotSupportedException();
        public override bool IsDestroyed => false;

        /// <inheritdoc/>
        internal override void PumpUploads() => Calls.Add("upload");

        /// <inheritdoc/>
        internal override void CollectDeferredReleases() => Calls.Add("collect");

        /// <inheritdoc/>
        internal override void Destroy() => throw new NotSupportedException();
    }
}