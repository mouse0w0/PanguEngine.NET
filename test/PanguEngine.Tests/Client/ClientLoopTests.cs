using PanguEngine.Client;
using PanguEngine.Graphics;
using PanguEngine.Tests.Windowing;

namespace PanguEngine.Tests.Client;

public sealed class ClientLoopTests
{
    [Fact]
    public void ContinuationPredicateStopsAfterCurrentIteration()
    {
        var shouldContinue = true;
        var renderCount = 0;
        var loop = new ClientLoop(
            () => shouldContinue,
            () => shouldContinue = false,
            () => { },
            _ => renderCount++);
        loop.UpdatesPerSecond = 0;

        loop.Run();

        Assert.Equal(1, renderCount);
        Assert.False(loop.IsRunning);
    }

    [Fact]
    public void RenderProcessesUploadsBeforeDrawingAndReleasesAfterwards()
    {
        var primary = new TestWindow(true);
        var windows = TestWindow.CreateManager(primary, static _ => new TestWindow());
        var calls = new List<string>();
        primary.PreRender += (_, _) => calls.Add("prepare");
        primary.Render += (_, _) => calls.Add("draw");

        ClientLoop.Render(windows, new RecordingGraphicsBackend(calls), 0);

        Assert.Equal(["prepare", "upload", "draw", "collect"], calls);
        windows.Destroy();
    }

    private sealed class RecordingGraphicsBackend(List<string> calls) : GraphicsBackend
    {
        public override GraphicsDevice Device => throw new NotSupportedException();
        public override bool IsDestroyed => false;

        /// <inheritdoc/>
        internal override void PumpUploads() => calls.Add("upload");

        /// <inheritdoc/>
        internal override void CollectDeferredReleases() => calls.Add("collect");

        /// <summary>The recording backend has no device to shut down.</summary>
        internal override void Destroy() => throw new NotSupportedException();
    }
}