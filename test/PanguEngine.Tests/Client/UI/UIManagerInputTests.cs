using PanguEngine.Client.UI;
using PanguEngine.Input;
using PanguEngine.Tests.UI;
using PanguEngine.UI;
using PanguEngine.UI.Controls;
using PanguEngine.UI.Input;

namespace PanguEngine.Tests.Client.UI;

[Collection(UIToolkitCollection.Name)]
[UIThreadTest]
public sealed class UIManagerInputTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void KeyRouteContinuesAfterImmediateClose(bool keyUp)
    {
        var (manager, scene, root, leaf) = OpenScene(focusable: true);
        var events = new List<string>();

        void RequestClose(object? sender, KeyEventArgs args)
        {
            events.Add("leaf");
            manager.Close();
        }

        leaf.KeyDown += RequestClose;
        leaf.KeyUp += RequestClose;
        root.KeyDown += (_, _) => events.Add("root");
        root.KeyUp += (_, _) => events.Add("root");
        manager.CurrentMenuChanged += (_, _) => events.Add("closed");
        Assert.True(leaf.Focus());

        if (keyUp)
            manager.Windows.ProcessKeyUp(Key.A, KeyModifiers.None, false);
        else
            manager.Windows.ProcessKeyDown(Key.A, KeyModifiers.None, false);

        Assert.Equal(["leaf", "closed", "root"], events);
        Assert.False(scene.IsOpen);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ClosingDuringWheelRoutingPreservesHandledAndRejectsFurtherWindowInput(bool handled)
    {
        var (manager, scene, root, leaf) = OpenScene();
        var events = new List<string>();
        leaf.PointerWheel += (_, args) =>
        {
            events.Add("leaf");
            manager.Close();
            Assert.Throws<InvalidOperationException>(() => scene.ProcessPointerMoved(Point.Zero));
            args.Handled = handled;
        };
        root.PointerWheel += (_, _) => events.Add("root");
        manager.CurrentMenuChanged += (_, _) => events.Add("closed");

        var result = scene.ProcessPointerWheel(new Point(5, 5), 0, 1);

        Assert.Equal(handled, result);
        string[] expected = handled ? ["leaf", "closed"] : ["leaf", "closed", "root"];
        Assert.Equal(expected, events);
        Assert.False(scene.IsOpen);
    }

    [Fact]
    public void CloseCancelsAfterStateLossBeforeClosedAndRejectsReentrantInput()
    {
        var manager = new UIManager();
        var leaf = new TestControl { Focusable = true, Width = 20, Height = 20 };
        var root = new Canvas { Children = { leaf } };
        var events = new List<string>();
        var scene = new RecordingMenu(root)
        {
            Closing = () =>
            {
                Assert.True(leaf.IsPressed);
                events.Add("closing");
            },
            Closed = () => events.Add("closed")
        };
        leaf.LostFocus += (_, _) => events.Add("lost");
        leaf.PointerExited += (_, _) => events.Add("exit");
        root.PointerExited += (_, _) => events.Add("root-exit");
        leaf.PointerCanceled += (_, args) =>
        {
            Assert.Null(scene.FocusedElement);
            Assert.False(leaf.IsFocused);
            Assert.False(leaf.IsHovered);
            Assert.False(leaf.IsPressed);
            Assert.Same(leaf, args.Source);
            Assert.Equal(new Point(5, 5), args.WindowPosition);
            Assert.Throws<InvalidOperationException>(() =>
                scene.ProcessPointerPressed(Point.Zero, MouseButton.Left, KeyModifiers.None));
            Assert.Throws<InvalidOperationException>(scene.Close);
            manager.Close();
            events.Add("cancel");
        };
        root.PointerCanceled += (_, _) => events.Add("root-cancel");
        leaf.PointerReleased += (_, _) => events.Add("release");
        leaf.PointerClicked += (_, _) => events.Add("click");
        manager.Open(scene);
        manager.UpdateFrame(new Size(100, 100), 0);
        manager.Windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        manager.Close();
        scene.Close();

        Assert.Equal(["closing", "lost", "exit", "root-exit", "cancel", "root-cancel", "closed"], events);
        Assert.False(scene.IsOpen);
        scene.Show();
        scene.PrepareFrame(new Size(100, 100));
        scene.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        Assert.DoesNotContain("release", events);
        Assert.DoesNotContain("click", events);
        scene.Closing = null;
        scene.Close();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ManagerReplacementAndDestructionCancelPendingPress(bool destroy)
    {
        var (manager, scene, _, leaf) = OpenScene();
        var events = new List<string>();
        leaf.PointerCanceled += (_, _) => events.Add("cancel");
        manager.CurrentMenuChanged += (_, _) => events.Add("changed");
        manager.Windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        if (destroy)
            manager.Destroy();
        else
            manager.Open(new GameMenu());

        Assert.False(scene.IsOpen);
        Assert.Equal(["cancel", "changed"], events);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PressRouteContinuesAfterImmediateCloseAndCancellation(bool directClose)
    {
        var manager = new UIManager();
        var leaf = new TestNode { Width = 20, Height = 20 };
        var root = new Canvas { Children = { leaf } };
        var events = new List<string>();
        var scene = new RecordingMenu(root)
        {
            Closing = () => events.Add("closing"),
            Closed = () => events.Add("closed")
        };
        leaf.PointerPressed += (_, _) =>
        {
            events.Add("leaf-press");
            if (directClose)
            {
                scene.Close();
                scene.Close();
            }
            else
                manager.Close();

            Assert.False(scene.IsOpen);
            Assert.Equal(["leaf-press", "closing", "leaf-cancel", "root-cancel", "closed"], events);
        };
        root.PointerPressed += (_, _) => events.Add("root-press");
        leaf.PointerCanceled += (_, _) => events.Add("leaf-cancel");
        root.PointerCanceled += (_, _) => events.Add("root-cancel");
        manager.Open(scene);
        manager.UpdateFrame(new Size(100, 100), 0);

        manager.Windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        Assert.Equal(["leaf-press", "closing", "leaf-cancel", "root-cancel", "closed", "root-press"], events);
        Assert.False(scene.IsOpen);
    }

    [Fact]
    public void DestructionDuringInputCompletesBeforeRouteContinues()
    {
        var (manager, scene, root, leaf) = OpenScene();
        var events = new List<string>();
        leaf.PointerPressed += (_, _) =>
        {
            events.Add("leaf");
            manager.Destroy();
            Assert.False(scene.IsOpen);
        };
        root.PointerPressed += (_, _) => events.Add("root");
        leaf.PointerCanceled += (_, _) => events.Add("cancel");
        manager.CurrentMenuChanged += (_, _) => events.Add("destroyed");

        manager.Windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        Assert.Equal(["leaf", "cancel", "destroyed", "root"], events);
        Assert.Throws<ObjectDisposedException>(manager.Close);
    }

    [Fact]
    public void InputFailureDoesNotUndoCompletedDestruction()
    {
        var (manager, scene, _, leaf) = OpenScene();
        var expected = new InvalidOperationException("input failed");
        EventHandler<PointerEventArgs> handler = (_, _) =>
        {
            manager.Destroy();
            throw expected;
        };
        leaf.PointerMoved += handler;

        Assert.Same(expected, Assert.Throws<InvalidOperationException>(() =>
            manager.Windows.ProcessPointerMoved(new Point(5, 5))));

        Assert.False(scene.IsOpen);
        Assert.Throws<ObjectDisposedException>(manager.Close);
    }

    [Fact]
    public void ClosingCallbackSceneChangeCompletesBeforeNextInputHandlerRequest()
    {
        var manager = new UIManager();
        var leaf = new TestNode { Width = 20, Height = 20 };
        var root = new Canvas { Children = { leaf } };
        var events = new List<string>();
        var firstReplacement = new RecordingMenu { Opened = () => events.Add("first") };
        var secondReplacement = new RecordingMenu { Opened = () => events.Add("second") };
        var scene = new RecordingMenu(root) { Closing = () => manager.Open(secondReplacement) };
        leaf.PointerMoved += (_, _) =>
        {
            manager.Close();
            manager.Open(firstReplacement);
        };
        root.PointerMoved += (_, _) => events.Add("root");
        manager.Open(scene);
        manager.UpdateFrame(new Size(100, 100), 0);

        manager.Windows.ProcessPointerMoved(new Point(5, 5));

        Assert.Equal(["second", "first", "root"], events);
        Assert.Same(firstReplacement, manager.CurrentMenu);
    }

    [Fact]
    public void ReleaseRouteContinuesAfterCloseWithoutClickOrCancellation()
    {
        var (manager, scene, root, leaf) = OpenScene();
        var events = new List<string>();
        leaf.PointerReleased += (_, _) =>
        {
            events.Add("leaf-release");
            manager.Close();
        };
        root.PointerReleased += (_, _) => events.Add("root-release");
        leaf.PointerClicked += (_, _) => events.Add("leaf-click");
        root.PointerClicked += (_, _) => events.Add("root-click");
        leaf.PointerCanceled += (_, _) => events.Add("cancel");
        manager.CurrentMenuChanged += (_, _) => events.Add("closed");
        manager.Windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        manager.Windows.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        Assert.Equal(["leaf-release", "closed", "root-release"], events);
        Assert.False(scene.IsOpen);
    }

    [Fact]
    public void InputFailureDoesNotUndoCompletedCloseAndReplacement()
    {
        var (manager, scene, _, leaf) = OpenScene();
        var replacement = new GameMenu();
        var expected = new InvalidOperationException("input failed");
        EventHandler<PointerEventArgs> handler = (_, _) =>
        {
            manager.Close();
            manager.Open(replacement);
            throw expected;
        };
        leaf.PointerMoved += handler;

        Assert.Same(expected, Assert.Throws<InvalidOperationException>(() =>
            manager.Windows.ProcessPointerMoved(new Point(5, 5))));

        Assert.Same(replacement, manager.CurrentMenu);
        Assert.False(scene.IsOpen);
        Assert.True(replacement.IsOpen);
        manager.Close();
        Assert.False(replacement.IsOpen);
    }

    [Fact]
    public void CloseFailureInterruptsInputBeforeLaterRequestsAndBubbling()
    {
        var manager = new UIManager();
        var leaf = new TestNode { Width = 20, Height = 20 };
        var root = new Canvas { Children = { leaf } };
        var expected = new InvalidOperationException("close failed");
        var events = new List<string>();
        var scene = new RecordingMenu(root) { Closing = () => throw expected };
        var replacement = new GameMenu();
        leaf.PointerMoved += (_, _) =>
        {
            manager.Close();
            manager.Open(replacement);
        };
        root.PointerMoved += (_, _) => events.Add("root");
        manager.Open(scene);
        manager.UpdateFrame(new Size(100, 100), 0);

        Assert.Same(expected, Assert.Throws<InvalidOperationException>(() =>
            manager.Windows.ProcessPointerMoved(new Point(5, 5))));

        Assert.Empty(events);
        Assert.Null(manager.CurrentMenu);
        Assert.False(replacement.IsOpen);
        manager.Open(new GameMenu());
        Assert.False(replacement.IsOpen);
    }

    [Fact]
    public void CloseCancellationFailurePropagatesAndStopsLaterCallbacksAfterClearingButtons()
    {
        var manager = new UIManager();
        var leaf = new TestControl { Width = 20, Height = 20 };
        var root = new Canvas { Children = { leaf } };
        var events = new List<string>();
        var scene = new RecordingMenu(root) { Closed = () => events.Add("closed") };
        var expected = new InvalidOperationException("cancel failed");
        leaf.PointerCanceled += (_, args) =>
        {
            Assert.False(leaf.IsPressed);
            events.Add($"cancel-{args.Button}");
            throw expected;
        };
        root.PointerCanceled += (_, _) => events.Add("root");
        manager.CurrentMenuChanged += (_, _) => events.Add("changed");
        manager.Open(scene);
        manager.UpdateFrame(new Size(100, 100), 0);
        manager.Windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        manager.Windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Right, KeyModifiers.None);
        events.Clear();

        var actual = Assert.Throws<InvalidOperationException>(manager.Close);

        Assert.Same(expected, actual);
        Assert.Equal(["cancel-Left"], events);
        Assert.False(scene.IsOpen);
        Assert.Null(manager.CurrentMenu);
        scene.Close();
        Assert.Equal(["cancel-Left", "closed"], events);
    }

    [Fact]
    public void TextInputRouteContinuesAfterReplacingScene()
    {
        var (manager, _, root, leaf) = OpenScene(focusable: true);
        var replacementRoot = new TestNode();
        var replacement = new GameMenu(replacementRoot);
        var events = new List<string>();
        leaf.TextInput += (_, _) =>
        {
            events.Add("old-leaf");
            manager.Open(replacement);
            Assert.Same(replacement, manager.CurrentMenu);
        };
        root.TextInput += (_, _) => events.Add("old-root");
        replacementRoot.TextInput += (_, _) => events.Add("new-root");
        Assert.True(leaf.Focus());

        manager.Windows.ProcessTextInput("replace");

        Assert.Equal(["old-leaf", "old-root"], events);
        Assert.Same(replacement, manager.CurrentMenu);
    }

    [Fact]
    public void BubbleSnapshotContinuesAfterReplacementAndNeverEntersReplacementScene()
    {
        var (manager, _, root, leaf) = OpenScene();
        var replacementRoot = new Canvas();
        var replacement = new GameMenu(replacementRoot);
        var events = new List<string>();
        leaf.PointerMoved += (_, _) =>
        {
            events.Add("old-leaf");
            manager.Open(replacement);
            Assert.Same(replacement, manager.CurrentMenu);
        };
        root.PointerMoved += (_, _) => events.Add("old-root");
        replacementRoot.PointerMoved += (_, _) => events.Add("new-root");

        manager.Windows.ProcessPointerMoved(new Point(5, 5));

        Assert.Equal(["old-leaf", "old-root"], events);
        Assert.Same(replacement, manager.CurrentMenu);
    }

    [Fact]
    public void OpenedFailurePreservesInputStateAndSceneOwnership()
    {
        var manager = new UIManager();
        var root = new TestNode { Focusable = true };
        var expected = new InvalidOperationException("opened");
        var scene = new RecordingMenu(root)
        {
            Opened = () =>
            {
                root.Measure(new Size(20, 20));
                root.Arrange(new Rect(0, 0, 20, 20));
                Assert.True(root.Focus());
                throw expected;
            }
        };

        var actual = Assert.Throws<InvalidOperationException>(() => manager.Open(scene));

        Assert.Same(expected, actual);
        Assert.Null(manager.CurrentMenu);
        Assert.Same(scene, root.Window);
        Assert.Same(root, scene.FocusedElement);
        Assert.True(root.IsFocused);
        Assert.True(scene.IsOpen);
        Assert.Throws<InvalidOperationException>(() => manager.Open(scene));
        Assert.Null(manager.CurrentMenu);
        var next = new GameMenu(new Panel());
        manager.Open(next);
        Assert.Same(next, manager.Windows.FocusedWindow);
        scene.Close();
        Assert.Null(scene.Surface);
        Assert.Same(next, manager.CurrentMenu);
        manager.Destroy();
    }

    [Fact]
    public void ReplacementCleanupFailureLeavesCandidateUnopened()
    {
        var manager = new UIManager();
        var oldRoot = new TestNode { Focusable = true };
        var oldScene = new GameMenu(oldRoot);
        var expected = new InvalidOperationException("lost");
        oldRoot.LostFocus += (_, _) => throw expected;
        manager.Open(oldScene);
        oldRoot.Measure(new Size(20, 20));
        oldRoot.Arrange(new Rect(0, 0, 20, 20));
        Assert.True(oldRoot.Focus());
        var candidate = new GameMenu(new TestNode());

        var actual = Assert.Throws<InvalidOperationException>(() => manager.Open(candidate));

        Assert.Same(expected, actual);
        Assert.Null(manager.CurrentMenu);
        Assert.False(candidate.IsOpen);
        manager.Open(candidate);
        Assert.Same(candidate, manager.CurrentMenu);
        manager.Destroy();
    }

    [Fact]
    public void DestroyStopsBeforeHudAfterInputCleanupFailure()
    {
        var manager = new UIManager();
        var root = new TestNode { Focusable = true };
        var scene = new GameMenu(root);
        var expected = new InvalidOperationException("lost");
        root.LostFocus += (_, _) => throw expected;
        manager.Open(scene);
        root.Measure(new Size(20, 20));
        root.Arrange(new Rect(0, 0, 20, 20));
        Assert.True(root.Focus());

        var actual = Assert.Throws<InvalidOperationException>(manager.Destroy);

        Assert.Same(expected, actual);
        Assert.Null(manager.CurrentMenu);
        Assert.Same(scene, root.Window);
        Assert.True(manager.Hud.Window.IsOpen);
    }

    [Fact]
    public void CloseStopsAfterCommittedCleanupFailureWithoutReleasingScene()
    {
        var manager = new UIManager();
        var leaf = new TestNode { Focusable = true, Width = 20, Height = 20 };
        var root = new Canvas { Children = { leaf } };
        var closedCalls = 0;
        var scene = new RecordingMenu(root)
        {
            Closed = () => closedCalls++
        };
        var expected = new InvalidOperationException("lost");
        leaf.LostFocus += (_, _) => throw expected;
        manager.Open(scene);
        manager.UpdateFrame(new Size(100, 100), 0);
        Assert.True(leaf.Focus());

        var actual = Assert.Throws<InvalidOperationException>(manager.Close);

        Assert.Same(expected, actual);
        Assert.Equal(0, closedCalls);
        Assert.Null(manager.CurrentMenu);
        Assert.Same(scene, root.Window);
        Assert.Null(scene.FocusedElement);
        Assert.False(scene.IsOpen);
        Assert.Throws<InvalidOperationException>(() => manager.Open(scene));
        Assert.Null(manager.CurrentMenu);
        manager.Destroy();
    }

    [Fact]
    public void InputDuringCommittedCloseCleanupUsesHostAndSceneTransitionPolicies()
    {
        var (manager, scene, root, leaf) = OpenScene(focusable: true);
        Exception? managerError = null;
        Exception? sceneError = null;
        var routedMoves = 0;
        root.PointerMoved += (_, _) => routedMoves++;
        leaf.LostFocus += (_, _) =>
        {
            managerError = Record.Exception(() => manager.Windows.ProcessPointerMoved(Point.Zero));
            sceneError = Record.Exception(() => scene.ProcessPointerMoved(Point.Zero));
        };
        Assert.True(leaf.Focus());

        manager.Close();

        Assert.Null(managerError);
        Assert.IsType<InvalidOperationException>(sceneError);
        Assert.Equal(0, routedMoves);
        Assert.Null(manager.CurrentMenu);
        Assert.Same(scene, root.Window);
    }

    private static (UIManager Manager, GameMenu Menu, Canvas Root, TestNode Leaf) OpenScene(bool focusable = false)
    {
        var manager = new UIManager();
        var leaf = new TestNode { Focusable = focusable, Width = 20, Height = 20 };
        var root = new Canvas { Children = { leaf } };
        var scene = new GameMenu(root);
        manager.Open(scene);
        manager.UpdateFrame(new Size(100, 100), 0);
        return (manager, scene, root, leaf);
    }

    private sealed class TestNode : UIElement
    {
    }

    private sealed class TestControl : Control
    {
    }
}
