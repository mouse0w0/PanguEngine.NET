using PanguEngine.Client.UI;
using PanguEngine.UI;

namespace PanguEngine.Tests.UI;

[Collection(UIToolkitCollection.Name)]
public sealed class UIToolkitScaleTests
{
    [Fact]
    [UIThreadTest]
    public void SurfaceScaleChangeNotifiesBoundsOnceAcrossMenuSwitches()
    {
        var manager = new UIManager();
        manager.Open(new GameMenu());
        manager.UpdateFrame(new Size(1200, 900), 0);
        var bounds = new List<Rect>();
        using var subscription =
            manager.Surface.Subscribe(Surface.BoundsProperty, (_, args) => bounds.Add(args.NewValue));
        manager.Surface.Scale = 1.5;
        manager.Open(new GameMenu());
        manager.UpdateFrame(new Size(1200, 900), 0);

        Assert.Equal(1.5, manager.Surface.Scale);
        Assert.Equal(new Rect(0, 0, 800, 600), Assert.Single(bounds));
        Assert.Equal(manager.Surface.Bounds, manager.CurrentMenu!.Bounds);
        manager.Destroy();
    }

    [Fact]
    public void DefaultScaleDefaultsToOneAndRejectsInvalidValuesWithoutChangingState()
    {
        var original = UIToolkit.DefaultScale;
        try
        {
            Assert.Equal(1, original);
            UIToolkit.DefaultScale = 1.5;

            Assert.Throws<ArgumentOutOfRangeException>(() => UIToolkit.DefaultScale = double.NaN);
            Assert.Throws<ArgumentOutOfRangeException>(() => UIToolkit.DefaultScale = double.PositiveInfinity);
            Assert.Throws<ArgumentOutOfRangeException>(() => UIToolkit.DefaultScale = 0);
            Assert.Throws<ArgumentOutOfRangeException>(() => UIToolkit.DefaultScale = -1);

            Assert.Equal(1.5, UIToolkit.DefaultScale);
        }
        finally
        {
            UIToolkit.DefaultScale = original;
        }
    }

    [Fact]
    [UIThreadTest]
    public void WindowUsesCurrentDefaultScaleAtConstructionAndOpening()
    {
        var original = UIToolkit.DefaultScale;
        Window? scene = null;
        try
        {
            UIToolkit.DefaultScale = 1.25;
            scene = new Window();
            Assert.Equal(1.25, scene.Scale);

            UIToolkit.DefaultScale = 1.5;
            scene.Show();

            Assert.Equal(1.5, scene.Scale);
        }
        finally
        {
            scene?.Close();
            UIToolkit.DefaultScale = original;
        }
    }

    [Fact]
    [UIThreadTest]
    public void MenuReflowsWhenDefaultSurfaceScaleChanges()
    {
        var original = UIToolkit.DefaultScale;
        var manager = new UIManager();
        try
        {
            UIToolkit.DefaultScale = 1;
            var root = new LayoutNode();
            var scene = new GameMenu(root);
            manager.Open(scene);
            manager.UpdateFrame(new Size(100, 80), 0);
            Assert.Equal(new Size(100, 80), root.LastMeasureConstraint);

            UIToolkit.DefaultScale = 2;
            manager.UpdateFrame(new Size(100, 80), 0);

            Assert.Equal(2, scene.Scale);
            Assert.Equal(new Size(50, 40), root.LastMeasureConstraint);
            Assert.Equal(2, root.MeasureCalls);
        }
        finally
        {
            if (manager.CurrentMenu is not null)
                manager.Close();
            UIToolkit.DefaultScale = original;
        }
    }

    [Fact]
    [UIThreadTest]
    public void ExplicitScaleEqualToCurrentValueStopsFollowingDefaultScale()
    {
        var original = UIToolkit.DefaultScale;
        var manager = new UIManager();
        try
        {
            UIToolkit.DefaultScale = 1;
            manager.Surface.Scale = 1;
            var scene = new GameMenu();
            manager.Open(scene);

            UIToolkit.DefaultScale = 2;
            manager.UpdateFrame(new Size(100, 80), 0);

            Assert.Equal(1, scene.Scale);
        }
        finally
        {
            if (manager.CurrentMenu is not null)
                manager.Close();
            UIToolkit.DefaultScale = original;
        }
    }

    [Fact]
    [UIThreadTest]
    public void FailedExplicitScaleAssignmentDoesNotStopFollowingDefaultScale()
    {
        var original = UIToolkit.DefaultScale;
        Window? scene = null;
        try
        {
            UIToolkit.DefaultScale = 1;
            scene = new Window();
            Assert.Throws<ArgumentOutOfRangeException>(() => scene.Scale = 0);

            UIToolkit.DefaultScale = 2;
            scene.Show();

            Assert.Equal(2, scene.Scale);
        }
        finally
        {
            scene?.Close();
            UIToolkit.DefaultScale = original;
        }
    }

    [Theory]
    [InlineData(null, 2d)]
    [InlineData(1.25, 1.25)]
    [UIThreadTest]
    public void ReopenedWindowUsesTheLatestDefaultUnlessScaleWasExplicit(double? scale, double expected)
    {
        var original = UIToolkit.DefaultScale;
        var window = new Window();
        try
        {
            UIToolkit.DefaultScale = 1;
            if (scale is { } explicitScale)
                window.Scale = explicitScale;
            window.Show();
            window.Close();

            UIToolkit.DefaultScale = 2;
            window.Show();

            Assert.Equal(expected, window.Scale);
        }
        finally
        {
            window.Close();
            UIToolkit.DefaultScale = original;
        }
    }

    private sealed class LayoutNode : UIElement
    {
        internal Size LastMeasureConstraint { get; private set; }
        internal int MeasureCalls { get; private set; }

        protected override Size MeasureCore(Size availableSize)
        {
            LastMeasureConstraint = availableSize;
            MeasureCalls++;
            return availableSize;
        }
    }
}