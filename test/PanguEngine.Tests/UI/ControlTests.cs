using PanguEngine.Input;
using PanguEngine.UI;
using PanguEngine.UI.Controls;
using PanguEngine.UI.Styling;

namespace PanguEngine.Tests.UI;

[Collection(UIToolkitCollection.Name)]
[UIThreadTest]
public sealed class ControlTests
{
    [Fact]
    [UIThreadTest(false)]
    public void ChildChangesUpdateTheReadOnlyViewAndParentLinks()
    {
        var control = new TestControl();
        var first = new TestNode();
        var second = new TestNode();

        control.Add(first);
        control.Add(second);

        Assert.Equal([first, second], control.ReadOnlyChildren);
        Assert.Same(control, first.Parent);
        Assert.Same(control, second.Parent);

        Assert.True(control.Remove(first));
        Assert.Null(first.Parent);
        Assert.Equal([second], control.ReadOnlyChildren);

        control.Clear();
        Assert.Empty(control.ReadOnlyChildren);
        Assert.Null(second.Parent);
    }

    [Fact]
    public void OnlyLeftButtonProjectsPressedAndReleaseClearsBeforeEvents()
    {
        var root = new Canvas();
        var control = Place(root, new TestControl(), 0, 0, 40, 40);
        var child = new TestNode();
        control.Add(child);
        var scene = new Window(root);
        var states = new List<bool>();
        using var subscription = control.Subscribe(
            Control.IsPressedProperty,
            (_, args) => states.Add(args.NewValue));
        var leftEvents = new List<string>();
        var otherButtonStates = new List<bool>();
        child.PointerPressed += (_, args) =>
        {
            if (args.Button == MouseButton.Left)
                leftEvents.Add($"pressed:{control.IsPressed}");
            else
                otherButtonStates.Add(control.IsPressed);
        };
        child.PointerReleased += (_, args) =>
        {
            if (args.Button == MouseButton.Left)
                leftEvents.Add($"released:{control.IsPressed}");
            else
                otherButtonStates.Add(control.IsPressed);
        };
        child.PointerClicked += (_, args) =>
        {
            if (args.Button == MouseButton.Left)
                leftEvents.Add($"clicked:{control.IsPressed}");
        };
        scene.Show();
        scene.PrepareFrame(new Size(100, 100));

        scene.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        Assert.True(control.IsPressed);
        scene.ProcessPointerMoved(new Point(80, 80));
        Assert.False(control.IsHovered);
        Assert.True(control.IsPressed);
        scene.ProcessPointerReleased(new Point(80, 80), MouseButton.Left, KeyModifiers.None);
        Assert.False(control.IsPressed);

        scene.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        scene.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        foreach (var button in new[] { MouseButton.Right, MouseButton.Middle, MouseButton.Button12 })
        {
            scene.ProcessPointerPressed(new Point(5, 5), button, KeyModifiers.None);
            scene.ProcessPointerReleased(new Point(5, 5), button, KeyModifiers.None);
        }

        Assert.Equal(
            [
                "pressed:True",
                "released:False",
                "pressed:True",
                "released:False",
                "clicked:False"
            ],
            leftEvents);
        Assert.Equal([true, false, true, false], states);
        Assert.Equal(6, otherButtonStates.Count);
        Assert.All(otherButtonStates, value => Assert.False(value));
        scene.Close();
    }

    [Fact]
    public void RepeatedLeftPressDiffsControlSnapshotsByReference()
    {
        var root = new Canvas();
        var outer = Place(root, new TestControl(), 0, 0, 100, 100);
        var content = new Canvas();
        outer.Add(content);
        var first = Place(content, new TestControl(), 0, 0, 20, 20);
        var second = Place(content, new TestControl(), 30, 0, 20, 20);
        var scene = new Window(root);
        var outerStates = new List<bool>();
        using var subscription = outer.Subscribe(
            Control.IsPressedProperty,
            (_, args) => outerStates.Add(args.NewValue));
        scene.Show();
        scene.PrepareFrame(new Size(100, 100));

        scene.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        Assert.True(outer.IsPressed);
        Assert.True(first.IsPressed);
        Assert.False(second.IsPressed);

        scene.ProcessPointerPressed(new Point(35, 5), MouseButton.Left, KeyModifiers.None);

        Assert.True(outer.IsPressed);
        Assert.False(first.IsPressed);
        Assert.True(second.IsPressed);
        Assert.Equal([true], outerStates);

        scene.ProcessPointerReleased(new Point(35, 5), MouseButton.Left, KeyModifiers.None);

        Assert.False(outer.IsPressed);
        Assert.False(second.IsPressed);
        Assert.Equal([true, false], outerStates);
        scene.Close();
    }

    [Fact]
    public void SameSceneReparentClearsOriginalPressedControl()
    {
        var root = new Canvas();
        var oldControl = Place(root, new TestControl(), 0, 0, 40, 40);
        var newControl = Place(root, new TestControl(), 50, 0, 40, 40);
        var child = new TestNode();
        oldControl.Add(child);
        var scene = new Window(root);
        scene.Show();
        scene.PrepareFrame(new Size(100, 100));
        scene.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        newControl.Add(child);

        Assert.False(oldControl.IsPressed);
        Assert.False(newControl.IsPressed);
        scene.PrepareFrame(new Size(100, 100));
        Assert.False(oldControl.IsPressed);
        Assert.False(newControl.IsPressed);

        scene.ProcessPointerReleased(new Point(55, 5), MouseButton.Left, KeyModifiers.None);

        Assert.False(oldControl.IsPressed);
        Assert.False(newControl.IsPressed);
        scene.Close();
    }

    [Fact]
    public void ReparentIntoDisabledControlClearsStateDuringRemoval()
    {
        var root = new Canvas();
        var oldControl = Place(root, new TestControl(), 0, 0, 40, 40);
        var disabledControl = Place(root, new TestControl { IsEnabled = false }, 50, 0, 40, 40);
        var child = new TestNode { Focusable = true };
        oldControl.Add(child);
        var scene = new Window(root);
        var releaseCalls = 0;
        child.PointerReleased += (_, _) => releaseCalls++;
        scene.Show();
        scene.PrepareFrame(new Size(100, 100));
        scene.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        Assert.True(oldControl.IsPressed);
        Assert.Same(child, scene.FocusedElement);

        disabledControl.Add(child);

        Assert.False(oldControl.IsPressed);
        Assert.Null(scene.FocusedElement);

        scene.PrepareFrame(new Size(100, 100));

        Assert.False(oldControl.IsPressed);
        Assert.Null(scene.FocusedElement);
        scene.ProcessPointerReleased(new Point(55, 5), MouseButton.Left, KeyModifiers.None);
        Assert.Equal(0, releaseCalls);
        scene.Close();
    }

    [Fact]
    public void RemovingPressedControlClearsItsSnapshotImmediately()
    {
        var root = new Canvas();
        var control = Place(root, new TestControl(), 0, 0, 40, 40);
        var child = new TestNode();
        control.Add(child);
        var scene = new Window(root);
        var releaseCalls = 0;
        child.PointerReleased += (_, _) => releaseCalls++;
        scene.Show();
        scene.PrepareFrame(new Size(100, 100));
        scene.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        Assert.True(root.Children.Remove(control));

        Assert.False(control.IsPressed);
        scene.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        Assert.Equal(0, releaseCalls);
        scene.Close();
    }

    [Fact]
    public void DisablingControlSynchronouslyClearsInputBeforeEnabledNotification()
    {
        var root = new Canvas();
        var background = Place(root, new TestNode(), 0, 0, 100, 100);
        var control = Place(root, new TestControl { Focusable = true }, 0, 0, 40, 40);
        var child = new TestNode();
        control.Add(child);
        var scene = new Window(root);
        var backgroundEnters = 0;
        var childReleases = 0;
        var childClicks = 0;
        background.PointerEntered += (_, _) => backgroundEnters++;
        child.PointerReleased += (_, _) => childReleases++;
        child.PointerClicked += (_, _) => childClicks++;
        var enabledNotifications = 0;
        using var subscription = control.Subscribe(
            UIElement.IsEnabledProperty,
            (_, args) =>
            {
                if (args.NewValue)
                    return;

                enabledNotifications++;
                Assert.False(control.IsHovered);
                Assert.False(control.IsPressed);
                Assert.False(control.IsFocused);
                Assert.Null(scene.FocusedElement);
                Assert.Equal(0, backgroundEnters);
            });
        scene.Show();
        scene.PrepareFrame(new Size(100, 100));
        scene.ProcessPointerMoved(new Point(5, 5));
        Assert.True(control.Focus());
        scene.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        Assert.True(control.IsHovered);
        Assert.True(control.IsPressed);
        Assert.True(control.IsFocused);

        control.IsEnabled = false;

        Assert.Equal(1, enabledNotifications);
        Assert.False(control.IsHovered);
        Assert.False(control.IsPressed);
        Assert.False(control.IsFocused);
        Assert.Null(scene.FocusedElement);
        Assert.Equal(0, backgroundEnters);
        scene.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        Assert.Equal(0, childReleases);
        Assert.Equal(0, childClicks);

        scene.PrepareFrame(new Size(100, 100));
        Assert.Equal(1, backgroundEnters);

        control.IsEnabled = true;
        Assert.False(control.IsHovered);
        Assert.False(control.IsPressed);
        Assert.False(control.IsFocused);
        Assert.Null(scene.FocusedElement);

        scene.PrepareFrame(new Size(100, 100));
        Assert.True(control.IsHovered);
        scene.Close();
    }

    [Fact]
    public void PressedClearFailureStopsRemainingStatesAndSuppressesReleaseAndClick()
    {
        var root = new Canvas();
        var outer = Place(root, new TestControl(), 0, 0, 40, 40);
        var inner = new TestControl();
        outer.Add(inner);
        var scene = new Window(root);
        var innerError = new InvalidOperationException("inner pressed");
        var outerError = new InvalidOperationException("outer pressed");
        using var innerSubscription = inner.Subscribe(
            Control.IsPressedProperty,
            (_, args) =>
            {
                if (!args.NewValue)
                    throw innerError;
            });
        using var outerSubscription = outer.Subscribe(
            Control.IsPressedProperty,
            (_, args) =>
            {
                if (!args.NewValue)
                    throw outerError;
            });
        var releaseCalls = 0;
        var clickCalls = 0;
        inner.PointerReleased += (_, _) => releaseCalls++;
        inner.PointerClicked += (_, _) => clickCalls++;
        scene.Show();
        scene.PrepareFrame(new Size(100, 100));
        scene.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        var actual = Assert.Throws<InvalidOperationException>(() =>
            scene.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None));

        Assert.Same(innerError, actual);
        Assert.False(inner.IsPressed);
        Assert.True(outer.IsPressed);
        Assert.Equal(0, releaseCalls);
        Assert.Equal(0, clickCalls);
        scene.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        Assert.Equal(0, releaseCalls);
        scene.Close();
    }

    [Fact]
    public void CleanupFailureStopsRemainingStatesAndEvents()
    {
        var root = new Canvas();
        var outer = Place(root, new TestControl(), 0, 0, 40, 40);
        var inner = new TestControl { Focusable = true };
        outer.Add(inner);
        var scene = new Window(root);
        var focusedError = new InvalidOperationException("focused");
        var innerPressedError = new InvalidOperationException("inner pressed");
        var outerPressedError = new InvalidOperationException("outer pressed");
        var innerHoveredError = new InvalidOperationException("inner hovered");
        var outerHoveredError = new InvalidOperationException("outer hovered");
        var lostError = new InvalidOperationException("lost");
        var exitError = new InvalidOperationException("exit");
        var events = new List<string>();
        _ = inner.Subscribe(UIElement.IsFocusedProperty, (_, args) =>
        {
            if (!args.NewValue)
                throw focusedError;
        });
        _ = inner.Subscribe(Control.IsPressedProperty, (_, args) =>
        {
            if (!args.NewValue)
                throw innerPressedError;
        });
        _ = outer.Subscribe(Control.IsPressedProperty, (_, args) =>
        {
            if (!args.NewValue)
                throw outerPressedError;
        });
        _ = inner.Subscribe(UIElement.IsHoveredProperty, (_, args) =>
        {
            if (!args.NewValue)
                throw innerHoveredError;
        });
        _ = outer.Subscribe(UIElement.IsHoveredProperty, (_, args) =>
        {
            if (!args.NewValue)
                throw outerHoveredError;
        });
        inner.LostFocus += (_, _) =>
        {
            events.Add("lost");
            throw lostError;
        };
        inner.PointerExited += (_, _) =>
        {
            events.Add("inner-exit");
            throw exitError;
        };
        outer.PointerExited += (_, _) => events.Add("outer-exit");
        scene.Show();
        scene.PrepareFrame(new Size(100, 100));
        scene.ProcessPointerMoved(new Point(5, 5));
        scene.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        Assert.True(inner.IsFocused);
        Assert.True(inner.IsPressed);
        Assert.True(outer.IsPressed);

        var actual = Assert.Throws<InvalidOperationException>(() => root.Children.Remove(outer));

        Assert.Same(focusedError, actual);
        Assert.False(inner.IsFocused);
        Assert.True(inner.IsPressed);
        Assert.True(outer.IsPressed);
        Assert.True(inner.IsHovered);
        Assert.True(outer.IsHovered);
        Assert.Null(scene.FocusedElement);
        Assert.Empty(events);
        Assert.Null(outer.Window);
        scene.Close();
    }

    [Fact]
    public void DisableCleanupFailureStopsEnabledNotifications()
    {
        var root = new Canvas();
        var control = Place(root, new TestControl { Focusable = true }, 0, 0, 40, 40);
        var scene = new Window(root);
        var cleanupError = new InvalidOperationException("cleanup");
        var enabledError = new InvalidOperationException("enabled");
        _ = control.Subscribe(Control.IsPressedProperty, (_, args) =>
        {
            if (!args.NewValue)
                throw cleanupError;
        });
        control.PropertyChanged += (_, args) =>
        {
            if (ReferenceEquals(args.Property, UIElement.IsEnabledProperty))
                throw enabledError;
        };
        scene.Show();
        scene.PrepareFrame(new Size(100, 100));
        scene.ProcessPointerMoved(new Point(5, 5));
        Assert.True(control.Focus());
        scene.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        var actual = Assert.Throws<InvalidOperationException>(() => control.IsEnabled = false);

        Assert.Same(cleanupError, actual);
        Assert.False(control.IsEnabled);
        Assert.True(control.IsHovered);
        Assert.False(control.IsPressed);
        Assert.False(control.IsFocused);
        Assert.Null(scene.FocusedElement);
        scene.Close();
    }

    [Fact]
    public void DisableCleanupFailureStopsInternalCallbackAndEnabledNotifications()
    {
        var root = new Canvas();
        var control = Place(root, new TestControl { Focusable = true }, 0, 0, 40, 40);
        var scene = new Window(root);
        scene.SetStyleSheets([
            new StyleSheet([
                new StyleRule(StyleSelector.For<TestControl>([StyleSelectorCondition.Pseudo(PseudoClass.Disabled)]), [
                    StyleSetter.Create(UIElement.OpacityProperty, 0.5)
                ])
            ])
        ]);
        var cleanupError = new InvalidOperationException("cleanup");
        var internalError = new InvalidOperationException("internal");
        var enabledNotifications = 0;
        var opacityNotifications = 0;
        using var pressedSubscription = control.Subscribe(Control.IsPressedProperty, (_, args) =>
        {
            if (!args.NewValue)
                throw cleanupError;
        });
        control.PropertyChanged += (_, args) =>
        {
            if (ReferenceEquals(args.Property, UIElement.IsEnabledProperty))
                enabledNotifications++;
            if (ReferenceEquals(args.Property, UIElement.OpacityProperty))
            {
                opacityNotifications++;
                throw internalError;
            }
        };
        scene.Show();
        scene.PrepareFrame(new Size(100, 100));
        scene.ProcessPointerMoved(new Point(5, 5));
        Assert.True(control.Focus());
        scene.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        var actual = Assert.Throws<InvalidOperationException>(() => control.IsEnabled = false);

        Assert.Same(cleanupError, actual);
        Assert.Equal(0, enabledNotifications);
        Assert.Equal(0, opacityNotifications);
        Assert.False(control.IsEnabled);
        Assert.True(control.HasPseudoClass(PseudoClass.Disabled));
        Assert.Equal(1, control.Opacity);
        scene.Close();
    }

    [Fact]
    public void ReopeningRecomputesHoverWithoutRestoringPressOrFocus()
    {
        var root = new Canvas();
        var control = Place(root, new TestControl { Focusable = true }, 0, 0, 40, 40);
        var scene = new Window(root);
        scene.Show();
        scene.PrepareFrame(new Size(100, 100));
        scene.ProcessPointerMoved(new Point(5, 5));
        Assert.True(control.Focus());
        scene.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        scene.Close();

        Assert.Same(scene, control.Window);
        Assert.False(control.IsHovered);
        Assert.False(control.IsPressed);
        Assert.False(control.IsFocused);
        Assert.Null(scene.FocusedElement);

        scene.Show();
        Assert.False(control.IsHovered);
        scene.PrepareFrame(new Size(100, 100));
        scene.ProcessPointerMoved(new Point(5, 5));

        Assert.True(control.IsHovered);
        Assert.False(control.IsPressed);
        Assert.False(control.IsFocused);
        Assert.Null(scene.FocusedElement);
        scene.Close();
    }

    [Fact]
    public void RootReplacementAndCrossSceneMoveClearControlInteractionState()
    {
        var windows = UIToolkit.WindowManager;
        var surface = windows.CreateSurface();
        surface.Resize(new Size(100, 100));
        var firstRoot = new Canvas();
        var control = Place(firstRoot, new TestControl { Focusable = true }, 0, 0, 40, 40);
        var firstScene = new Window(firstRoot) { FillSurface = true };
        try
        {
            windows.SetBackgroundWindow(firstScene);
            windows.PrepareFrame();
            windows.ProcessPointerMoved(new Point(5, 5));
            Assert.True(control.Focus());
            windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

            firstScene.Content = new Canvas();

            Assert.False(control.IsHovered);
            Assert.False(control.IsPressed);
            Assert.False(control.IsFocused);
            Assert.Null(firstScene.FocusedElement);

            var secondRoot = new Canvas();
            var secondScene = new Window(secondRoot) { X = 50, Width = 50, Height = 50 };
            secondScene.Show();
            firstScene.Focus();
            firstScene.Content = firstRoot;
            windows.PrepareFrame();
            windows.ProcessPointerMoved(new Point(5, 5));
            Assert.True(control.Focus());
            windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

            secondRoot.Children.Add(control);

            Assert.False(control.IsHovered);
            Assert.False(control.IsPressed);
            Assert.False(control.IsFocused);
            Assert.Null(firstScene.FocusedElement);
            Assert.Same(secondScene, control.Window);
        }
        finally
        {
            windows.DetachSurface();
        }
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
        internal void Add(UIElement child) => Children.Add(child);
        internal bool Remove(UIElement child) => Children.Remove(child);
        internal void Clear() => Children.Clear();
    }

    private sealed class TestNode : UIElement
    {
    }
}
