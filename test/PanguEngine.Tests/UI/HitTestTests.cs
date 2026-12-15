using PanguEngine.Client.UI;
using PanguEngine.UI;
using PanguEngine.UI.Controls;
using static PanguEngine.Tests.UI.TestThread;

namespace PanguEngine.Tests.UI;

[Collection(UIToolkitCollection.Name)]
public sealed class HitTestTests
{
    [Fact]
    public void PointRequiresFiniteCoordinatesAndUsesValueEquality()
    {
        Assert.Equal(Point.Zero, new Point(0, 0));
        Assert.Equal(new Point(-2, 3), new Point(-2, 3));
        Assert.NotEqual(new Point(-2, 3), new Point(3, -2));

        Assert.Throws<ArgumentOutOfRangeException>(() => new Point(double.NaN, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Point(0, double.PositiveInfinity));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Point(double.NegativeInfinity, 0));
    }

    [Fact]
    public void ContainsUsesTheLastArrangedHalfOpenLocalBounds()
    {
        var node = new TestNode();

        Assert.False(node.Contains(new Point(0, 0)));

        Arrange(node, new Rect(10, 20, 30, 40));
        node.Width = 10;

        Assert.True(node.Contains(new Point(0, 0)));
        Assert.True(node.Contains(new Point(29.999, 39.999)));
        Assert.False(node.Contains(new Point(30, 10)));
        Assert.False(node.Contains(new Point(10, 40)));
        Assert.False(node.Contains(new Point(-0.001, 1)));
    }

    [Fact]
    public void ContainsCoreOverridesNodeGeometryForContainsAndHitTest()
    {
        var node = new TestNode
        {
            ContainsAction = point => point.X == point.Y
        };
        Arrange(node, new Rect(0, 0, 20, 20));

        Assert.True(node.Contains(new Point(5, 5)));
        Assert.False(node.Contains(new Point(5, 6)));
        Assert.Same(node, node.HitTest(new Point(5, 5)));
        Assert.Null(node.HitTest(new Point(5, 6)));
    }

    [Fact]
    public void HitTestReturnsDeepestNodeUsingChildLocalCoordinates()
    {
        var root = new TestParent();
        var child = new TestParent();
        var leaf = new TestNode();
        root.Width = 100;
        root.Height = 100;
        child.Width = 40;
        child.Height = 40;
        leaf.Width = 20;
        leaf.Height = 20;
        root.Add(child);
        child.Add(leaf);

        Arrange(root, new Rect(0, 0, 100, 100));
        Arrange(child, new Rect(20, 30, 40, 40));
        Arrange(leaf, new Rect(5, 6, 20, 20));

        Assert.Same(leaf, root.HitTest(new Point(26, 37)));
        Assert.Same(child, root.HitTest(new Point(55, 65)));
        Assert.Same(root, root.HitTest(new Point(1, 1)));
    }

    [Fact]
    public void PendingLayoutKeepsTheLastArrangedHitUntilTheNextArrangement()
    {
        var behind = new TestNode { Width = 100, Height = 20 };
        var front = new Ellipse { Width = 20, Height = 20 };
        var root = new Canvas { Children = { behind, front } };
        var bounds = new Rect(0, 0, 100, 20);
        var oldPoint = new Point(10, 10);
        var newPoint = new Point(80, 10);
        Arrange(root, bounds);

        Canvas.SetLeft(front, 50);
        Assert.Same(front, root.HitTest(oldPoint));
        front.Width = 40;
        Assert.Same(behind, root.HitTest(new Point(30, 10)));
        Assert.Same(behind, root.HitTest(newPoint));
        root.Measure(bounds.Size);
        Assert.Same(front, root.HitTest(oldPoint));
        Assert.Same(behind, root.HitTest(newPoint));

        root.Arrange(bounds);
        Assert.Same(behind, root.HitTest(oldPoint));
        Assert.Same(front, root.HitTest(newPoint));
    }

    [Fact]
    public void MovingASubtreeBetweenParentsRequiresArrangementInItsNewCoordinates()
    {
        var leaf = new TestNode { Width = 20, Height = 20 };
        var branch = new Canvas { Width = 20, Height = 20, Children = { leaf } };
        var first = new Canvas { Children = { branch } };
        var second = new Canvas();
        var bounds = new Rect(0, 0, 100, 20);
        var point = new Point(10, 10);
        Arrange(first, bounds);
        Arrange(second, bounds);
        Assert.Same(leaf, first.HitTest(point));

        second.Children.Add(branch);
        Assert.Same(first, first.HitTest(point));
        Assert.Same(second, second.HitTest(point));
        Assert.Null(leaf.HitTest(point));

        Arrange(second, bounds);
        Assert.Same(leaf, second.HitTest(point));
    }

    [Fact]
    public void HitTestUsesReverseDrawingOrderAndTracksMoveCommands()
    {
        var root = new TestParent { Width = 100, Height = 100 };
        var first = new TestNode { Width = 20, Height = 20 };
        var second = new TestNode { Width = 20, Height = 20 };
        root.Add(first);
        root.Add(second);
        Arrange(root, new Rect(0, 0, 100, 100));
        Arrange(first, new Rect(10, 10, 20, 20));
        Arrange(second, new Rect(10, 10, 20, 20));

        Assert.Same(second, root.HitTest(new Point(15, 15)));

        second.MoveToBack();

        Assert.Same(first, root.HitTest(new Point(15, 15)));
    }

    [Theory]
    [InlineData(Visibility.Hidden, true)]
    [InlineData(Visibility.Collapsed, true)]
    [InlineData(Visibility.Visible, false)]
    public void HiddenCollapsedAndHitTestInvisibleNodesPruneTheirSubtrees(
        Visibility visibility,
        bool isHitTestVisible)
    {
        var root = new TestParent { Width = 100, Height = 100 };
        var child = new TestParent
        {
            Width = 20,
            Height = 20,
            Visibility = visibility,
            IsHitTestVisible = isHitTestVisible
        };
        var leaf = new TestNode { Width = 10, Height = 10 };
        root.Add(child);
        child.Add(leaf);
        Arrange(root, new Rect(0, 0, 100, 100));
        Arrange(child, new Rect(10, 10, 20, 20));
        Arrange(leaf, new Rect(0, 0, 10, 10));

        Assert.Same(root, root.HitTest(new Point(15, 15)));
    }

    [Fact]
    public void ClipToBoundsOnlyClipsDescendantsAndDefaultsToAllowOverflow()
    {
        var root = new TestParent { Width = 100, Height = 100 };
        var child = new TestNode { Width = 20, Height = 20 };
        root.Add(child);
        Arrange(root, new Rect(0, 0, 100, 100));
        Arrange(child, new Rect(100, 0, 20, 20));

        Assert.Same(child, root.HitTest(new Point(105, 5)));
        Assert.Same(root, root.HitTest(new Point(5, 5)));

        root.ClipToBounds = true;

        Assert.Null(root.HitTest(new Point(105, 5)));
        Assert.Same(root, root.HitTest(new Point(5, 5)));
    }

    [Fact]
    public void SceneHitTestConvertsFromSceneToRootLocalCoordinatesWhileInactive()
    {
        var root = new TestNode { Width = 20, Height = 20 };
        var scene = new Window(root);
        Arrange(root, new Rect(10, 20, 20, 20));

        Assert.Same(root, scene.HitTest(new Point(10, 20)));
        Assert.Same(root, scene.HitTest(new Point(29.999, 39.999)));
        Assert.Null(scene.HitTest(new Point(30, 40)));
    }

    [Fact]
    [UIThreadTest]
    public void CoordinateConversionUsesOwnedSceneAndAllCommittedLayoutOffsets()
    {
        var manager = new UIManager();
        var root = new TestParent();
        var branch = new TestParent();
        var leaf = new TestNode();
        root.Add(branch);
        branch.Add(leaf);
        var scene = new GameMenu(root);

        Assert.Same(scene, leaf.Window);

        manager.Open(scene);
        Arrange(root, new Rect(10, 20, 100, 100));
        Arrange(branch, new Rect(3, 4, 50, 50));
        Arrange(leaf, new Rect(5, 6, 20, 20));

        Assert.Same(scene, leaf.Window);
        Assert.Equal(new Point(1, 2), leaf.WindowToLocal(new Point(19, 32)));
        Assert.Equal(new Point(19, 32), leaf.LocalToWindow(new Point(1, 2)));

        leaf.InvalidateArrange();
        Assert.Equal(new Point(1, 2), leaf.WindowToLocal(new Point(19, 32)));

        manager.Close();

        Assert.Same(scene, leaf.Window);
        Assert.Equal(new Point(1, 2), leaf.WindowToLocal(new Point(19, 32)));
        Assert.Equal(new Point(19, 32), leaf.LocalToWindow(new Point(1, 2)));
    }

    [Fact(Skip = UIThreadTestAttribute.DebugOnly)]
    [UIThreadTest]
    public void CoordinateConversionUsesOpenSceneOwnerThread()
    {
        var root = new TestNode();
        var scene = new Window(root);
        scene.Show();

        var sceneToLocalError = RunOnBackgroundThread(() =>
            Record.Exception(() => root.WindowToLocal(Point.Zero)));
        var localToSceneError = RunOnBackgroundThread(() =>
            Record.Exception(() => root.LocalToWindow(Point.Zero)));

        Assert.IsType<InvalidOperationException>(sceneToLocalError);
        Assert.IsType<InvalidOperationException>(localToSceneError);
        Assert.Equal(Point.Zero, root.WindowToLocal(Point.Zero));
        Assert.Equal(Point.Zero, root.LocalToWindow(Point.Zero));

        scene.Close();

        Assert.Null(RunOnBackgroundThread(() => Record.Exception(() => root.WindowToLocal(Point.Zero))));
        Assert.Null(RunOnBackgroundThread(() => Record.Exception(() => root.LocalToWindow(Point.Zero))));
    }

    [Fact]
    [UIThreadTest]
    public void CoordinateConversionRejectsNonFiniteAccumulation()
    {
        var manager = new UIManager();
        var root = new TestParent();
        var leaf = new TestNode();
        root.Add(leaf);
        manager.Open(new GameMenu(root));
        Arrange(root, new Rect(double.MaxValue, 0, 1, 1));
        Arrange(leaf, new Rect(double.MaxValue, 0, 1, 1));

        Assert.Throws<ArgumentOutOfRangeException>(() => leaf.LocalToWindow(Point.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            leaf.WindowToLocal(new Point(-double.MaxValue, 0)));
    }

    [Fact(Skip = UIThreadTestAttribute.DebugOnly)]
    [UIThreadTest]
    public void ActiveContainsAndHitTestRequireOwnerThread()
    {
        var root = new TestNode { Width = 20, Height = 20 };
        Arrange(root, new Rect(0, 0, 20, 20));
        var scene = new Window(root);
        scene.Show();

        var error = RunOnBackgroundThread(() => Record.Exception(() => root.Contains(new Point(1, 1))));
        var hitTestError = RunOnBackgroundThread(() => Record.Exception(() => root.HitTest(new Point(1, 1))));

        Assert.IsType<InvalidOperationException>(error);
        Assert.IsType<InvalidOperationException>(hitTestError);
        scene.Close();
    }

    [Fact]
    public void InactiveArrangedTreeAllowsBackgroundHitTesting()
    {
        var root = new TestNode { Width = 20, Height = 20 };
        Arrange(root, new Rect(0, 0, 20, 20));

        var result = RunOnBackgroundThread(() => root.HitTest(new Point(1, 1)));

        Assert.Same(root, result);
    }

    private static void Arrange(UIElement node, Rect bounds)
    {
        node.Measure(new Size(bounds.Width, bounds.Height));
        node.Arrange(bounds);
    }

    private sealed class TestNode : UIElement
    {
        internal Func<Point, bool>? ContainsAction { get; init; }

        protected override bool ContainsCore(Point localPoint) =>
            ContainsAction?.Invoke(localPoint) ?? base.ContainsCore(localPoint);
    }

    private sealed class TestParent : Container
    {
        internal void Add(UIElement child) => Children.Add(child);
    }
}