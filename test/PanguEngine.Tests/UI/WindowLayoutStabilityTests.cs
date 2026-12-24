using PanguEngine.UI;
using PanguEngine.UI.Controls;
using PanguEngine.UI.Drawing;

namespace PanguEngine.Tests.UI;

[Collection(UIToolkitCollection.Name)]
public sealed class WindowLayoutStabilityTests
{
    [Fact]
    [UIThreadTest(loadFont: true)]
    public void HoverTextChangeSettlesBeforeDrawingInSameFrame()
    {
        var label = new Text { Content = "before", IsHitTestVisible = false };
        var root = new Panel { Background = new SolidColorBrush(12, 14, 18) };
        root.Children.Add(label);
        var entered = 0;
        root.PointerEntered += (_, _) =>
        {
            entered++;
            label.Content = "after hover";
        };
        var scene = new Window(root);
        scene.Show();
        try
        {
            scene.ProcessPointerMoved(new Point(10, 10));
            scene.PrepareFrame(new Size(400, 300));

            Assert.Equal("after hover", label.Content);
            Assert.True(root.IsMeasureValid);
            Assert.True(root.IsArrangeValid);
            Assert.Equal(1, entered);
            Assert.Contains(scene.CreateDrawCommandList(), command => command is FillRectangleCommand);
        }
        finally
        {
            scene.Close();
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(15)]
    [UIThreadTest]
    public void FiniteMeasureInvalidationSettles(int invalidations)
    {
        var root = new InvalidatingNode(invalidations);
        var scene = new Window(root);
        scene.Show();
        try
        {
            scene.PrepareFrame(new Size(400, 300));
            Assert.Equal(invalidations + 1, root.Measures);
            Assert.True(root.IsMeasureValid);
            Assert.True(root.IsArrangeValid);
        }
        finally
        {
            scene.Close();
        }
    }

    [Fact]
    [UIThreadTest]
    public void EndlessInvalidationThrowsAfterSixteenPasses()
    {
        var root = new InvalidatingNode(int.MaxValue);
        var scene = new Window(root);
        scene.Show();
        try
        {
            var error = Assert.Throws<InvalidOperationException>(() =>
                scene.PrepareFrame(new Size(400, 300)));
            Assert.Equal(16, root.Measures);
            Assert.Contains(nameof(Window), error.Message);
            Assert.Contains("16", error.Message);
            Assert.Contains("Measure", error.Message);
        }
        finally
        {
            scene.Close();
        }
    }

    [Fact]
    [UIThreadTest]
    public void HoverCanReplaceRootAndScaleBeforeFrameCompletes()
    {
        var root = new Panel();
        var replacement = new Panel();
        var scene = new Window(root);
        root.PointerEntered += (_, _) =>
        {
            scene.Content = replacement;
            scene.Scale = 2;
        };
        scene.Show();
        try
        {
            scene.ProcessPointerMoved(new Point(10, 10));
            scene.PrepareFrame(new Size(400, 300));
            Assert.Same(replacement, scene.Content);
            Assert.True(replacement.IsArrangeValid);
            Assert.Equal(200, replacement.Bounds.Width);
            Assert.Equal(150, replacement.Bounds.Height);
            Assert.Equal(replacement.Bounds, scene.Bounds);
            Assert.True(replacement.IsHovered);
        }
        finally
        {
            scene.Close();
        }
    }

    [Fact]
    [UIThreadTest]
    public void HoverDrivenPositionOscillationStopsAtLimit()
    {
        var root = new Canvas();
        var target = new Panel { Width = 40, Height = 30 };
        root.Children.Add(target);
        var transitions = 0;
        target.PointerEntered += (_, _) =>
        {
            transitions++;
            Canvas.SetLeft(target, 100);
        };
        target.PointerExited += (_, _) =>
        {
            transitions++;
            Canvas.SetLeft(target, 0);
        };
        var scene = new Window(root) { Scale = 1 };
        scene.Show();
        try
        {
            scene.ProcessPointerMoved(new Point(10, 10));
            var error = Assert.Throws<InvalidOperationException>(() =>
                scene.PrepareFrame(new Size(400, 300)));
            Assert.Equal(16, transitions);
            Assert.Contains("16", error.Message);
            Assert.Contains("Style", error.Message);
            Assert.False(target.IsHovered);
            Assert.False(root.IsStyleSubtreeValid);
            Assert.False(root.IsArrangeValid);
        }
        finally
        {
            scene.Close();
        }
    }

    private sealed class InvalidatingNode(int invalidations) : UIElement
    {
        internal int Measures { get; private set; }

        protected override Size MeasureCore(Size availableSize)
        {
            if (Measures++ < invalidations)
                InvalidateMeasure();
            return new Size(40, 30);
        }
    }
}
