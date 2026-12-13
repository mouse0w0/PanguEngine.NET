using PanguEngine.Client.UI;
using PanguEngine.UI;
using PanguEngine.UI.Controls;
using PanguEngine.UI.Drawing;
using static PanguEngine.Tests.UI.TestThread;

namespace PanguEngine.Tests.UI;

[Collection(UIToolkitCollection.Name)]
public sealed class GameMenuTests
{
    [Fact]
    [UIThreadTest]
    public void ManagedMenuRequiresPostingCloseFromFrameUpdate()
    {
        var events = new List<string>();
        var root = new TickingPanel(events);
        var scene = new RecordingMenu(root);
        scene.FrameAction = _ =>
        {
            events.Add("frame");
            Assert.Throws<InvalidOperationException>(scene.Close);
            UIToolkit.Post(scene.Close);
        };
        var ticker = UIToolkit.CreateTicker(_ => events.Add("ticker"));
        var manager = new UIManager();
        manager.Open(scene);
        try
        {
            ticker.Start();
            manager.UpdateFrame(new Size(100, 100), 0.5, TimeSpan.FromSeconds(10));

            Assert.Equal(["ticker", "frame", "layout"], events);
            Assert.Same(scene, manager.CurrentMenu);
            manager.UpdateFrame(new Size(100, 100), 0.5, TimeSpan.FromSeconds(11));
            Assert.Null(manager.CurrentMenu);
            Assert.True(ticker.IsActive);
            Assert.False(scene.IsOpen);
        }
        finally
        {
            ticker.Stop();
            manager.Destroy();
        }
    }

    [Fact]
    [UIThreadTest]
    public void PreparingAStandaloneMenuLaysOutContentWithoutRunningGameUpdates()
    {
        var root = new Panel();
        var menu = new RecordingMenu(root)
        {
            FrameAction = _ => throw new InvalidOperationException("Unexpected game update.")
        };
        menu.Show();
        try
        {
            menu.PrepareFrame(new Size(100, 100));
            Assert.True(root.IsArrangeValid);
        }
        finally
        {
            menu.Close();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [UIThreadTest]
    public void TickerStartedFromGameFrameWaitsForTheNextToolkitFrame(bool post)
    {
        var times = new List<TimeSpan>();
        var ticker = UIToolkit.CreateTicker(times.Add);
        var scene = new RecordingMenu
        {
            FrameAction = _ =>
            {
                if (post)
                    UIToolkit.Post(ticker.Start);
                else
                    ticker.Start();
            }
        };
        var manager = new UIManager();
        manager.Open(scene);
        try
        {
            manager.UpdateFrame(new Size(100, 100), 0, TimeSpan.FromSeconds(10));
            Assert.Empty(times);
            manager.UpdateFrame(new Size(100, 100), 0, TimeSpan.FromSeconds(11));
            Assert.Equal([TimeSpan.FromSeconds(11)], times);
        }
        finally
        {
            ticker.Stop();
            manager.Destroy();
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData(Visibility.Hidden)]
    [InlineData(Visibility.Collapsed)]
    [UIThreadTest]
    public void MenuReceivesFixedAndFrameUpdatesWithoutVisibleContent(Visibility? visibility)
    {
        var fixedUpdates = 0;
        var frameUpdates = 0;
        var content = visibility is { } state ? new Panel { Visibility = state } : null;
        var menu = new RecordingMenu(content)
        {
            FixedAction = () => fixedUpdates++,
            FrameAction = _ => frameUpdates++
        };
        var manager = new UIManager();
        try
        {
            manager.Open(menu);
            manager.Update();
            manager.UpdateFrame(new Size(20, 20), 0);
            Assert.Equal(1, fixedUpdates);
            Assert.Equal(1, frameUpdates);
        }
        finally
        {
            manager.Destroy();
        }
    }

    [Fact]
    [UIThreadTest]
    public void PostsFromFrameCallbackRunDuringTheNextToolkitUpdate()
    {
        var events = new List<string>();
        var scene = new RecordingMenu();
        scene.FrameAction = _ =>
        {
            events.Add("frame");
            UIToolkit.Post(() => events.Add("posted"));
        };
        var manager = new UIManager();
        manager.Open(scene);
        try
        {
            manager.UpdateFrame(new Size(10, 10), 0, TimeSpan.Zero);
            Assert.Equal(["frame"], events);
            manager.UpdateFrame(new Size(10, 10), 0, TimeSpan.FromSeconds(1));
            Assert.Equal(["frame", "posted", "frame"], events);
        }
        finally
        {
            manager.Destroy();
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [UIThreadTest]
    public void UpdatingMenuRejectsReentryAndDirectDrawing(bool fixedUpdate)
    {
        var scene = new RecordingMenu();
        var calls = 0;

        void Check()
        {
            calls++;
            Assert.Throws<InvalidOperationException>(scene.Update);
            Assert.Throws<InvalidOperationException>(() => scene.UpdateFrame(0));
            Assert.Throws<InvalidOperationException>(() => scene.PrepareFrame(new Size(10, 10)));
            Assert.Throws<InvalidOperationException>(() => scene.CreateDrawCommandList());
            Assert.Throws<InvalidOperationException>(() => new DrawCommandList().Append(scene));
        }

        scene.FixedAction = Check;
        scene.FrameAction = _ => Check();
        scene.Show();

        if (fixedUpdate)
            scene.Update();
        else
            scene.UpdateFrame(0);

        Assert.Equal(1, calls);
        Assert.Null(Record.Exception(() => scene.CreateDrawCommandList()));
        scene.Close();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [UIThreadTest]
    public void ClosingDuringCallbackCannotReopenSameMenuUntilCallbackReturns(bool fixedUpdate)
    {
        var scene = new RecordingMenu();

        void CloseAndReopen()
        {
            scene.Close();
            Assert.Throws<InvalidOperationException>(scene.Show);
        }

        scene.FixedAction = CloseAndReopen;
        scene.FrameAction = _ => CloseAndReopen();
        scene.Show();

        if (fixedUpdate)
            scene.Update();
        else
            scene.UpdateFrame(0);

        Assert.False(scene.IsOpen);
        scene.Show();
        scene.Close();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [UIThreadTest]
    public void CallbackFailureAllowsTheNextUpdate(bool fixedUpdate)
    {
        var expected = new InvalidOperationException("update failed");
        var menu = new RecordingMenu
        {
            FixedAction = () => throw expected,
            FrameAction = _ => throw expected
        };
        menu.Show();
        try
        {
            Action update = fixedUpdate ? menu.Update : () => menu.UpdateFrame(0.5);
            Assert.Same(expected, Assert.Throws<InvalidOperationException>(update));
            var calls = 0;
            menu.FixedAction = () => calls++;
            menu.FrameAction = _ => calls++;
            update();
            Assert.Equal(1, calls);
        }
        finally
        {
            menu.Close();
        }
    }

    [Fact]
    [UIThreadTest]
    public void FrameCallbackFailureStopsManagerUiPreparationAndAllowsNextFrame()
    {
        var events = new List<string>();
        var expected = new InvalidOperationException("frame update failed");
        var root = new TickingPanel(events);
        var scene = new RecordingMenu(root)
        {
            FrameAction = _ =>
            {
                events.Add("frame");
                throw expected;
            }
        };
        var ticker = UIToolkit.CreateTicker(_ => events.Add("ticker"));
        var manager = new UIManager();
        manager.Open(scene);
        try
        {
            ticker.Start();
            UIToolkit.Post(() => events.Add("post"));

            var actual = Assert.Throws<InvalidOperationException>(() =>
                manager.UpdateFrame(new Size(100, 100), 0.25, TimeSpan.FromSeconds(10)));

            Assert.Same(expected, actual);
            Assert.Equal(["post", "ticker", "frame"], events);
            Assert.False(scene.IsUpdating);
            Assert.True(ticker.IsActive);
            Assert.False(root.IsMeasureValid);
            Assert.False(root.IsArrangeValid);

            events.Clear();
            scene.FrameAction = alpha =>
            {
                Assert.Equal(0.5, alpha);
                events.Add("frame");
            };
            manager.UpdateFrame(new Size(100, 100), 0.5, TimeSpan.FromSeconds(11));

            Assert.Equal(["ticker", "frame", "layout"], events);
        }
        finally
        {
            ticker.Stop();
            manager.Destroy();
        }
    }

    [Theory(Skip = UIThreadTestAttribute.DebugOnly)]
    [InlineData(true)]
    [InlineData(false)]
    [UIThreadTest]
    public void OpenMenuRejectsUpdatesFromAnotherThreadWhenIdle(bool fixedUpdate)
    {
        var fixedUpdates = 0;
        var alphas = new List<double>();
        var scene = new RecordingMenu
        {
            FixedAction = () => fixedUpdates++,
            FrameAction = alphas.Add
        };
        scene.Show();
        try
        {
            Action update = fixedUpdate ? scene.Update : () => scene.UpdateFrame(0.9);
            var error = RunOnBackgroundThread(() => Record.Exception(update));

            Assert.IsType<InvalidOperationException>(error);
            Assert.Equal(0, fixedUpdates);
            Assert.Empty(alphas);
            Assert.False(scene.IsUpdating);

            scene.Update();
            scene.UpdateFrame(0.25);

            Assert.Equal(1, fixedUpdates);
            Assert.Equal([0.25], alphas);
        }
        finally
        {
            scene.Close();
        }
    }

    private sealed class RecordingMenu(UIElement? root = null) : GameMenu(root)
    {
        internal Action? FixedAction { get; set; }
        internal Action<double>? FrameAction { get; set; }

        protected override void OnFixedUpdate() => FixedAction?.Invoke();
        protected override void OnFrameUpdate(double alpha) => FrameAction?.Invoke(alpha);
    }

    private sealed class TickingPanel(List<string> events) : Panel
    {
        protected override Size MeasureContent(Size availableSize)
        {
            events.Add("layout");
            return new Size(40, 30);
        }
    }
}