using PanguEngine.ComponentModel;
using PanguEngine.Graphics;
using PanguEngine.Graphics.Text;
using PanguEngine.Input;
using PanguEngine.UI;
using PanguEngine.UI.Controls;
using PanguEngine.UI.Drawing;
using PanguEngine.UI.Input;
using PanguEngine.UI.Styling;

namespace PanguEngine.Tests.UI;

[Collection(UIToolkitCollection.Name)]
[UIThreadTest]
public sealed class ButtonTests
{
    [Fact]
    [UIThreadTest(false)]
    public void TextContentChangesReplaceTheDisplayedTextAndEmptyContentRemovesIt()
    {
        var button = new Button { Content = "Open" };
        var text = FindDescendant<Text>(button);
        Assert.Equal("Open", text.Content);

        button.Content = "Save";
        Assert.Equal("Save", FindDescendant<Text>(button).Content);
        Assert.Null(text.Parent);

        button.Content = string.Empty;
        Assert.Empty(Descendants(button).OfType<Text>());
    }

    [Fact]
    [UIThreadTest(false)]
    public void ContentPropertiesSynchronizeExistingAndFutureChildren()
    {
        var font = new Font("Requested Family");
        var button = new Button
        {
            FontFamily = font.FamilyName,
            FontWeight = font.Weight,
            FontStyle = font.Style,
            FontSize = 19,
            Color = Color.FromSrgbBytes(10, 20, 30)
        };

        button.Content = "Value";
        var text = FindDescendant<Text>(button);

        Assert.Equal(font.FamilyName, text.FontFamily);
        Assert.Equal(font.Weight, text.FontWeight);
        Assert.Equal(font.Style, text.FontStyle);
        Assert.Equal(19, text.FontSize);
        Assert.Equal(Color.FromSrgbBytes(10, 20, 30), text.Color);

        button.FontFamily = "Replacement Family";
        button.FontSize = 21;
        button.Color = Color.FromSrgbBytes(40, 50, 60);

        Assert.Equal(button.FontFamily, text.FontFamily);
        Assert.Equal(button.FontWeight, text.FontWeight);
        Assert.Equal(button.FontStyle, text.FontStyle);
        Assert.Equal(21, text.FontSize);
        Assert.Equal(Color.FromSrgbBytes(40, 50, 60), text.Color);
    }

    [Fact]
    [UIThreadTest(false)]
    public void TextMeasurementRequiresInitializedToolkitServices()
    {
        var button = new Button { Content = "Text" };

        Assert.Throws<InvalidOperationException>(() => button.Measure(Size.Infinite));

        Assert.False(button.IsMeasureValid);
        Assert.False(button.IsArrangeValid);
    }

    [Fact]
    [UIThreadTest(false)]
    public void ContentIsCenteredWithLayoutRounding()
    {
        const double scale = 1.25;
        var content = new Panel
        {
            Width = 30,
            Height = 10,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top
        };
        var button = new Button { Content = content };
        _ = new Window(button) { Scale = scale };
        button.GetStyleRoot().UpdateStyles();

        button.Measure(new Size(200, 80));
        button.Arrange(new Rect(0, 0, 200, 80));

        var origin = content.LocalToWindow(Point.Zero);
        AssertCenteredWithinHalfPhysicalPixel(
            button.ContentBounds.X + button.ContentBounds.Width / 2,
            origin.X + content.Bounds.Width / 2,
            scale);
        AssertCenteredWithinHalfPhysicalPixel(
            button.ContentBounds.Y + button.ContentBounds.Height / 2,
            origin.Y + content.Bounds.Height / 2,
            scale);
    }

    [Fact]
    [UIThreadTest(false)]
    public void ExplicitSmallSizeKeepsCenteredOverflowAndDoesNotEnableClipping()
    {
        var content = new Panel
        {
            Width = 20,
            Height = 20,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top
        };
        var button = new Button
        {
            Content = content,
            Width = 10,
            Height = 8
        };
        _ = new Window(button);
        button.GetStyleRoot().UpdateStyles();

        button.Measure(new Size(100, 100));
        button.Arrange(new Rect(0, 0, 10, 8));

        var origin = content.LocalToWindow(Point.Zero);
        Assert.True(origin.X < button.ContentBounds.X);
        Assert.True(origin.Y < button.ContentBounds.Y);
        Assert.False(button.ClipToBounds);
    }

    [Fact]
    [UIThreadTest(false)]
    public void StyleDrivenContentRemovalLeavesDetachedChildStylesPending()
    {
        var button = new StyledContentHost();
        var scene = new Window(button);
        scene.SetStyleSheets([
            new StyleSheet([
                new StyleRule(
                    StyleSelector.For<StyledContentHost>(),
                    [StyleSetter.Create(StyledContentHost.ShowContentProperty, true)]),
                new StyleRule(
                    StyleSelector.For<Text>(),
                    [StyleSetter.Create(UIElement.OpacityProperty, 0.4)])
            ])
        ]);
        button.UpdateStyles();
        var oldText = FindDescendant<Text>(button);
        button.UpdateStyles();
        var opacityNotifications = 0;
        oldText.PropertyChanged += (_, e) =>
            opacityNotifications += ReferenceEquals(e.Property, UIElement.OpacityProperty) ? 1 : 0;

        scene.SetStyleSheets([
            new StyleSheet([
                new StyleRule(
                    StyleSelector.For<StyledContentHost>(),
                    [StyleSetter.Create(StyledContentHost.ShowContentProperty, false)]),
                new StyleRule(
                    StyleSelector.For<Text>(),
                    [StyleSetter.Create(UIElement.OpacityProperty, 0.8)])
            ])
        ]);
        button.UpdateStyles();

        Assert.Null(button.Content);
        Assert.Null(oldText.Window);
        Assert.Equal(0.4, oldText.Opacity);
        Assert.Equal(0, opacityNotifications);
        oldText.UpdateStyles();
        Assert.Equal(1, oldText.Opacity);
        Assert.Equal(1, opacityNotifications);
    }

    [Fact]
    public void FocusPreservesLayoutAndBorderGeometry()
    {
        var root = new Canvas();
        var button = Place(root, new Button(), 10, 10, 80, 32);
        var scene = new Window(root) { UseLayoutRounding = false };
        scene.Show();
        scene.PrepareFrame(new Size(120, 80));
        var originalBounds = GetFills(scene).Select(command => command.Bounds).ToArray();
        Assert.True(button.Focus());

        var fills = GetFills(scene);

        Assert.True(button.IsMeasureValid);
        Assert.True(button.IsArrangeValid);
        Assert.NotEmpty(originalBounds);
        Assert.Equal(originalBounds, fills.Select(command => command.Bounds).ToArray());
        scene.Close();
    }

    [Fact]
    [UIThreadTest(false)]
    public void DisabledColorIsInheritedByTextAndHonorsLocalOverride()
    {
        var button = new Button { Content = "Delete" };
        button.Classes.Add("danger");
        var text = FindDescendant<Text>(button);

        button.IsEnabled = false;
        button.GetStyleRoot().UpdateStyles();

        var inherited = button.Color;
        Assert.Equal(inherited, text.Color);
        button.Color = Color.FromSrgbBytes(240, 230, 220);
        Assert.Equal(Color.FromSrgbBytes(240, 230, 220), text.Color);
        button.ClearValue(UIElement.ColorProperty);
        Assert.Equal(inherited, text.Color);
    }

    [Fact]
    public void LowScaleCanRoundFocusedBorderToZero()
    {
        var root = new Canvas();
        var button = Place(root, new Button { BorderThickness = new Thickness(1) }, 10, 10, 40, 20);
        var scene = new Window(root) { Scale = 0.25 };
        scene.Show();
        scene.PrepareFrame(new Size(30, 20));
        Assert.True(button.Focus());

        Assert.Single(GetFills(scene));
        scene.Close();
    }

    [Fact]
    public void FocusDoesNotAddGeometryWhenLocalBorderThicknessIsZero()
    {
        var root = new Canvas();
        var button = Place(root, new Button { BorderThickness = Thickness.Zero }, 10, 10, 80, 32);
        var scene = new Window(root);
        scene.Show();
        scene.PrepareFrame(new Size(120, 80));

        Assert.True(button.Focus());

        Assert.Single(GetFills(scene));
        Assert.Equal(Thickness.Zero, button.BorderThickness);
        scene.Close();
    }

    [Fact]
    [UIThreadTest(false)]
    public void ImageKeepsItsViewClipWhileTextInheritsTheOuterClip()
    {
        using var context = new TextTestContext();
        var root = new Canvas();
        var button = Place(
            root,
            new Button { Content = CreateImageContent(CreateImage(8, 4), "Go") },
            10,
            10,
            100,
            40);
        var scene = new Window(root);
        scene.Show();
        scene.PrepareFrame(new Size(140, 80));

        var commands = scene.CreateDrawCommandList();
        var imageCommand = Assert.Single(commands.OfType<DrawImageCommand>());
        var textCommand = Assert.Single(commands.OfType<DrawTextCommand>());
        var image = FindDescendant<ImageView>(button);

        Assert.Equal(
            new Rect(0, 0, image.Bounds.Width, image.Bounds.Height),
            Assert.Single(commands.OfType<PushClipCommand>()).Clip);
        var ordered = commands.ToArray();
        Assert.True(Array.IndexOf(ordered, imageCommand) < Array.IndexOf(ordered, textCommand));
        scene.Close();
    }

    [Fact]
    public void LeftPointerClickRunsRawEventThenClickAndStopsAtButton()
    {
        var (scene, root, button) = OpenButtonScene();
        var calls = new List<string>();
        button.PointerClicked += (_, eventArgs) => calls.Add($"raw:{eventArgs.Handled}");
        button.Click += (_, _) => calls.Add("click");
        root.PointerClicked += (_, _) => calls.Add("root");

        Click(scene, new Point(5, 5), MouseButton.Left);

        Assert.Equal(["raw:False", "click"], calls);
        scene.Close();
    }

    [Fact]
    public void HandledRawClickCancelsButtonActivation()
    {
        var (scene, root, button) = OpenButtonScene();
        var ancestorClicks = 0;
        var clicks = 0;
        button.PointerClicked += (_, eventArgs) => eventArgs.Handled = true;
        button.Click += (_, _) => clicks++;
        root.PointerClicked += (_, _) => ancestorClicks++;

        Click(scene, new Point(5, 5), MouseButton.Left);

        Assert.Equal(0, clicks);
        Assert.Equal(0, ancestorClicks);
        scene.Close();
    }

    [Fact]
    public void DisablingAnAncestorInRawClickDoesNotCancelTheCurrentDefaultAction()
    {
        var (scene, root, button) = OpenButtonScene();
        var calls = new List<string>();
        button.PointerClicked += (_, _) =>
        {
            calls.Add("raw");
            root.IsEnabled = false;
        };
        button.Click += (_, _) => calls.Add("click");

        Click(scene, new Point(5, 5), MouseButton.Left);

        Assert.Equal(["raw", "click"], calls);
        scene.Close();
    }

    [Fact]
    public void NonLeftButtonsContinueBubblingWithoutClick()
    {
        var (scene, root, button) = OpenButtonScene();
        var clicks = 0;
        var ancestorButtons = new List<MouseButton>();
        button.Click += (_, _) => clicks++;
        root.PointerClicked += (_, eventArgs) =>
        {
            Assert.False(eventArgs.Handled);
            ancestorButtons.Add(eventArgs.Button);
        };

        foreach (var mouseButton in new[] { MouseButton.Right, MouseButton.Middle, MouseButton.Button12 })
            Click(scene, new Point(5, 5), mouseButton);

        Assert.Equal(0, clicks);
        Assert.Equal([MouseButton.Right, MouseButton.Middle, MouseButton.Button12], ancestorButtons);
        scene.Close();
    }

    [Fact]
    public void ReleaseOutsideOrAfterCrossSceneMoveDoesNotClick()
    {
        var windows = UIToolkit.WindowManager;
        var surface = windows.CreateSurface();
        surface.Resize(new Size(100, 100));
        var firstRoot = new Canvas();
        var button = Place(firstRoot, new Button(), 0, 0, 40, 40);
        var firstScene = new Window(firstRoot) { FillSurface = true };
        var secondRoot = new Canvas();
        var secondScene = new Window(secondRoot) { X = 50, Width = 50, Height = 50 };
        var clicks = 0;
        button.Click += (_, _) => clicks++;
        windows.SetBackgroundWindow(firstScene);
        secondScene.Show();
        windows.PrepareFrame();
        try
        {
            windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
            windows.ProcessPointerReleased(new Point(80, 80), MouseButton.Left, KeyModifiers.None);
            windows.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
            Assert.True(button.IsPressed);
            secondRoot.Children.Add(button);
            windows.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

            Assert.Equal(0, clicks);
            Assert.False(button.IsPressed);
            Assert.Same(secondScene, button.Window);
        }
        finally
        {
            windows.DetachSurface();
        }
    }

    [Fact]
    public void RawPointerClickRemovalCancelsButtonActivation()
    {
        var (scene, root, button) = OpenButtonScene();
        var calls = new List<string>();
        button.PointerClicked += (_, _) =>
        {
            calls.Add("raw");
            Assert.True(root.Children.Remove(button));
        };
        button.Click += (_, _) => calls.Add("click");

        Click(scene, new Point(5, 5), MouseButton.Left);

        Assert.Equal(["raw"], calls);
        Assert.Null(button.Parent);
        scene.Close();
    }

    [Fact]
    public void RawPointerExceptionStopsClickAndKeepsTheExceptionInstance()
    {
        var (scene, _, button) = OpenButtonScene();
        var error = new InvalidOperationException("raw click");
        var clicks = 0;
        button.PointerClicked += (_, _) => throw error;
        button.Click += (_, _) => clicks++;
        scene.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        var actual = Assert.Throws<InvalidOperationException>(() =>
            scene.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None));

        Assert.Same(error, actual);
        Assert.Equal(0, clicks);
        Assert.False(button.IsPressed);
        scene.Close();
    }

    [Fact]
    public void PointerReleasedExceptionSuppressesPointerClickedAndClick()
    {
        var (scene, _, button) = OpenButtonScene();
        var error = new InvalidOperationException("release");
        var rawClicks = 0;
        var clicks = 0;
        button.PointerReleased += (_, _) => throw error;
        button.PointerClicked += (_, _) => rawClicks++;
        button.Click += (_, _) => clicks++;
        scene.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        var actual = Assert.Throws<InvalidOperationException>(() =>
            scene.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None));

        Assert.Same(error, actual);
        Assert.Equal(0, rawClicks);
        Assert.Equal(0, clicks);
        Assert.False(button.IsPressed);
        scene.Close();
    }

    [Fact]
    public void EnterClicksOncePerKeyPairAndHandlesItsEvents()
    {
        var (scene, root, button) = OpenButtonScene();
        var calls = new List<string>();
        button.KeyDown += (_, eventArgs) => calls.Add($"down:{eventArgs.Handled}");
        button.KeyUp += (_, eventArgs) => calls.Add($"up:{eventArgs.Handled}");
        button.Click += (_, _) => calls.Add("click");
        root.KeyDown += (_, _) => calls.Add("root-down");
        root.KeyUp += (_, _) => calls.Add("root-up");
        Assert.True(button.Focus());

        scene.ProcessKeyDown(Key.Enter, KeyModifiers.None, false);
        scene.ProcessKeyDown(Key.Enter, KeyModifiers.None, false);
        scene.ProcessKeyUp(Key.Enter, KeyModifiers.None, false);
        scene.ProcessKeyDown(Key.Enter, KeyModifiers.None, false);

        Assert.Equal(
            ["down:False", "click", "down:False", "up:False", "down:False", "click"],
            calls);
        scene.Close();
    }

    [Fact]
    public void SpaceClicksOnKeyUpAndKeepsPressedStateWhilePaired()
    {
        var (scene, _, button) = OpenButtonScene();
        var calls = new List<string>();
        button.KeyDown += (_, eventArgs) => calls.Add($"down:{eventArgs.Handled}");
        button.KeyUp += (_, eventArgs) => calls.Add($"up:{eventArgs.Handled}");
        button.Click += (_, _) => calls.Add("click");
        Assert.True(button.Focus());

        scene.ProcessKeyDown(Key.Space, KeyModifiers.None, false);
        scene.ProcessKeyDown(Key.Space, KeyModifiers.None, false);

        Assert.Equal(["down:False", "down:False"], calls);
        Assert.True(button.HasPseudoClass(PseudoClass.Pressed));

        scene.ProcessKeyUp(Key.Space, KeyModifiers.None, false);

        Assert.Equal(["down:False", "down:False", "up:False", "click"], calls);
        Assert.False(button.HasPseudoClass(PseudoClass.Pressed));
        scene.Close();
    }

    [Fact]
    public void LostFocusClearsSpacePressedState()
    {
        var (scene, _, button) = OpenButtonScene();
        Assert.True(button.Focus());
        scene.ProcessKeyDown(Key.Space, KeyModifiers.None, false);
        Assert.True(button.HasPseudoClass(PseudoClass.Pressed));

        scene.ClearFocus();

        Assert.False(button.HasPseudoClass(PseudoClass.Pressed));
        scene.Close();
    }

    [Fact]
    public void PressedStateRemainsUntilPointerAndSpaceAreBothReleased()
    {
        var (scene, _, button) = OpenButtonScene();
        Assert.True(button.Focus());
        scene.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        scene.ProcessKeyDown(Key.Space, KeyModifiers.None, false);

        scene.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None);
        Assert.True(button.HasPseudoClass(PseudoClass.Pressed));

        scene.ProcessKeyUp(Key.Space, KeyModifiers.None, false);
        Assert.False(button.HasPseudoClass(PseudoClass.Pressed));
        scene.Close();
    }

    [Fact]
    public void OtherKeysContinueBubblingAndUnmatchedActivationKeyUpDoesNotClick()
    {
        var (scene, root, button) = OpenButtonScene();
        var rootKeys = new List<Key>();
        var clicks = 0;
        root.KeyDown += (_, eventArgs) => rootKeys.Add(eventArgs.Key);
        root.KeyUp += (_, eventArgs) => rootKeys.Add(eventArgs.Key);
        button.Click += (_, _) => clicks++;
        Assert.True(button.Focus());

        scene.ProcessKeyDown(Key.A, KeyModifiers.None, false);
        scene.ProcessKeyUp(Key.A, KeyModifiers.None, false);
        scene.ProcessKeyUp(Key.Enter, KeyModifiers.None, false);
        scene.ProcessKeyUp(Key.Space, KeyModifiers.None, false);

        Assert.Equal([Key.A, Key.A], rootKeys);
        Assert.Equal(0, clicks);
        scene.Close();
    }

    [Fact]
    public void LostFocusClearsEnterPairBeforeNewFocus()
    {
        var (scene, _, button) = OpenButtonScene();
        var clicks = 0;
        button.Click += (_, _) => clicks++;
        Assert.True(button.Focus());
        scene.ProcessKeyDown(Key.Enter, KeyModifiers.None, false);

        scene.ClearFocus();
        Assert.True(button.Focus());
        scene.ProcessKeyDown(Key.Enter, KeyModifiers.None, false);

        Assert.Equal(2, clicks);
        scene.Close();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void LifecycleLossCancelsSpaceActivation(int cleanupKind)
    {
        var (scene, root, button) = OpenButtonScene();
        var windows = UIToolkit.WindowManager;
        var clicks = 0;
        button.Click += (_, _) => clicks++;
        Assert.True(button.Focus());
        windows.ProcessKeyDown(Key.Space, KeyModifiers.None, false);

        switch (cleanupKind)
        {
            case 0:
                scene.ClearFocus();
                break;
            case 1:
                button.IsEnabled = false;
                break;
            case 2:
                Assert.True(root.Children.Remove(button));
                break;
            case 3:
                scene.Content = new Canvas();
                break;
            case 4:
                scene.Close();
                break;
        }

        windows.ProcessKeyUp(Key.Space, KeyModifiers.None, false);

        Assert.Equal(0, clicks);
        if (scene.IsOpen)
            scene.Close();
    }

    [Fact]
    public void RawKeyboardTreeAndSceneChangesCancelActivation()
    {
        var (enterScene, enterRoot, enterButton) = OpenButtonScene();
        var enterClicks = 0;
        enterButton.KeyDown += (_, eventArgs) =>
        {
            if (eventArgs.Key == Key.Enter)
                Assert.True(enterRoot.Children.Remove(enterButton));
        };
        enterButton.Click += (_, _) => enterClicks++;
        Assert.True(enterButton.Focus());

        enterScene.ProcessKeyDown(Key.Enter, KeyModifiers.None, false);

        Assert.Equal(0, enterClicks);
        enterScene.Close();

        var (spaceScene, _, spaceButton) = OpenButtonScene();
        var spaceClicks = 0;
        spaceButton.KeyUp += (_, eventArgs) =>
        {
            if (eventArgs.Key == Key.Space)
                spaceScene.Close();
        };
        spaceButton.Click += (_, _) => spaceClicks++;
        Assert.True(spaceButton.Focus());
        spaceScene.ProcessKeyDown(Key.Space, KeyModifiers.None, false);

        spaceScene.ProcessKeyUp(Key.Space, KeyModifiers.None, false);

        Assert.Equal(0, spaceClicks);
        Assert.False(spaceScene.IsOpen);
    }

    [Fact]
    public void RawKeyboardExceptionsKeepPhysicalPairTransitionsAndStopClick()
    {
        var (scene, _, button) = OpenButtonScene();
        var enterError = new InvalidOperationException("enter");
        var spaceError = new InvalidOperationException("space");
        var clicks = 0;
        EventHandler<KeyEventArgs> enterHandler = (_, eventArgs) =>
        {
            if (eventArgs.Key == Key.Enter)
                throw enterError;
        };
        EventHandler<KeyEventArgs> spaceHandler = (_, eventArgs) =>
        {
            if (eventArgs.Key == Key.Space)
                throw spaceError;
        };
        button.KeyDown += enterHandler;
        button.Click += (_, _) => clicks++;
        Assert.True(button.Focus());

        var actualEnter = Assert.Throws<InvalidOperationException>(() =>
            scene.ProcessKeyDown(Key.Enter, KeyModifiers.None, false));
        Assert.Same(enterError, actualEnter);
        button.KeyDown -= enterHandler;
        scene.ProcessKeyDown(Key.Enter, KeyModifiers.None, false);
        Assert.Equal(0, clicks);
        scene.ProcessKeyUp(Key.Enter, KeyModifiers.None, false);

        scene.ProcessKeyDown(Key.Space, KeyModifiers.None, false);
        button.KeyUp += spaceHandler;
        var actualSpace = Assert.Throws<InvalidOperationException>(() =>
            scene.ProcessKeyUp(Key.Space, KeyModifiers.None, false));
        Assert.Same(spaceError, actualSpace);
        button.KeyUp -= spaceHandler;
        scene.ProcessKeyUp(Key.Space, KeyModifiers.None, false);
        Assert.Equal(0, clicks);

        scene.ProcessKeyDown(Key.Space, KeyModifiers.None, false);
        scene.ProcessKeyUp(Key.Space, KeyModifiers.None, false);
        Assert.Equal(1, clicks);
        scene.Close();
    }

    [Theory]
    [InlineData(Key.Enter)]
    [InlineData(Key.Space)]
    public void RefocusingInsideAKeyCallbackDoesNotRestoreTheActivationPair(Key key)
    {
        var (scene, _, button) = OpenButtonScene();
        var clicks = 0;
        button.Click += (_, _) => clicks++;
        EventHandler<KeyEventArgs> refocus = (_, _) =>
        {
            scene.ClearFocus();
            Assert.True(button.Focus());
        };
        if (key == Key.Enter)
            button.KeyDown += refocus;
        else
            button.KeyUp += refocus;
        Assert.True(button.Focus());

        scene.ProcessKeyDown(key, KeyModifiers.None, false);
        scene.ProcessKeyUp(key, KeyModifiers.None, false);

        Assert.Equal(0, clicks);
        Assert.False(button.HasPseudoClass(PseudoClass.Pressed));
        scene.Close();
    }

    [Fact]
    public void ClickCanCloseSceneAndLaterSubscribersStillRun()
    {
        var (scene, _, button) = OpenButtonScene();
        var calls = new List<string>();
        InvalidOperationException? reopenError = null;
        button.Click += (_, _) =>
        {
            calls.Add("first");
            scene.Close();
            reopenError = Assert.Throws<InvalidOperationException>(() => scene.Show());
        };
        button.Click += (_, _) => calls.Add("second");

        Click(scene, new Point(5, 5), MouseButton.Left);

        Assert.Equal(["first", "second"], calls);
        Assert.NotNull(reopenError);
        Assert.False(scene.IsOpen);
    }

    [Fact]
    public void ClickCannotStartNestedPhysicalInput()
    {
        var (scene, _, button) = OpenButtonScene();
        InvalidOperationException? nestedError = null;
        button.Click += (_, _) => nestedError = Assert.Throws<InvalidOperationException>(() =>
            scene.ProcessKeyDown(Key.A, KeyModifiers.None, false));

        Click(scene, new Point(5, 5), MouseButton.Left);

        Assert.NotNull(nestedError);
        scene.Close();
    }

    [Fact]
    public void ClickExceptionKeepsInstanceStopsSubscribersAndDoesNotRollbackInput()
    {
        var (scene, _, button) = OpenButtonScene();
        var error = new InvalidOperationException("click");
        var laterCalls = 0;
        button.Click += (_, _) => throw error;
        button.Click += (_, _) => laterCalls++;
        scene.ProcessPointerPressed(new Point(5, 5), MouseButton.Left, KeyModifiers.None);

        var actual = Assert.Throws<InvalidOperationException>(() =>
            scene.ProcessPointerReleased(new Point(5, 5), MouseButton.Left, KeyModifiers.None));

        Assert.Same(error, actual);
        Assert.Equal(0, laterCalls);
        Assert.False(button.IsPressed);
        Assert.True(button.IsFocused);
        Assert.Same(scene, button.Window);
        scene.Close();
    }

    [Fact]
    public void PointerEnterAndSpaceUseTheSameOverridableActivation()
    {
        var root = new Canvas();
        var button = Place(root, new ActivationButton(), 0, 0, 80, 32);
        var scene = new Window(root);
        var clicks = 0;
        button.Click += (_, _) => clicks++;
        scene.Show();
        scene.PrepareFrame(new Size(100, 100));

        Click(scene, new Point(5, 5), MouseButton.Left);
        scene.ProcessKeyDown(Key.Enter, KeyModifiers.None, false);
        scene.ProcessKeyDown(Key.Enter, KeyModifiers.None, isRepeat: true);
        scene.ProcessKeyUp(Key.Enter, KeyModifiers.None, false);
        scene.ProcessKeyDown(Key.Space, KeyModifiers.None, false);
        scene.ProcessKeyDown(Key.Space, KeyModifiers.None, isRepeat: true);
        Assert.Equal(2, button.Activations);
        scene.ProcessKeyUp(Key.Space, KeyModifiers.None, false);

        Assert.Equal(3, button.Activations);
        Assert.Equal(3, clicks);
        scene.Close();
    }

    private sealed class ActivationButton : Button
    {
        public int Activations { get; private set; }

        protected override void OnClick()
        {
            Activations++;
            base.OnClick();
        }
    }

    private static (Window Scene, Canvas Root, Button Button) OpenButtonScene()
    {
        var root = new Canvas();
        var button = Place(root, new Button(), 0, 0, 80, 32);
        var scene = new Window(root);
        scene.Show();
        scene.PrepareFrame(new Size(100, 100));
        return (scene, root, button);
    }

    private static T Place<T>(
        Canvas parent,
        T child,
        double x,
        double y,
        double width,
        double height)
        where T : UIElement
    {
        child.Width = width;
        child.Height = height;
        Canvas.SetLeft(child, x);
        Canvas.SetTop(child, y);
        parent.Children.Add(child);
        return child;
    }

    private static void Click(Window scene, Point point, MouseButton button)
    {
        scene.ProcessPointerPressed(point, button, KeyModifiers.None);
        scene.ProcessPointerReleased(point, button, KeyModifiers.None);
    }

    private static IReadOnlyList<FillRectangleCommand> GetFills(Window scene)
    {
        scene.Content!.UpdateStyles();
        return scene.CreateDrawCommandList().OfType<FillRectangleCommand>().ToArray();
    }

    private static Image CreateImage(int width, int height) =>
        Image.FromRgba(new byte[checked(width * height * 4)], width, height);

    private static StackPanel CreateImageContent(Image image, string value)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        row.Children.Add(new ImageView
        {
            Source = image,
            Width = 16,
            Height = 16,
            VerticalAlignment = VerticalAlignment.Center
        });
        row.Children.Add(new Text { Content = value, VerticalAlignment = VerticalAlignment.Center });
        return row;
    }

    private static T FindDescendant<T>(Container parent) where T : UIElement =>
        Assert.Single(Descendants(parent).OfType<T>());

    private static IEnumerable<UIElement> Descendants(Container parent)
    {
        foreach (var child in parent.ReadOnlyChildren)
        {
            yield return child;
            if (child is Container nested)
                foreach (var descendant in Descendants(nested))
                    yield return descendant;
        }
    }

    private sealed class StyledContentHost : ContentControl
    {
        internal static readonly Property<bool> ShowContentProperty =
            Property.Register<StyledContentHost, bool>(nameof(ShowContent),
                onChanged: static (host, _, visible) =>
                    host.Content = visible ? new Text { Content = "Old" } : null);

        internal bool ShowContent
        {
            get => GetValue(ShowContentProperty);
            set => SetValue(ShowContentProperty, value);
        }
    }

    private static void AssertCenteredWithinHalfPhysicalPixel(
        double expected,
        double actual,
        double scale) =>
        Assert.InRange(Math.Abs(expected - actual) * scale, 0, 0.5 + 1e-9);
}
