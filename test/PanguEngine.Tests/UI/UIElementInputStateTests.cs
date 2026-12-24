using PanguEngine.Input;
using PanguEngine.UI;
using PanguEngine.UI.Controls;
using static PanguEngine.Tests.UI.TestThread;

namespace PanguEngine.Tests.UI;

[Collection(UIToolkitCollection.Name)]
[UIThreadTest]
public sealed class UIElementInputStateTests
{
    [Fact]
    public void DisabledNodePrunesItsSubtreeFromHitTesting()
    {
        var root = new Canvas();
        var background = Place(root, new TestNode(), 0, 0, 100, 100);
        var container = Place(root, new Canvas(), 0, 0, 40, 40);
        var child = Place(container, new TestNode(), 0, 0, 40, 40);
        var scene = new Window(root);
        scene.Show();
        scene.PrepareFrame(new Size(100, 100));

        Assert.Same(child, scene.HitTest(new Point(5, 5)));

        container.IsEnabled = false;

        Assert.Same(background, scene.HitTest(new Point(5, 5)));
        scene.Close();
    }

    [Fact]
    public void DisabledNodePreventsDescendantProgrammaticFocus()
    {
        var root = new Canvas();
        var container = Place(root, new Canvas(), 0, 0, 40, 40);
        var child = Place(container, new TestNode { Focusable = true }, 0, 0, 40, 40);
        var scene = new Window(root);
        scene.Show();
        scene.PrepareFrame(new Size(100, 100));

        container.IsEnabled = false;
        Assert.False(child.Focus());
        Assert.Null(scene.FocusedElement);

        container.IsEnabled = true;
        scene.PrepareFrame(new Size(100, 100));

        Assert.True(child.Focus());
        Assert.Same(child, scene.FocusedElement);
        scene.Close();
    }

    [Fact]
    public void HoverProjectsAcrossNestedNodesWithoutSiblingChurn()
    {
        var root = new Canvas();
        var outer = Place(root, new Canvas(), 0, 0, 100, 100);
        var inner = Place(outer, new Canvas(), 0, 0, 100, 100);
        var content = Place(inner, new Canvas(), 0, 0, 100, 100);
        var first = Place(content, new TestNode(), 0, 0, 20, 20);
        _ = Place(content, new TestNode(), 30, 0, 20, 20);
        var scene = new Window(root);
        var outerChanges = new List<bool>();
        var innerChanges = new List<bool>();
        var childChanges = new List<bool>();
        using var outerSubscription = outer.Subscribe(
            UIElement.IsHoveredProperty,
            (_, args) => outerChanges.Add(args.NewValue));
        using var innerSubscription = inner.Subscribe(
            UIElement.IsHoveredProperty,
            (_, args) => innerChanges.Add(args.NewValue));
        using var childSubscription = first.Subscribe(
            UIElement.IsHoveredProperty,
            (_, args) => childChanges.Add(args.NewValue));
        var outerMoveCalls = 0;
        first.PointerEntered += (_, _) =>
        {
            Assert.True(outer.IsHovered);
            Assert.True(inner.IsHovered);
        };
        first.PointerMoved += (_, args) => args.Handled = true;
        outer.PointerMoved += (_, _) => outerMoveCalls++;
        scene.Show();
        scene.PrepareFrame(new Size(100, 100));

        scene.ProcessPointerMoved(new Point(5, 5));

        Assert.True(outer.IsHovered);
        Assert.True(inner.IsHovered);
        Assert.True(first.IsHovered);
        Assert.Equal(0, outerMoveCalls);
        Assert.Equal([true], outerChanges);
        Assert.Equal([true], innerChanges);
        Assert.Equal([true], childChanges);

        scene.ProcessPointerMoved(new Point(35, 5));

        Assert.True(outer.IsHovered);
        Assert.True(inner.IsHovered);
        Assert.False(first.IsHovered);
        Assert.Equal([true], outerChanges);
        Assert.Equal([true], innerChanges);
        Assert.Equal([true, false], childChanges);

        scene.ProcessPointerMoved(new Point(150, 150));

        Assert.False(outer.IsHovered);
        Assert.False(inner.IsHovered);
        Assert.Equal([true, false], outerChanges);
        Assert.Equal([true, false], innerChanges);
        scene.Close();
    }

    [Fact]
    public void FocusProjectsOnlyToTheFocusedNodeBeforeFocusEvents()
    {
        var root = new Canvas();
        var container = Place(root, new Canvas { Focusable = true }, 0, 0, 40, 40);
        var child = Place(container, new TestNode { Focusable = true }, 0, 0, 40, 40);
        var scene = new Window(root);
        var states = new List<bool>();
        using var subscription = container.Subscribe(
            UIElement.IsFocusedProperty,
            (_, args) => states.Add(args.NewValue));
        var childStates = new List<bool>();
        using var childSubscription = child.Subscribe(
            UIElement.IsFocusedProperty,
            (_, args) => childStates.Add(args.NewValue));
        var events = new List<string>();
        container.GotFocus += (_, _) => events.Add($"got:{container.IsFocused}");
        container.LostFocus += (_, _) => events.Add($"lost:{container.IsFocused}");
        child.GotFocus += (_, _) => events.Add($"child-got:{child.IsFocused}:{container.IsFocused}");
        child.KeyDown += (_, args) => args.Handled = true;
        scene.Show();
        scene.PrepareFrame(new Size(100, 100));

        Assert.True(container.Focus());
        Assert.True(container.Focus());
        Assert.True(container.IsFocused);

        Assert.True(child.Focus());

        Assert.False(container.IsFocused);
        Assert.True(child.IsFocused);
        Assert.Same(child, scene.FocusedElement);
        scene.ProcessKeyDown(Key.A, KeyModifiers.None, false);
        Assert.False(container.IsFocused);
        scene.ClearFocus();
        Assert.False(child.IsFocused);
        Assert.Equal([true, false], states);
        Assert.Equal([true, false], childStates);
        Assert.Equal(["got:True", "lost:False", "child-got:True:False"], events);
        scene.Close();
    }

    [Fact]
    public void TreeRemovalClearsNodeStatesBeforeLossEvents()
    {
        var root = new Canvas();
        var container = Place(root, new Canvas { Focusable = true }, 0, 0, 40, 40);
        var child = Place(container, new TestNode { Focusable = true }, 0, 0, 40, 40);
        var scene = new Window(root);
        var events = new List<string>();
        child.LostFocus += (_, _) =>
            events.Add($"lost:{child.IsFocused}:{container.IsHovered}");
        container.PointerExited += (_, _) =>
            events.Add($"exit:{child.IsFocused}:{container.IsHovered}");
        scene.Show();
        scene.PrepareFrame(new Size(100, 100));
        scene.ProcessPointerMoved(new Point(5, 5));
        Assert.True(child.Focus());
        Assert.True(container.IsHovered);
        Assert.True(child.IsFocused);

        Assert.True(root.Children.Remove(container));

        Assert.False(container.IsHovered);
        Assert.False(child.IsFocused);
        Assert.Null(scene.FocusedElement);
        Assert.Equal(["lost:False:False", "exit:False:False"], events);
        scene.Close();
    }

    [Fact]
    public void IndexerReplacementUsesDeepestExitedNodeAsExitSource()
    {
        var root = new Canvas();
        var branch = Place(root, new Canvas(), 0, 0, 40, 40);
        var leaf = Place(branch, new TestNode(), 0, 0, 20, 20);
        var scene = new Window(root);
        var exits = new List<(UIElement Node, UIElement Source)>();
        leaf.PointerExited += (_, args) => exits.Add((leaf, args.Source));
        branch.PointerExited += (_, args) => exits.Add((branch, args.Source));
        scene.Show();
        scene.PrepareFrame(new Size(100, 100));
        scene.ProcessPointerMoved(new Point(5, 5));
        Assert.True(branch.IsHovered);
        Assert.True(leaf.IsHovered);

        root.Children[0] = leaf;

        Assert.Same(leaf, root.Children[0]);
        Assert.Null(branch.Window);
        Assert.Same(scene, leaf.Window);
        Assert.False(branch.IsHovered);
        Assert.False(leaf.IsHovered);
        Assert.Equal([(leaf, leaf), (branch, branch)], exits);
        scene.Close();
    }

    [Fact]
    public void DisablingOrdinaryNodeSynchronouslyClearsDescendantInputState()
    {
        var root = new Canvas();
        var background = Place(root, new TestNode(), 0, 0, 100, 100);
        var container = Place(root, new Canvas(), 0, 0, 40, 40);
        var child = Place(container, new TestControl { Focusable = true }, 0, 0, 40, 40);
        var scene = new Window(root);
        var enabledNotifications = 0;
        using var subscription = container.Subscribe(
            UIElement.IsEnabledProperty,
            (_, args) =>
            {
                if (args.NewValue)
                    return;

                enabledNotifications++;
                Assert.False(container.IsHovered);
                Assert.False(child.IsHovered);
                Assert.False(child.IsPressed);
                Assert.False(child.IsFocused);
                Assert.Null(scene.FocusedElement);
            });
        scene.Show();
        scene.PrepareFrame(new Size(100, 100));
        scene.ProcessPointerMoved(new Point(5, 5));
        Assert.True(child.Focus());
        scene.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        Assert.True(container.IsHovered);
        Assert.True(child.IsHovered);
        Assert.True(child.IsPressed);
        Assert.True(child.IsFocused);

        container.IsEnabled = false;

        Assert.Equal(1, enabledNotifications);
        Assert.False(container.IsHovered);
        Assert.False(child.IsHovered);
        Assert.False(child.IsPressed);
        Assert.False(child.IsFocused);
        Assert.Null(scene.FocusedElement);
        Assert.Same(background, scene.HitTest(new Point(5, 5)));

        container.IsEnabled = true;
        Assert.False(container.IsHovered);
        Assert.False(child.IsHovered);
        Assert.False(child.IsPressed);
        Assert.False(child.IsFocused);

        scene.PrepareFrame(new Size(100, 100));

        Assert.True(container.IsHovered);
        Assert.True(child.IsHovered);
        Assert.False(child.IsPressed);
        Assert.False(child.IsFocused);
        scene.Close();
    }

    [Fact]
    public void DisablingFocusedNodeInsideGotFocusDoesNotRestoreFocus()
    {
        var root = new Canvas();
        var node = Place(root, new TestNode { Focusable = true }, 0, 0, 40, 40);
        var scene = new Window(root);
        var events = new List<string>();
        node.GotFocus += (_, _) =>
        {
            events.Add($"got:{node.IsFocused}");
            node.IsEnabled = false;
        };
        node.LostFocus += (_, _) => events.Add($"lost:{node.IsFocused}");
        scene.Show();
        scene.PrepareFrame(new Size(100, 100));

        Assert.True(node.Focus());

        Assert.False(node.IsEnabled);
        Assert.False(node.IsFocused);
        Assert.Null(scene.FocusedElement);
        Assert.Equal(["got:True", "lost:False"], events);
        scene.Close();
    }

    [Theory]
    [InlineData(Visibility.Hidden, false)]
    [InlineData(Visibility.Collapsed, false)]
    [InlineData(Visibility.Hidden, true)]
    [InlineData(Visibility.Collapsed, true)]
    public void HidingNodeClearsInputBeforeLossEventsAndVisibilityNotification(
        Visibility visibility,
        bool hideParent)
    {
        var root = new Canvas();
        var container = Place(root, new Canvas(), 0, 0, 40, 40);
        var child = Place(container, new TestControl { Focusable = true }, 0, 0, 40, 40);
        UIElement target = hideParent ? container : child;
        var scene = new Window(root);
        var events = new List<string>();

        void AssertCleared()
        {
            Assert.Null(scene.FocusedElement);
            Assert.False(child.IsFocused);
            Assert.False(child.IsPressed);
            Assert.False(child.IsHovered);
            Assert.Equal(!hideParent, container.IsHovered);
            Assert.True(root.IsHovered);
        }

        child.LostFocus += (_, _) =>
        {
            AssertCleared();
            events.Add("lost");
        };
        child.PointerExited += (_, _) =>
        {
            AssertCleared();
            events.Add("child-exit");
        };
        container.PointerExited += (_, _) => events.Add("parent-exit");
        using var subscription = target.Subscribe(UIElement.VisibilityProperty, (_, _) =>
        {
            AssertCleared();
            events.Add("visibility");
        });
        scene.Show();
        scene.PrepareFrame(new Size(100, 100));
        scene.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        Assert.True(child.IsFocused);
        Assert.True(child.IsHovered);
        Assert.True(child.IsPressed);

        target.Visibility = visibility;

        AssertCleared();
        Assert.Equal(
            hideParent
                ? new[] { "lost", "child-exit", "parent-exit", "visibility" }
                : new[] { "lost", "child-exit", "visibility" },
            events);
        Assert.False(child.Focus());
        scene.Close();
    }

    [Theory]
    [InlineData(Visibility.Hidden)]
    [InlineData(Visibility.Collapsed)]
    public void HidingHoveredBranchPreservesFocusAndPressInAnotherBranch(Visibility visibility)
    {
        var root = new Canvas();
        var pressed = Place(root, new TestControl { Focusable = true }, 0, 0, 40, 40);
        var container = Place(root, new Canvas(), 50, 0, 40, 40);
        var hovered = Place(container, new TestNode(), 0, 0, 40, 40);
        var scene = new Window(root);
        var lostFocusCalls = 0;
        var releaseCalls = 0;
        pressed.LostFocus += (_, _) => lostFocusCalls++;
        pressed.PointerReleased += (_, _) => releaseCalls++;
        scene.Show();
        scene.PrepareFrame(new Size(100, 100));
        scene.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        scene.ProcessPointerMoved(new Point(55, 5));
        Assert.True(hovered.IsHovered);
        Assert.True(pressed.IsPressed);

        container.Visibility = visibility;

        Assert.False(container.IsHovered);
        Assert.False(hovered.IsHovered);
        Assert.True(root.IsHovered);
        Assert.True(pressed.IsPressed);
        Assert.True(pressed.IsFocused);
        Assert.Same(pressed, scene.FocusedElement);
        Assert.Equal(0, lostFocusCalls);
        scene.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        Assert.Equal(1, releaseCalls);
        Assert.False(pressed.IsPressed);
        scene.Close();
    }

    [Theory]
    [InlineData(Visibility.Hidden)]
    [InlineData(Visibility.Collapsed)]
    public void ShowingHiddenButtonDoesNotRestorePressOrClickOnRelease(Visibility visibility)
    {
        var root = new Canvas();
        var button = Place(root, new Button(), 0, 0, 40, 40);
        var scene = new Window(root);
        var releaseCalls = 0;
        var pointerClickCalls = 0;
        var clickCalls = 0;
        button.PointerReleased += (_, _) => releaseCalls++;
        button.PointerClicked += (_, _) => pointerClickCalls++;
        button.Click += (_, _) => clickCalls++;
        scene.Show();
        scene.PrepareFrame(new Size(100, 100));
        scene.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        Assert.True(button.IsPressed);
        Assert.True(button.IsFocused);

        button.Visibility = visibility;
        button.Visibility = Visibility.Visible;

        Assert.False(button.IsPressed);
        Assert.False(button.IsFocused);
        Assert.False(button.IsHovered);
        scene.PrepareFrame(new Size(100, 100));
        Assert.True(button.IsHovered);
        Assert.False(button.IsPressed);
        Assert.False(button.IsFocused);
        scene.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        Assert.Equal(0, releaseCalls);
        Assert.Equal(0, pointerClickCalls);
        Assert.Equal(0, clickCalls);

        scene.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        scene.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        Assert.Equal(1, clickCalls);
        scene.Close();
    }

    [Theory]
    [InlineData(Visibility.Hidden)]
    [InlineData(Visibility.Collapsed)]
    public void HidingFocusedNodeInsideGotFocusDoesNotRestoreFocus(Visibility visibility)
    {
        var root = new Canvas();
        var node = Place(root, new TestNode { Focusable = true }, 0, 0, 40, 40);
        var scene = new Window(root);
        var events = new List<string>();
        node.GotFocus += (_, _) =>
        {
            events.Add($"got:{node.IsFocused}");
            node.Visibility = visibility;
        };
        node.LostFocus += (_, _) => events.Add($"lost:{node.IsFocused}");
        scene.Show();
        scene.PrepareFrame(new Size(100, 100));

        Assert.True(node.Focus());

        Assert.Equal(visibility, node.Visibility);
        Assert.False(node.IsFocused);
        Assert.Null(scene.FocusedElement);
        Assert.Equal(["got:True", "lost:False"], events);
        scene.Close();
    }

    [Theory]
    [InlineData(Visibility.Hidden, false)]
    [InlineData(Visibility.Collapsed, false)]
    [InlineData(Visibility.Hidden, true)]
    [InlineData(Visibility.Collapsed, true)]
    public void VisibilityCleanupCallbacksDoNotRepeatLossOrRestoreInput(
        Visibility visibility,
        bool removeOnExit)
    {
        var root = new Canvas();
        var container = Place(root, new Canvas(), 0, 0, 40, 40);
        var child = Place(container, new TestControl { Focusable = true }, 0, 0, 40, 40);
        var scene = new Window(root);
        var events = new List<string>();
        child.LostFocus += (_, _) =>
        {
            events.Add("lost");
            container.Visibility = Visibility.Visible;
        };
        child.PointerExited += (_, _) =>
        {
            events.Add("child-exit");
            if (removeOnExit)
                Assert.True(root.Children.Remove(container));
            else
                container.Visibility = visibility;
        };
        container.PointerExited += (_, _) => events.Add("parent-exit");
        scene.Show();
        scene.PrepareFrame(new Size(100, 100));
        scene.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        Assert.True(child.IsFocused);
        Assert.True(child.IsPressed);
        Assert.True(child.IsHovered);

        container.Visibility = visibility;

        Assert.Equal(["lost", "child-exit", "parent-exit"], events);
        Assert.Null(scene.FocusedElement);
        Assert.False(child.IsFocused);
        Assert.False(child.IsPressed);
        Assert.False(child.IsHovered);
        Assert.False(container.IsHovered);
        if (removeOnExit)
            Assert.Null(container.Window);
        else
            Assert.Equal(visibility, container.Visibility);
        scene.Close();
    }

    [Fact]
    public void HoverStateCallbackClosingScenePreventsLaterTrueProjection()
    {
        var root = new Canvas();
        var outer = Place(root, new Canvas(), 0, 0, 40, 40);
        var inner = Place(outer, new TestNode(), 0, 0, 40, 40);
        var scene = new Window(root);
        var movedCalls = 0;
        using var subscription = outer.Subscribe(
            UIElement.IsHoveredProperty,
            (_, args) =>
            {
                if (args.NewValue)
                    scene.Close();
            });
        inner.PointerMoved += (_, _) => movedCalls++;
        scene.Show();
        scene.PrepareFrame(new Size(100, 100));

        scene.ProcessPointerMoved(new Point(5, 5));

        Assert.False(scene.IsOpen);
        Assert.False(outer.IsHovered);
        Assert.False(inner.IsHovered);
        Assert.Equal(0, movedCalls);
    }

    [Fact]
    public void HoverStateFailureStopsRemainingProjectionAndEnteredEvents()
    {
        var root = new Canvas();
        var outer = Place(root, new Canvas(), 0, 0, 40, 40);
        var inner = Place(outer, new TestNode(), 0, 0, 40, 40);
        var scene = new Window(root);
        var outerError = new InvalidOperationException("outer hover");
        var innerError = new InvalidOperationException("inner hover");
        using var outerSubscription = outer.Subscribe(
            UIElement.IsHoveredProperty,
            (_, args) =>
            {
                if (args.NewValue)
                    throw outerError;
            });
        using var innerSubscription = inner.Subscribe(
            UIElement.IsHoveredProperty,
            (_, args) =>
            {
                if (args.NewValue)
                    throw innerError;
            });
        var events = new List<string>();
        outer.PointerEntered += (_, _) => events.Add("outer-enter");
        inner.PointerEntered += (_, _) => events.Add("inner-enter");
        scene.Show();
        scene.PrepareFrame(new Size(100, 100));

        var actual = Assert.Throws<InvalidOperationException>(() =>
            scene.ProcessPointerMoved(new Point(5, 5)));

        Assert.Same(outerError, actual);
        Assert.True(outer.IsHovered);
        Assert.False(inner.IsHovered);
        Assert.Empty(events);
        scene.Close();
    }

    [Fact]
    public void OrdinaryNodeEnabledWritesUseOpenSceneOwnerThreadOnly()
    {
        var node = new TestNode();
        var scene = new Window(node);
        scene.Show();

#if DEBUG
        var openError = RunOnBackgroundThread(() =>
            Record.Exception(() => node.IsEnabled = false));

        Assert.IsType<InvalidOperationException>(openError);
        Assert.True(node.IsEnabled);
#endif
        scene.Close();

        var closedError = RunOnBackgroundThread(() =>
            Record.Exception(() => node.IsEnabled = false));

        Assert.Null(closedError);
        Assert.False(node.IsEnabled);
    }

    private static T Place<T>(Canvas parent, T child, double x, double y, double width, double height)
        where T : UIElement
    {
        child.Width = width;
        child.Height = height;
        Canvas.SetLeft(child, x);
        Canvas.SetTop(child, y);
        parent.Children.Add(child);
        return child;
    }

    private sealed class TestControl : Control
    {
    }

    private sealed class TestNode : UIElement
    {
    }
}
