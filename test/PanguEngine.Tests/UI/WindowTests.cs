using PanguEngine.ComponentModel;
using PanguEngine.UI;
using PanguEngine.UI.Controls;
using PanguEngine.UI.Styling;
using static PanguEngine.Tests.UI.TestThread;

namespace PanguEngine.Tests.UI;

[Collection(UIToolkitCollection.Name)]
public sealed class WindowTests
{
    [Fact]
    public void ScaleDefaultsToOneAndRejectsInvalidValuesWithoutChangingState()
    {
        var scene = new Window();
        Assert.Equal(1, scene.Scale);
        Assert.True(scene.UseLayoutRounding);

        scene.Scale = 1.5;

        Assert.Equal(1.5, scene.Scale);
        Assert.Throws<ArgumentOutOfRangeException>(() => scene.Scale = double.NaN);
        Assert.Throws<ArgumentOutOfRangeException>(() => scene.Scale = double.PositiveInfinity);
        Assert.Throws<ArgumentOutOfRangeException>(() => scene.Scale = 0);
        Assert.Throws<ArgumentOutOfRangeException>(() => scene.Scale = -1);
        Assert.Equal(1.5, scene.Scale);
    }

    [Fact(Skip = UIThreadTestAttribute.DebugOnly)]
    [UIThreadTest]
    public void OpenWindowScaleRejectsWrongThread()
    {
        var scene = new Window();
        scene.Show();
        var error = RunOnBackgroundThread(() => Record.Exception(() => scene.Scale = 2));

        Assert.IsType<InvalidOperationException>(error);
        Assert.Equal(1, scene.Scale);
        scene.Close();
    }

    [Fact(Skip = UIThreadTestAttribute.DebugOnly)]
    [UIThreadTest]
    public void OpenWindowLayoutRoundingRejectsWrongThreadButAllowsSameValue()
    {
        var scene = new Window();
        scene.Show();
        var (changeError, sameValueError) = RunOnBackgroundThread(() => (
            Record.Exception(() => scene.UseLayoutRounding = false),
            Record.Exception(() => scene.UseLayoutRounding = true)));

        Assert.IsType<InvalidOperationException>(changeError);
        Assert.Null(sameValueError);
        Assert.True(scene.UseLayoutRounding);
        scene.Close();
    }

    [Fact]
    [UIThreadTest]
    public void WindowScaleCannotChangeDuringLayout()
    {
        Window scene = null!;
        Exception? error = null;
        var root = new LayoutNode
        {
            MeasureAction = () => error = Record.Exception(() => scene.Scale = 2)
        };
        scene = new Window(root);
        scene.Show();

        scene.PrepareFrame(new Size(100, 80));

        Assert.IsType<InvalidOperationException>(error);
        Assert.Equal(1, scene.Scale);
        scene.Close();
    }

    [Fact]
    [UIThreadTest]
    public void WindowLayoutRoundingCannotChangeDuringLayout()
    {
        Window scene = null!;
        Exception? error = null;
        var root = new LayoutNode
        {
            MeasureAction = () =>
                error = Record.Exception(() => scene.UseLayoutRounding = false)
        };
        scene = new Window(root);
        scene.Show();

        scene.PrepareFrame(new Size(100, 80));

        Assert.IsType<InvalidOperationException>(error);
        Assert.True(scene.UseLayoutRounding);
        scene.Close();
    }

    [Fact]
    public void ManualMeasureCallbackCanChangeScaleButCannotCommitInvalidatedPass()
    {
        Window scene = null!;
        Exception? error = null;
        var root = new LayoutNode
        {
            MeasureAction = () => error = Record.Exception(() => scene.Scale = 2)
        };
        scene = new Window(root);

        root.Measure(new Size(100, 80));

        Assert.Null(error);
        Assert.Equal(2, scene.Scale);
        Assert.False(root.IsMeasureValid);
        Assert.False(root.IsArrangeValid);
    }

    [Fact]
    [UIThreadTest]
    public void ScaleChangeImmediatelyInvalidatesEntireRootSubtree()
    {
        var root = new Canvas();
        var child = new Canvas();
        var grandchild = new LayoutNode { Width = 1, Height = 1 };
        child.Children.Add(grandchild);
        root.Children.Add(child);
        var scene = new Window(root);
        scene.Show();
        scene.PrepareFrame(new Size(100, 80));
        Assert.True(root.IsMeasureValid);
        Assert.True(child.IsMeasureValid);
        Assert.True(grandchild.IsMeasureValid);

        scene.Scale = 2;

        Assert.False(root.IsMeasureValid);
        Assert.False(root.IsArrangeValid);
        Assert.False(child.IsMeasureValid);
        Assert.False(child.IsArrangeValid);
        Assert.False(grandchild.IsMeasureValid);
        Assert.False(grandchild.IsArrangeValid);
        scene.Close();
    }

    [Fact]
    [UIThreadTest]
    public void LayoutRoundingChangeImmediatelyInvalidatesEntireRootSubtree()
    {
        var root = new Canvas();
        var child = new Canvas();
        var grandchild = new LayoutNode { Width = 1, Height = 1 };
        child.Children.Add(grandchild);
        root.Children.Add(child);
        var scene = new Window(root);
        scene.Show();
        scene.PrepareFrame(new Size(100, 80));

        scene.UseLayoutRounding = false;

        Assert.False(root.IsMeasureValid);
        Assert.False(root.IsArrangeValid);
        Assert.False(child.IsMeasureValid);
        Assert.False(child.IsArrangeValid);
        Assert.False(grandchild.IsMeasureValid);
        Assert.False(grandchild.IsArrangeValid);
        scene.Close();
    }

    [Fact]
    [UIThreadTest]
    public void ExtremelySmallScaleRejectsNonFiniteLogicalViewportBeforeLayout()
    {
        var root = new LayoutNode();
        var scene = new Window(root) { Scale = double.Epsilon };
        scene.Show();

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            scene.PrepareFrame(new Size(100, 80)));

        Assert.Equal(0, root.MeasureCalls);
        Assert.Equal(0, root.ArrangeCalls);
        scene.Close();
    }

    [Fact]
    [UIThreadTest]
    public void AssigningSameScaleDoesNotInvalidateLayout()
    {
        var root = new LayoutNode();
        var scene = new Window(root);
        scene.Show();
        scene.PrepareFrame(new Size(100, 80));

        scene.Scale = 1;

        Assert.True(root.IsMeasureValid);
        Assert.True(root.IsArrangeValid);
        scene.Close();
    }

    [Fact]
    public void RootCanBeReplacedAndClearedWhileClosed()
    {
        var oldRoot = new Canvas();
        var oldChild = new LayoutNode();
        oldRoot.Children.Add(oldChild);
        var newRoot = new Canvas();
        var newChild = new LayoutNode();
        newRoot.Children.Add(newChild);
        var scene = new Window(oldRoot);
        Assert.Same(scene, oldChild.Window);

        scene.Content = newRoot;

        Assert.Null(oldRoot.Window);
        Assert.Null(oldChild.Window);
        Assert.Same(scene, newRoot.Window);
        Assert.Same(scene, newChild.Window);

        scene.Content = null;

        Assert.Null(scene.Content);
        Assert.Null(newRoot.Window);
        Assert.Null(newChild.Window);
    }

    [Fact]
    [UIThreadTest]
    public void RootTransferWhileClosedInvalidatesExistingLayoutCacheOnReopen()
    {
        var incoming = new LayoutNode { Width = 50, Height = 50 };
        var source = new Window(incoming);
        var target = new Window(new LayoutNode());
        source.Show();
        source.PrepareFrame(new Size(100, 100));
        source.Close();
        Assert.True(incoming.IsMeasureValid);
        Assert.True(incoming.IsArrangeValid);
        Assert.Equal(1, incoming.ArrangeCalls);

        target.Content = incoming;

        Assert.Null(source.Content);
        Assert.False(incoming.IsMeasureValid);
        Assert.False(incoming.IsArrangeValid);

        target.Show();
        target.PrepareFrame(new Size(100, 100));

        Assert.True(incoming.IsMeasureValid);
        Assert.True(incoming.IsArrangeValid);
        Assert.Equal(new Rect(25, 25, 50, 50), incoming.Bounds);
        Assert.Equal(2, incoming.ArrangeCalls);
        target.Close();
    }

    [Fact]
    [UIThreadTest]
    public void ContentTransferAcrossWindowsWithEqualLayoutSettingsInvalidatesEntireSubtree()
    {
        var incoming = new Canvas();
        var child = new Canvas();
        var grandchild = new LayoutNode { Width = 1, Height = 1 };
        child.Children.Add(grandchild);
        incoming.Children.Add(child);
        var source = new Window(incoming);
        var target = new Window();
        source.Show();
        target.Show();
        source.PrepareFrame(new Size(100, 100));
        Assert.True(incoming.IsMeasureValid);
        Assert.True(child.IsMeasureValid);
        Assert.True(grandchild.IsMeasureValid);

        target.Content = incoming;

        Assert.False(incoming.IsMeasureValid);
        Assert.False(incoming.IsArrangeValid);
        Assert.False(child.IsMeasureValid);
        Assert.False(child.IsArrangeValid);
        Assert.False(grandchild.IsMeasureValid);
        Assert.False(grandchild.IsArrangeValid);
        target.Close();
        source.Close();
    }

    [Fact]
    public void ChildMovesFromParentToWindowContent()
    {
        var sourceRoot = new Canvas();
        var incoming = new Canvas();
        var leaf = new LayoutNode();
        incoming.Children.Add(leaf);
        sourceRoot.Children.Add(incoming);
        var source = new Window(sourceRoot);
        var target = new Window();

        target.Content = incoming;

        Assert.Empty(sourceRoot.Children);
        Assert.Null(incoming.Parent);
        Assert.Same(source, sourceRoot.Window);
        Assert.Same(target, incoming.Window);
        Assert.Same(target, leaf.Window);
    }

    [Fact]
    public void MovingContentBetweenWindowsClearsTheSource()
    {
        var incoming = new Canvas();
        var leaf = new LayoutNode();
        incoming.Children.Add(leaf);
        var source = new Window(incoming);
        var target = new Window();

        target.Content = incoming;

        Assert.Null(source.Content);
        Assert.Same(incoming, target.Content);
        Assert.Same(target, incoming.Window);
        Assert.Same(target, leaf.Window);
    }

    [Fact]
    [UIThreadTest]
    public void ContentMovesBetweenOpenWindowsOnTheirOwnerThread()
    {
        var incoming = new LayoutNode();
        var oldTargetRoot = new LayoutNode();
        var source = new Window(incoming);
        var target = new Window(oldTargetRoot);
        source.Show();
        target.Show();

        target.Content = incoming;

        Assert.Null(source.Content);
        Assert.Null(oldTargetRoot.Window);
        Assert.Same(incoming, target.Content);
        Assert.Same(target, incoming.Window);
        target.Close();
        source.Close();
    }

    [Fact]
    public void DescendantCanBecomeContentWithoutLeavingTheSameWindow()
    {
        var oldRoot = new Canvas();
        var incoming = new Canvas();
        var leaf = new LayoutNode();
        incoming.Children.Add(leaf);
        oldRoot.Children.Add(incoming);
        var scene = new Window(oldRoot);

        scene.Content = incoming;

        Assert.Null(incoming.Parent);
        Assert.Null(oldRoot.Window);
        Assert.Same(scene, incoming.Window);
        Assert.Same(scene, leaf.Window);
    }

    [Fact(Skip = UIThreadTestAttribute.DebugOnly)]
    [UIThreadTest]
    public void RootTransferOnBackgroundThreadFailsBeforeMutation()
    {
        var incoming = new Canvas();
        var source = new Window(incoming);
        source.Show();
        var oldRoot = new Canvas();
        var target = new Window(oldRoot);
        target.Show();
        try
        {
            var error = RunOnBackgroundThread(() => Record.Exception(() => target.Content = incoming));

            Assert.IsType<InvalidOperationException>(error);
            Assert.Same(incoming, source.Content);
            Assert.Same(source, incoming.Window);
            Assert.Same(oldRoot, target.Content);
            Assert.Same(target, oldRoot.Window);
        }
        finally
        {
            target.Close();
            source.Close();
        }
    }

    [Fact]
    [UIThreadTest]
    public void RootCannotChangeDuringLayout()
    {
        var oldRoot = new LayoutNode();
        var replacement = new LayoutNode();
        var scene = new Window(oldRoot);
        Exception? error = null;
        oldRoot.MeasureAction = () =>
            error = Record.Exception(() => scene.Content = replacement);
        scene.Show();

        scene.PrepareFrame(new Size(20, 20));

        Assert.IsType<InvalidOperationException>(error);
        Assert.Same(oldRoot, scene.Content);
        Assert.Same(scene, oldRoot.Window);
        Assert.Null(replacement.Window);
        scene.Close();
    }

    [Fact]
    [UIThreadTest]
    public void AssigningCurrentRootIsANoOpBeforeThreadValidation()
    {
        var root = new LayoutNode();
        var scene = new Window(root);
        scene.Show();
        var error = RunOnBackgroundThread(() => Record.Exception(() => scene.Content = root));

        Assert.Null(error);
        Assert.Same(root, scene.Content);
        Assert.Same(scene, root.Window);
        scene.Close();
    }

    [Fact]
    [UIThreadTest]
    public void OpenAndCloseExposeExpectedRootStatesToCallbacks()
    {
        var root = new LayoutNode();
        var states = new List<string>();
        RecordingWindow scene = null!;
        scene = new RecordingWindow(root)
        {
            Opening = () =>
                states.Add(ReferenceEquals(root.Window, scene) ? "opening-associated" : "opening-unassociated"),
            Opened = () =>
                states.Add(ReferenceEquals(root.Window, scene) ? "opened-associated" : "opened-unassociated"),
            Closing = () =>
                states.Add(ReferenceEquals(root.Window, scene) ? "closing-associated" : "closing-unassociated"),
            Closed = () =>
                states.Add(ReferenceEquals(root.Window, scene) ? "closed-associated" : "closed-unassociated")
        };

        scene.Show();
        scene.Close();

        Assert.Equal(
            ["opening-associated", "opened-associated", "closing-associated", "closed-associated"],
            states);
        Assert.Same(scene, root.Window);
    }

    [Fact]
    [UIThreadTest]
    public void RootCanChangeInEveryLifecycleCallback()
    {
        var openingRoot = new LayoutNode();
        var openedRoot = new LayoutNode();
        var closingRoot = new LayoutNode();
        var closedRoot = new LayoutNode();
        RecordingWindow scene = null!;
        scene = new RecordingWindow
        {
            Opening = () => scene.Content = openingRoot,
            Opened = () => scene.Content = openedRoot,
            Closing = () => scene.Content = closingRoot,
            Closed = () => scene.Content = closedRoot
        };

        scene.Show();
        scene.Close();

        Assert.Null(openingRoot.Window);
        Assert.Null(openedRoot.Window);
        Assert.Null(closingRoot.Window);
        Assert.Same(closedRoot, scene.Content);
        Assert.Same(scene, closedRoot.Window);
    }

    [Fact]
    [UIThreadTest]
    public void ClosingAnUnopenedOrClosedWindowRetainsItsContent()
    {
        var scene = new Window(new LayoutNode());

        scene.Close();
        scene.Show();
        scene.Close();
        scene.Close();

        Assert.Same(scene, scene.Content!.Window);
    }

    [Fact(Skip = UIThreadTestAttribute.DebugOnly)]
    [UIThreadTest]
    public void ClosedWindowCannotReopenOutsideTheToolkitThread()
    {
        var scene = new Window(new LayoutNode());
        scene.Show();
        scene.Close();
        var error = RunOnBackgroundThread(() => Record.Exception(scene.Show));

        Assert.IsType<InvalidOperationException>(error);
        Assert.False(scene.IsOpen);
        Assert.Same(scene, scene.Content!.Window);
    }

    [Fact]
    [UIThreadTest]
    public void ShowingAnOpenWindowDoesNotRepeatOpeningCallbacks()
    {
        var openings = 0;
        var window = new RecordingWindow(new LayoutNode()) { Opened = () => openings++ };
        window.Show();
        var surface = window.Surface;
        window.Show();
        window.Hide();
        window.Show();
        Assert.Equal(1, openings);
        Assert.Same(surface, window.Surface);
        Assert.Same(window, window.Content!.Window);
        window.Close();
        window.Show();
        Assert.Equal(2, openings);
        window.Close();
    }

    [Fact]
    [UIThreadTest]
    public void OpeningAndOpenedCanPostUntilUpdate()
    {
        var calls = 0;
        var scene = new RecordingWindow(new LayoutNode())
        {
            Opening = () => UIToolkit.Post(() => calls++),
            Opened = () => UIToolkit.Post(() => calls++)
        };

        scene.Show();

        Assert.Equal(0, calls);
        UIToolkit.UpdateFrame(TimeSpan.Zero);
        scene.PrepareFrame(new Size(20, 20));
        Assert.Equal(2, calls);
        scene.Close();
    }

    [Fact]
    [UIThreadTest]
    public void CloseDoesNotRejectOrDiscardGlobalPosts()
    {
        var calls = 0;
        Exception? postError = null;
        var scene = new RecordingWindow(new LayoutNode())
        {
            Closing = () =>
            {
                var thread = new Thread(() => postError = Record.Exception(() =>
                    UIToolkit.Post(() => calls++))) { IsBackground = true };
                thread.Start();
                Assert.True(thread.Join(TimeSpan.FromSeconds(5)));
            }
        };
        scene.Show();
        Exception? beforeCloseError = null;
        var beforeCloseThread = new Thread(() => beforeCloseError = Record.Exception(() =>
            UIToolkit.Post(() => calls++))) { IsBackground = true };
        beforeCloseThread.Start();
        Assert.True(beforeCloseThread.Join(TimeSpan.FromSeconds(5)));
        Assert.Null(beforeCloseError);

        scene.Close();
        scene.Show();
        UIToolkit.UpdateFrame(TimeSpan.Zero);
        scene.PrepareFrame(new Size(20, 20));

        Assert.Equal(2, calls);
        Assert.Null(postError);
        scene.Close();
    }

    [Fact(Skip = UIThreadTestAttribute.DebugOnly)]
    [UIThreadTest]
    public void CloseInsideGlobalPostStillRejectsBackgroundReopen()
    {
        var scene = new Window(new LayoutNode());
        Exception? reopenError = null;
        scene.Show();
        UIToolkit.Post(() =>
        {
            scene.Close();
            reopenError = RunOnBackgroundThread(() => Record.Exception(scene.Show));
        });

        UIToolkit.UpdateFrame(TimeSpan.Zero);

        Assert.IsType<InvalidOperationException>(reopenError);
        scene.Show();
        scene.Close();
    }

    [Fact]
    [UIThreadTest]
    public void OpeningFailurePreservesStateAndStopsLifecycleCallbacks()
    {
        var postedCalls = 0;
        var callbacks = new List<string>();
        var expected = new InvalidOperationException("opening failed");
        RecordingWindow scene = null!;
        scene = new RecordingWindow(new LayoutNode())
        {
            Opening = () =>
            {
                UIToolkit.Post(() => postedCalls++);
                throw expected;
            },
            Opened = () => callbacks.Add("opened"),
            Closing = () => callbacks.Add("closing"),
            Closed = () => callbacks.Add("closed")
        };

        var actual = Assert.Throws<InvalidOperationException>(scene.Show);

        Assert.Same(expected, actual);
        Assert.Same(scene, scene.Content!.Window);
        Assert.True(scene.IsOpen);
        Assert.Empty(callbacks);
        scene.Show();
        Assert.Empty(callbacks);
        UIToolkit.UpdateFrame(TimeSpan.Zero);
        scene.PrepareFrame(new Size(20, 20));
        Assert.Equal(1, postedCalls);
        scene.Close();
    }

    [Fact]
    [UIThreadTest]
    public void OpenedFailurePreservesStateWithoutAutomaticClose()
    {
        var postedCalls = 0;
        var callbacks = new List<string>();
        var expected = new InvalidOperationException("opened failed");
        RecordingWindow scene = null!;
        scene = new RecordingWindow(new LayoutNode())
        {
            Opened = () =>
            {
                UIToolkit.Post(() => postedCalls++);
                throw expected;
            },
            Closing = () => callbacks.Add("closing"),
            Closed = () => callbacks.Add("closed")
        };

        var actual = Assert.Throws<InvalidOperationException>(scene.Show);

        Assert.Same(expected, actual);
        Assert.Same(scene, scene.Content!.Window);
        Assert.True(scene.IsOpen);
        Assert.Empty(callbacks);
        scene.Show();
        Assert.Empty(callbacks);
        UIToolkit.UpdateFrame(TimeSpan.Zero);
        scene.PrepareFrame(new Size(20, 20));
        Assert.Equal(1, postedCalls);
        scene.Close();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [UIThreadTest]
    public void CloseFailurePreservesOriginalExceptionAndStopsLifecycle(bool failOnClosed)
    {
        var expected = new InvalidOperationException("close failed");
        var callbacks = new List<string>();
        var scene = new RecordingWindow(new LayoutNode())
        {
            Closing = () =>
            {
                callbacks.Add("closing");
                if (!failOnClosed)
                    throw expected;
            },
            Closed = () =>
            {
                callbacks.Add("closed");
                throw expected;
            }
        };
        scene.Show();

        var actual = Assert.Throws<InvalidOperationException>(scene.Close);

        Assert.Same(expected, actual);
        string[] expectedCallbacks = failOnClosed ? ["closing", "closed"] : ["closing"];
        Assert.Equal(expectedCallbacks, callbacks);
        Assert.False(scene.IsOpen);
        Assert.Null(Record.Exception(() => UIToolkit.Post(() => { })));
    }

    [Fact]
    [UIThreadTest]
    public void LayoutRoundingChangeInvalidatesAndReflowsLayout()
    {
        var root = new WindowLayoutProbe { CoreDesiredSize = new Size(10.25, 10.25) };
        var window = new Window(root);
        window.Show();
        window.PrepareFrame(new Size(100, 100));
        Assert.Equal(new Size(11, 11), root.DesiredSize);

        window.UseLayoutRounding = false;

        Assert.False(root.IsMeasureValid);
        Assert.False(root.IsArrangeValid);
        window.PrepareFrame(new Size(100, 100));
        Assert.Equal(new Size(10.25, 10.25), root.DesiredSize);
        window.Close();
    }

    [Fact]
    [UIThreadTest]
    public void ReopeningReusesLayoutCacheUntilLayoutEnvironmentChanges()
    {
        var root = new WindowLayoutProbe { CoreDesiredSize = new Size(10.25, 10.25) };
        var window = new Window(root);
        var viewport = new Size(100, 100);
        window.Show();
        window.PrepareFrame(viewport);
        window.Close();
        var measureCalls = root.MeasureCalls;
        var arrangeCalls = root.ArrangeCalls;

        window.Show();
        window.PrepareFrame(viewport);
        window.Close();

        Assert.Equal(measureCalls, root.MeasureCalls);
        Assert.Equal(arrangeCalls, root.ArrangeCalls);

        window.UseLayoutRounding = false;
        window.Show();
        window.PrepareFrame(viewport);

        Assert.Equal(measureCalls + 1, root.MeasureCalls);
        Assert.Equal(arrangeCalls + 1, root.ArrangeCalls);
        window.Close();
    }

    [Fact]
    [UIThreadTest]
    public void UpdateUsesViewportBoundsAndExistingLayoutCaches()
    {
        var root = new WindowLayoutProbe { CoreDesiredSize = new Size(5, 5) };
        var window = new Window(root);
        window.Show();

        window.PrepareFrame(new Size(20, 10));

        Assert.Equal(new Size(20, 10), root.LastMeasureConstraint);
        Assert.Equal(new Size(20, 10), root.LastArrangeSize);
        Assert.Equal(new Rect(0, 0, 20, 10), root.Bounds);
        Assert.Equal(1, root.MeasureCalls);
        Assert.Equal(1, root.ArrangeCalls);

        window.PrepareFrame(new Size(20, 10));
        Assert.Equal(1, root.MeasureCalls);
        Assert.Equal(1, root.ArrangeCalls);

        window.PrepareFrame(new Size(30, 15));
        Assert.Equal(2, root.MeasureCalls);
        Assert.Equal(2, root.ArrangeCalls);
        Assert.Equal(new Rect(0, 0, 30, 15), root.Bounds);
        window.Close();
    }

    [Fact]
    [UIThreadTest]
    public void UpdateMeasuresAndArrangesZeroOriginViewport()
    {
        var root = new LayoutNode();
        var scene = new Window(root);
        scene.Show();

        scene.PrepareFrame(new Size(100, 80));

        Assert.Equal(new Size(100, 80), root.LastMeasureConstraint);
        Assert.Equal(new Size(100, 80), root.LastArrangeSize);
        Assert.Equal(new Rect(0, 0, 100, 80), root.Bounds);
        scene.Close();
    }

    [Fact(Skip = UIThreadTestAttribute.DebugOnly)]
    [UIThreadTest]
    public void OpenWindowOperationsRejectWrongThread()
    {
        var scene = new Window(new LayoutNode());
        scene.Show();
        var (updateError, closeError) = RunOnBackgroundThread(() => (
            Record.Exception(() => scene.PrepareFrame(new Size(20, 20))),
            Record.Exception(scene.Close)));

        Assert.IsType<InvalidOperationException>(updateError);
        Assert.IsType<InvalidOperationException>(closeError);
        scene.Close();
    }

    [Fact]
    [UIThreadTest]
    public void IsOpenNotifiesBeforeLifecycleCallbacksAndPreservesOwnership()
    {
        var events = new List<string>();
        var root = new LayoutNode();
        var scene = new RecordingWindow(root);
        scene.Opening = () =>
        {
            Assert.True(scene.IsOpen);
            events.Add("opening");
        };
        scene.Opened = () => events.Add("opened");
        scene.Closing = () =>
        {
            Assert.False(scene.IsOpen);
            Assert.Throws<InvalidOperationException>(scene.Close);
            events.Add("closing");
        };
        scene.Closed = () => events.Add("closed");
        using var subscription = scene.Subscribe(Window.IsOpenProperty, (_, change) =>
        {
            Assert.Equal(change.NewValue, scene.IsOpen);
            events.Add(change.NewValue ? "state:true" : "state:false");
        });

        Assert.Empty(events);
        Assert.False(scene.GetValue(Window.IsOpenProperty));
        Assert.Throws<InvalidOperationException>(() => scene.SetValue(Window.IsOpenProperty, true));
        scene.Show();
        scene.Close();
        scene.Close();

        Assert.Equal(["state:true", "opening", "opened", "state:false", "closing", "closed"], events);
        Assert.Same(root, scene.Content);
        Assert.Same(scene, root.Window);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [UIThreadTest]
    public void IsOpenNotificationFailurePreservesStateAndStopsLaterNotifications(bool opening)
    {
        var scene = new RecordingWindow(new LayoutNode());
        if (!opening)
            scene.Show();
        var callbacks = new List<string>();
        scene.Opening = () => callbacks.Add("opening");
        scene.Closing = () => callbacks.Add("closing");
        var expected = new InvalidOperationException("state notification failed");
        using var failure = scene.Subscribe(Window.IsOpenProperty, (_, _) => throw expected);
        var laterCalls = 0;
        using var later = scene.Subscribe(Window.IsOpenProperty, (_, _) => laterCalls++);

        Assert.Same(expected, Assert.Throws<InvalidOperationException>(() =>
        {
            if (opening)
                scene.Show();
            else
                scene.Close();
        }));
        Assert.Equal(opening, scene.IsOpen);
        Assert.Empty(callbacks);
        Assert.Equal(0, laterCalls);
        if (opening)
            scene.Show();
        else
            Assert.Throws<InvalidOperationException>(scene.Show);
        failure.Dispose();
        scene.Close();
        Assert.False(scene.IsOpen);
        Assert.Equal(opening ? 1 : 0, laterCalls);
    }

    [Fact(Skip = UIThreadTestAttribute.DebugOnly)]
    [UIThreadTest]
    public void ClosingWindowStillEnforcesOwnerThread()
    {
        var scene = new RecordingWindow(new LayoutNode());
        var originalScale = scene.Scale;
        Exception? error = null;
        scene.Closing = () =>
        {
            Assert.False(scene.IsOpen);
            error = RunOnBackgroundThread(() => Record.Exception(() => scene.Scale = originalScale + 1));
        };

        scene.Show();
        scene.Close();

        Assert.IsType<InvalidOperationException>(error);
        Assert.Equal(originalScale, scene.Scale);
    }

    [Fact]
    public void StyleSheetReplacementRejectsNull()
    {
        var scene = new Window();
        Assert.Throws<ArgumentNullException>(() => scene.SetStyleSheets(null!));
        Assert.Throws<ArgumentNullException>(() => scene.SetBaseStyleSheets(null!));
    }

    [Fact]
    public void StyleSheetChangeFailureKeepsTheCurrentSnapshotAndLaterNodesPending()
    {
        var first = new ProbeNode();
        var second = new ProbeNode();
        var root = new Panel();
        root.Children.Add(first);
        root.Children.Add(second);
        var scene = new Window(root);

        first.PropertyChanged += (_, e) =>
        {
            if (ReferenceEquals(e.Property, ProbeNode.ValueProperty))
                throw new InvalidOperationException("first-fail");
        };

        scene.SetStyleSheets(TargetStyleSheets);
        var exception = Assert.Throws<InvalidOperationException>(root.UpdateStyles);
        Assert.Equal("first-fail", exception.Message);
        Assert.Equal(0, second.Value);
        Assert.Equal(2, first.Value);
        Assert.False(second.IsStyleSubtreeValid);
    }

    [Fact]
    public void StyleSheetChangeStopsAtFirstNotificationFailure()
    {
        var first = new ProbeNode();
        var second = new ProbeNode();
        var third = new ProbeNode();
        var root = new Panel();
        root.Children.Add(first);
        root.Children.Add(second);
        root.Children.Add(third);
        var scene = new Window(root);
        var firstError = new InvalidOperationException("first");
        var secondError = new InvalidOperationException("second");
        var secondNotified = false;
        var thirdNotified = false;
        first.PropertyChanged += (_, e) =>
        {
            if (ReferenceEquals(e.Property, ProbeNode.ValueProperty))
                throw firstError;
        };
        second.PropertyChanged += (_, e) =>
        {
            if (ReferenceEquals(e.Property, ProbeNode.ValueProperty))
            {
                secondNotified = true;
                throw secondError;
            }
        };
        third.PropertyChanged += (_, e) =>
            thirdNotified |= ReferenceEquals(e.Property, ProbeNode.ValueProperty);

        scene.SetStyleSheets(TargetStyleSheets);
        var error = Assert.Throws<InvalidOperationException>(root.UpdateStyles);

        Assert.Same(firstError, error);
        Assert.False(secondNotified);
        Assert.False(thirdNotified);
        Assert.Equal(2, first.Value);
        Assert.Equal(0, second.Value);
        Assert.Equal(0, third.Value);
    }

    [Fact]
    public void StyleNotificationPropagatesCallbackAggregateWithoutUnwrapping()
    {
        var node = new ProbeNode();
        var scene = new Window(node);
        var expected = new AggregateException(new InvalidOperationException("callback failed"));
        node.PropertyChanged += (_, args) =>
        {
            if (ReferenceEquals(args.Property, ProbeNode.ValueProperty))
                throw expected;
        };

        scene.SetStyleSheets(TargetStyleSheets);
        var actual = Assert.Throws<AggregateException>(node.UpdateStyles);

        Assert.Same(expected, actual);
        Assert.Equal(2, node.Value);
    }

    [Fact]
    [UIThreadTest]
    public void StyleSheetApplicationRejectsReplacementButAllowsStyleInput()
    {
        var first = new ProbeNode();
        var second = new ProbeNode();
        var root = new Panel();
        root.Children.Add(first);
        root.Children.Add(second);
        var scene = new Window(root);

        Exception? sheetError = null;
        Exception? styleError = null;
        first.PropertyChanged += (_, e) =>
        {
            if (ReferenceEquals(e.Property, ProbeNode.ValueProperty))
            {
                sheetError = Record.Exception(() => scene.SetStyleSheets(TargetStyleSheets));
                styleError = Record.Exception(() => second.StyleId = "x");
            }
        };

        scene.SetStyleSheets(TargetStyleSheets);
        scene.Show();
        try
        {
            scene.PrepareFrame(new Size(100, 100));

            Assert.IsType<InvalidOperationException>(sheetError);
            Assert.Null(styleError);
        }
        finally
        {
            scene.Close();
        }
    }

    [Fact]
    [UIThreadTest]
    public void StyleSheetsCannotChangeDuringLayout()
    {
        Window scene = null!;
        Exception? error = null;
        var root = new LayoutNode
        {
            MeasureAction = () => error = Record.Exception(() => scene.SetStyleSheets(SourceStyleSheets))
        };
        scene = new Window(root);
        scene.Show();

        scene.PrepareFrame(new Size(20, 20));

        Assert.IsType<InvalidOperationException>(error);
        Assert.Same(StyleResolver.Default, scene.StyleResolver);
        scene.Close();
    }

    [Fact]
    [UIThreadTest]
    public void StyleSheetsCannotChangeDuringDrawing()
    {
        Window scene = null!;
        Exception? error = null;
        var root = new WindowLayoutProbe
        {
            DrawAction = _ => error = Record.Exception(() => scene.SetStyleSheets(SourceStyleSheets))
        };
        scene = new Window(root);
        scene.Show();
        scene.PrepareFrame(new Size(20, 20));

        _ = scene.CreateDrawCommandList();

        Assert.IsType<InvalidOperationException>(error);
        Assert.Same(StyleResolver.Default, scene.StyleResolver);
        scene.Close();
    }

    [Fact]
    [UIThreadTest]
    public void ClosedWindowStyleChangesApplyWhenFrameUpdatesResume()
    {
        var node = new ProbeNode();
        var scene = new Window(node);
        scene.Show();
        scene.Close();

        scene.SetStyleSheets(TargetStyleSheets);
        Assert.Same(scene, node.Window);
        Assert.Equal(0, node.Value);

        scene.Show();
        try
        {
            scene.PrepareFrame(new Size(100, 100));
            Assert.Equal(2, node.Value);
        }
        finally
        {
            scene.Close();
        }
    }

    [Fact]
    public void StyleComparisonFailureKeepsNewResolverAndCommittedProperty()
    {
        var node = new ThrowingStyleNode();
        var scene = new Window(node);
        var sheets = new[]
        {
            new StyleSheet([
                new StyleRule(
                    StyleSelector.For<ThrowingStyleNode>(),
                    [StyleSetter.Create(ThrowingStyleNode.ValueProperty, new GuardedValue(0.5))])
            ])
        };
        GuardedValue.FailNextComparison = true;
        try
        {
            scene.SetStyleSheets(sheets);
            Assert.Throws<InvalidOperationException>(node.UpdateStyles);
        }
        finally
        {
            GuardedValue.FailNextComparison = false;
        }

        Assert.NotSame(StyleResolver.Default, scene.StyleResolver);
        Assert.Equal(1, node.Opacity);
        Assert.Equal(0.5, node.GetValue(ThrowingStyleNode.ValueProperty).Number);
        Assert.Single(node.GetStyleValueSources(ThrowingStyleNode.ValueProperty));
    }

    [Fact]
    public void StyleSheetChangeDoesNotNotifyLocallyMaskedProperty()
    {
        var node = new ProbeNode();
        var scene = new Window(node);
        scene.SetStyleSheets(SourceStyleSheets);
        node.UpdateStyles();
        node.Value = 5;
        Assert.Equal(5, node.Value);

        var notifications = 0;
        node.PropertyChanged += (_, e) =>
            notifications += ReferenceEquals(e.Property, ProbeNode.ValueProperty) ? 1 : 0;

        scene.SetStyleSheets(TargetStyleSheets);
        node.UpdateStyles();

        Assert.Equal(5, node.Value);
        Assert.Equal(0, notifications);
    }

    [Fact]
    public void CrossWindowMigrationReadsTargetStyleSheets()
    {
        var node = new ProbeNode();
        var source = new Window(node);
        source.SetStyleSheets(SourceStyleSheets);
        node.UpdateStyles();
        var target = new Window();
        target.SetStyleSheets(TargetStyleSheets);

        Assert.Equal(1, node.Value);
        Assert.Same(source, node.Window);

        target.Content = node;
        node.UpdateStyles();

        Assert.Same(target, node.Window);
        Assert.Equal(2, node.Value);
    }

    [Fact]
    public void ParentCrossWindowMigrationReadsTargetStyleSheets()
    {
        var node = new ProbeNode();
        var sourceRoot = new Panel();
        sourceRoot.Children.Add(node);
        var source = new Window(sourceRoot);
        source.SetStyleSheets(SourceStyleSheets);
        var targetRoot = new Panel();
        var target = new Window(targetRoot);
        target.SetStyleSheets(TargetStyleSheets);

        targetRoot.Children.Add(node);
        targetRoot.UpdateStyles();

        Assert.Same(source, sourceRoot.Window);
        Assert.Same(target, node.Window);
        Assert.Equal(2, node.Value);
    }

    [Fact]
    [UIThreadTest]
    public void FailedCrossWindowStyleApplicationOccursAfterTransferAndInputCleanup()
    {
        var node = new FailOnceStyleNode { Focusable = true };
        var sourceSheets = new[]
        {
            new StyleSheet([
                new StyleRule(
                    StyleSelector.For<FailOnceStyleNode>(),
                    [StyleSetter.Create(FailOnceStyleNode.ValueProperty, new GuardedValue(1))])
            ])
        };
        var targetSheets = new[]
        {
            new StyleSheet([
                new StyleRule(
                    StyleSelector.For<FailOnceStyleNode>(),
                    [StyleSetter.Create(FailOnceStyleNode.ValueProperty, new GuardedValue(2))]),
                new StyleRule(
                    StyleSelector.For<FailOnceStyleNode>([StyleSelectorCondition.Pseudo(PseudoClass.Disabled)]),
                    [StyleSetter.Create(UIElement.OpacityProperty, 0.5)])
            ])
        };
        var source = new Window(node);
        source.SetStyleSheets(sourceSheets);
        var target = new Window();
        target.SetStyleSheets(targetSheets);
        target.Show();
        source.Show();
        source.PrepareFrame(new Size(20, 20));
        Assert.True(node.Focus());
        Assert.Equal(1d, node.Value);
        GuardedValue.FailNextComparison = true;
        try
        {
            target.Content = node;
            Assert.Throws<InvalidOperationException>(node.UpdateStyles);
        }
        finally
        {
            GuardedValue.FailNextComparison = false;
        }

        Assert.Null(source.Content);
        Assert.Same(target, node.Window);
        Assert.False(node.IsFocused);
        Assert.Null(source.FocusedElement);
        Assert.Equal(2d, node.Value);
    }

    private sealed class ProbeNode : UIElement
    {
        public static readonly Property<int> ValueProperty =
            Property.Register<ProbeNode, int>(nameof(Value));

        public int Value
        {
            get => GetValue(ValueProperty);
            set => SetValue(ValueProperty, value);
        }
    }

    private static StyleSheet[] SourceStyleSheets =>
    [
        new StyleSheet([
            new StyleRule(
                StyleSelector.For<ProbeNode>(),
                [StyleSetter.Create(ProbeNode.ValueProperty, 1)])
        ])
    ];

    private static StyleSheet[] TargetStyleSheets =>
    [
        new StyleSheet([
            new StyleRule(
                StyleSelector.For<ProbeNode>(),
                [StyleSetter.Create(ProbeNode.ValueProperty, 2)])
        ])
    ];

    private sealed class LayoutNode : UIElement
    {
        internal Action? MeasureAction { get; set; }
        internal Size LastMeasureConstraint { get; private set; }
        internal Size LastArrangeSize { get; private set; }
        internal int MeasureCalls { get; private set; }
        internal int ArrangeCalls { get; private set; }

        protected override Size MeasureCore(Size availableSize)
        {
            MeasureCalls++;
            MeasureAction?.Invoke();
            LastMeasureConstraint = availableSize;
            return availableSize;
        }

        protected override void ArrangeCore(Size finalSize)
        {
            LastArrangeSize = finalSize;
            ArrangeCalls++;
        }
    }

    private sealed class ThrowingStyleNode : UIElement
    {
        internal static readonly Property<GuardedValue> ValueProperty =
            Property.Register<ThrowingStyleNode, GuardedValue>("Value", new GuardedValue(0),
                comparer: EqualityComparer<GuardedValue>.Default);
    }

    private sealed class FailOnceStyleNode : UIElement
    {
        internal static readonly Property<GuardedValue> ValueProperty =
            Property.Register<FailOnceStyleNode, GuardedValue>("Value", new GuardedValue(0),
                comparer: EqualityComparer<GuardedValue>.Default);

        internal double Value => GetValue(ValueProperty).Number;
    }

    private sealed class GuardedValue(double number) : IEquatable<GuardedValue>
    {
        internal static bool FailNextComparison;

        internal double Number => number;

        public bool Equals(GuardedValue? other)
        {
            if (FailNextComparison)
            {
                FailNextComparison = false;
                throw new InvalidOperationException("guarded value comparison failed");
            }

            return other is not null && number.Equals(other.Number);
        }

        public override bool Equals(object? obj) => obj is GuardedValue other && Equals(other);

        public override int GetHashCode() => number.GetHashCode();
    }
}
