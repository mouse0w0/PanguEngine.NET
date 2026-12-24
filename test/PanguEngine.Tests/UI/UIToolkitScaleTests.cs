using PanguEngine.UI;

namespace PanguEngine.Tests.UI;

[Collection(UIToolkitCollection.Name)]
[UIThreadTest]
public sealed class UIToolkitScaleTests
{
    [Fact]
    [UIThreadTest(false)]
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
    public void WindowUsesCurrentDefaultScaleAtConstructionAndOpening()
    {
        UIToolkit.DefaultScale = 1.25;
        var window = new Window();
        Assert.Equal(1.25, window.Scale);

        UIToolkit.DefaultScale = 1.5;
        window.Show();

        Assert.Equal(1.5, window.Scale);
    }

    [Fact]
    public void WindowReflowsWhenDefaultSurfaceScaleChanges()
    {
        var root = new WindowLayoutProbe();
        var window = new Window(root);
        window.Show();
        window.PrepareFrame(new Size(100, 80));
        Assert.Equal(new Size(100, 80), root.LastMeasureConstraint);

        UIToolkit.DefaultScale = 2;
        window.PrepareFrame(new Size(100, 80));

        Assert.Equal(2, window.Scale);
        Assert.Equal(new Size(50, 40), root.LastMeasureConstraint);
        Assert.Equal(2, root.MeasureCalls);
    }

    [Fact]
    public void ExplicitScaleEqualToCurrentValueStopsFollowingDefaultScale()
    {
        var window = new Window();
        window.Show();
        window.Scale = 1;

        UIToolkit.DefaultScale = 2;
        window.PrepareFrame(new Size(100, 80));

        Assert.Equal(1, window.Scale);
    }

    [Fact]
    public void FailedExplicitScaleAssignmentDoesNotStopFollowingDefaultScale()
    {
        var window = new Window();
        Assert.Throws<ArgumentOutOfRangeException>(() => window.Scale = 0);

        UIToolkit.DefaultScale = 2;
        window.Show();

        Assert.Equal(2, window.Scale);
    }

    [Theory]
    [InlineData(null, 2d)]
    [InlineData(1.25, 1.25)]
    public void ReopenedWindowUsesTheLatestDefaultUnlessScaleWasExplicit(double? scale, double expected)
    {
        var window = new Window();
        if (scale is { } explicitScale)
            window.Scale = explicitScale;
        window.Show();
        window.Close();

        UIToolkit.DefaultScale = 2;
        window.Show();

        Assert.Equal(expected, window.Scale);
    }
}
