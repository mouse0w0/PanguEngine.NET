using System.ComponentModel;
using PanguEngine.ComponentModel;
using PanguEngine.UI;
using PanguEngine.UI.Controls;
using PanguEngine.UI.Styling;
using static PanguEngine.Tests.UI.TestThread;
using Container = PanguEngine.UI.Container;
using PropertyChangedEventArgs = System.ComponentModel.PropertyChangedEventArgs;

namespace PanguEngine.Tests.UI;

[Collection(UIToolkitCollection.Name)]
public sealed class UIElementLayoutTests
{
    [Fact]
    public void ClearingPercentageReferencesNotifiesAfterTheSubtreeHasBeenDetached()
    {
        var root = new Panel();
        var branch = new Panel();
        var child = new Panel();
        root.Children.Add(branch);
        branch.Children.Add(child);
        _ = new Window(root);
        child.SetStyle(UIElement.WidthProperty, Length.Percent(50));
        var size = new Size(200, 80);
        root.Measure(size, size);
        root.Arrange(new Rect(0, 0, size));
        Assert.Equal(100, child.Width);
        using var subscription = child.Subscribe(UIElement.WidthProperty, (_, args) =>
        {
            Assert.True(double.IsNaN(args.NewValue));
            Assert.Null(branch.Parent);
            Assert.Null(child.Window);
            Assert.False(root.IsMeasureValid);
            throw new InvalidOperationException("detached");
        });
        var failure = Assert.Throws<InvalidOperationException>(() => root.Children.Remove(branch));
        Assert.Equal("detached", failure.Message);
        Assert.Empty(root.Children);
        Assert.True(double.IsNaN(child.Width));
    }

    [Fact]
    public void InterruptedReferenceNotificationsCanResumeOnTheNextArrange()
    {
        var node = new Panel();
        node.SetStyle(UIElement.WidthProperty, Length.Percent(50));
        node.SetStyle(UIElement.HeightProperty, Length.Percent(25));
        var changes = 0;
        node.PropertyChanged += (_, args) =>
        {
            if (args.Property == UIElement.WidthProperty || args.Property == UIElement.HeightProperty)
                if (++changes == 1)
                    throw new InvalidOperationException();
        };
        var size = new Size(200, 80);
        node.Measure(size, size);
        var slot = new Rect(0, 0, size);
        Assert.Throws<InvalidOperationException>(() => node.Arrange(slot));
        Assert.Equal(1, changes);
        Assert.False(node.IsArrangeValid);
        node.Arrange(slot);
        Assert.Equal(2, changes);
        Assert.Equal(100, node.Width);
        Assert.Equal(20, node.Height);
        Assert.True(node.IsArrangeValid);
    }

    [Fact]
    public void EqualOverflowBoundsStillRespectAChangedStretchAllocation()
    {
        var panel = new Panel();
        var child = new Panel();
        panel.Children.Add(child);
        child.SetStyle(UIElement.WidthProperty, Length.Percent(50));
        var first = new Size(200, 80);
        var bounds = new Rect(0, 0, 400, 80);
        panel.Measure(Size.Infinite, first);
        panel.Arrange(bounds, first);
        Assert.Equal(100, child.Width);
        panel.Arrange(bounds, new Size(300, 80));
        Assert.Equal(150, child.Width);
        Assert.Equal(bounds, panel.Bounds);
    }

    [Fact]
    public void FinalStretchAllocationUpdatesChildReferencesBeforeStacking()
    {
        var stack = new StackPanel { Orientation = Orientation.Horizontal, Padding = new Thickness(10) };
        var first = new Panel();
        var next = new Panel { Width = 10 };
        stack.Children.Add(first);
        stack.Children.Add(next);
        first.SetStyle(UIElement.WidthProperty, Length.Percent(50));
        stack.Measure(new Size(300, 100), new Size(300, 100));
        Assert.Equal(140, first.DesiredSize.Width);
        stack.Arrange(new Rect(0, 0, 200, 100));
        Assert.Equal(90, first.Width);
        Assert.Equal(100, next.Bounds.X);
        stack.Arrange(new Rect(0, 0, 400, 100));
        Assert.Equal(190, first.Width);
        Assert.Equal(200, next.Bounds.X);
        Assert.True(stack.IsArrangeValid);
    }

    [Fact]
    public void ContentSizedStretchAxisDoesNotBecomeAPercentageReferenceDuringArrange()
    {
        var stack = new StackPanel { Orientation = Orientation.Horizontal };
        var group = new Panel();
        var child = new Panel();
        group.Children.Add(new Panel { Width = 80 });
        group.Children.Add(child);
        stack.Children.Add(group);
        child.SetStyle(UIElement.WidthProperty, Length.Percent(50));
        var size = new Size(300, 100);
        stack.Measure(size, size);
        stack.Arrange(new Rect(0, 0, size));
        Assert.Equal(80, group.Bounds.Width);
        Assert.True(double.IsNaN(child.Width));
    }

    [Fact]
    public void TogglingDockFillChangesTheAvailableStretchSpaceOfTheFinalContainer()
    {
        var dock = new DockPanel { LastChildFill = false };
        var content = new Panel();
        var nested = new Panel();
        content.Children.Add(nested);
        dock.Children.Add(content);
        nested.SetStyle(UIElement.WidthProperty, Length.Percent(50));
        var size = new Size(200, 100);
        dock.Measure(size, size);
        dock.Arrange(new Rect(0, 0, size));
        Assert.True(double.IsNaN(nested.Width));
        dock.LastChildFill = true;
        dock.Measure(size, size);
        dock.Arrange(new Rect(0, 0, size));
        Assert.Equal(100, nested.Width);
    }

    [Fact]
    public void DetachmentInAWidthNotificationStopsPublishingTheOldReference()
    {
        var root = new Panel();
        var child = new Panel();
        root.Children.Add(child);
        child.SetStyle(UIElement.WidthProperty, Length.Percent(50));
        child.SetStyle(UIElement.MarginProperty, new Thickness<Length>(Length.Percent(5)));
        using var subscription = child.Subscribe(UIElement.WidthProperty, (_, args) =>
        {
            if (args.NewValue == 100)
                root.Children.Remove(child);
        });
        var size = new Size(200, 100);
        child.Measure(size, size);
        child.Arrange(new Rect(0, 0, size));
        Assert.Null(child.Parent);
        Assert.True(double.IsNaN(child.Width));
        Assert.Equal(Thickness.Zero, child.Margin);
        Assert.False(child.IsMeasureValid);
    }

    [Fact]
    public void RoundingInvalidationKeepsTheLastReferenceUntilTheElementIsDetached()
    {
        var root = new Panel();
        var child = new Panel();
        root.Children.Add(child);
        var window = new Window(root) { UseLayoutRounding = true };
        var size = new Size(301, 100);
        root.Measure(size, size);
        root.Arrange(new Rect(0, 0, size));
        child.SetStyle(UIElement.WidthProperty, Length.Percent(50));
        Assert.Equal(150.5, child.Width);
        window.UseLayoutRounding = false;
        Assert.Equal(150.5, child.Width);
        root.Measure(size, size);
        root.Arrange(new Rect(0, 0, size));
        Assert.Equal(150.5, child.Bounds.Width);
        root.Children.Remove(child);
        Assert.True(double.IsNaN(child.Width));
    }

    [Fact]
    public void HeightChangesDoNotPublishWidthBasedEdgesAndLimitsUseTheirOwnAxis()
    {
        var panel = new Panel();
        panel.SetStyle(UIElement.WidthProperty, Length.Percent(60));
        panel.SetStyle(UIElement.HeightProperty, Length.Percent(60));
        panel.SetStyle(UIElement.MinWidthProperty, Length.Percent(70));
        panel.SetStyle(UIElement.MaxHeightProperty, Length.Percent(50));
        panel.SetStyle(Region.PaddingProperty, new Thickness<Length>(Length.Percent(5)));
        var values = new List<Thickness>();
        using var subscription = panel.Subscribe(Region.PaddingProperty, (_, args) => values.Add(args.NewValue));
        foreach (var height in new[] { 200, 300 })
        {
            var size = new Size(400, height);
            panel.Measure(Size.Infinite, size);
            panel.Arrange(new Rect(0, 0, size));
            Assert.Equal(new Size(280, height / 2), panel.Bounds.Size);
            Assert.Equal(height * 0.6, panel.Height);
        }

        Assert.Equal(new Thickness(20), Assert.Single(values));
    }

    [Fact]
    public void PercentageTrialsOnlyPublishTheAdoptedRequestAndPreserveReentrantInvalidation()
    {
        var panel = new Panel { MaxWidth = 150 };
        panel.SetStyle(UIElement.WidthProperty, Length.Percent(50));
        var changes = new List<double>();
        using var subscription = panel.Subscribe(UIElement.WidthProperty, (_, args) =>
        {
            changes.Add(args.NewValue);
            if (args.NewValue == 300)
                panel.Height = 30;
        });
        panel.Measure(Size.Infinite, new Size(200, 100));
        Assert.Equal(100, panel.DesiredSize.Width);
        panel.Measure(Size.Infinite, new Size(400, 100));
        Assert.Equal(150, panel.DesiredSize.Width);
        Assert.True(double.IsNaN(panel.Width));
        panel.Arrange(new Rect(0, 0, 400, 100));
        Assert.Equal(200, panel.Width);
        Assert.True(panel.IsMeasureValid);
        panel.Measure(Size.Infinite, new Size(600, 100));
        panel.Arrange(new Rect(0, 0, 600, 100));
        Assert.Equal(150, panel.Bounds.Width);
        Assert.Equal(new double[] { 200, 300 }, changes);
        Assert.False(panel.IsMeasureValid);
    }

    [Fact]
    public void PercentageEdgesUseContainingWidthBeforeMarginAndChildrenUseTheContentBox()
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        var child = new Panel();
        panel.Children.Add(child);
        panel.SetStyle(UIElement.WidthProperty, Length.Percent(50));
        panel.SetStyle(UIElement.MarginProperty, new Thickness<Length>(Length.Percent(5)));
        panel.SetStyle(Region.PaddingProperty,
            new Thickness<Length>(horizontal: Length.Percent(5), vertical: Length.Px(8)));
        child.SetStyle(UIElement.WidthProperty, Length.Percent(50));
        Assert.Equal(new Thickness(0, 8), panel.Padding);
        panel.Measure(Size.Infinite, new Size(400, 200));
        Assert.Equal(240, panel.DesiredSize.Width);
        Assert.Equal(80, child.DesiredSize.Width);
        panel.Arrange(new Rect(0, 0, 400, 200));
        Assert.Equal(new Thickness(20), panel.Margin);
        Assert.Equal(160, panel.ContentBounds.Width);
        Assert.Equal(80, child.Bounds.Width);
        Assert.True(panel.IsArrangeValid);
    }

    [Fact]
    public void EqualPixelReplacementChangesTheInheritedRequest()
    {
        var parent = new Panel();
        var child = new Panel();
        parent.Children.Add(child);
        parent.SetStyle(UIElement.WidthProperty, Length.Percent(50));
        child.SetStyle(UIElement.WidthProperty, StyleKeyword.Inherit);
        parent.Measure(Size.Infinite, new Size(400, 200));
        parent.Arrange(new Rect(0, 0, 400, 200));
        Assert.Equal(100, child.Width);
        var notifications = 0;
        using var subscription = parent.Subscribe(UIElement.WidthProperty, (_, _) => notifications++);
        parent.Width = 200;
        Assert.Equal(0, notifications);
        Assert.Equal(200, child.Width);
        Assert.False(parent.IsMeasureValid);
        parent.Measure(Size.Infinite, new Size(400, 200));
        parent.Arrange(new Rect(0, 0, 400, 200));
        Assert.Equal(200, child.Bounds.Width);
    }

    [Fact]
    public void IndefiniteAndZeroReferencesHaveDifferentMaximums()
    {
        var panel = new Panel { Width = 120 };
        panel.SetStyle(UIElement.MaxWidthProperty, Length.Percent(50));
        panel.Measure(Size.Infinite);
        Assert.Equal(120, panel.DesiredSize.Width);
        panel.Measure(Size.Infinite, Size.Zero);
        Assert.Equal(0, panel.DesiredSize.Width);
        panel.Arrange(Rect.Zero);
        Assert.Equal(0, panel.MaxWidth);
    }

    [Fact]
    public void MeasurePassSubtractsMarginAndAppliesExplicitMaxAndMin()
    {
        var node = new TestNode
        {
            Width = 50,
            MinWidth = 60,
            MaxWidth = 40,
            MinHeight = 10,
            MaxHeight = 25,
            Margin = new Thickness(2, 3, 4, 5),
            CoreDesiredSize = new Size(5, 50)
        };

        node.Measure(new Size(100, 80));

        Assert.Equal(new Size(50, 25), node.LastMeasureConstraint);
        Assert.Equal(new Size(66, 33), node.DesiredSize);
        Assert.True(node.IsMeasureValid);
        Assert.False(node.IsArrangeValid);
    }

    [Fact]
    public void DesiredSizeIncludesMarginAndMayExceedAvailableSize()
    {
        var node = new TestNode
        {
            Margin = new Thickness(2),
            CoreDesiredSize = new Size(100, 50)
        };

        node.Measure(new Size(10, 10));

        Assert.Equal(new Size(6, 6), node.LastMeasureConstraint);
        Assert.Equal(new Size(104, 54), node.DesiredSize);
    }

    [Fact]
    public void MeasureCachesEqualConstraintsAndInvalidatesArrange()
    {
        var node = new TestNode { CoreDesiredSize = new Size(10, 10) };
        node.Measure(new Size(100, 100));
        node.Arrange(new Rect(0, 0, 20, 20));

        node.Measure(new Size(100, 100));
        Assert.Equal(1, node.MeasureCoreCalls);
        Assert.True(node.IsArrangeValid);

        node.Measure(new Size(80, 100));
        Assert.Equal(2, node.MeasureCoreCalls);
        Assert.True(node.IsMeasureValid);
        Assert.False(node.IsArrangeValid);
    }

    [Fact]
    public void ScaleChangeRecomputesLayoutAfterRecursiveInvalidation()
    {
        var node = new TestNode { CoreDesiredSize = new Size(10.1, 5.1) };
        var scene = new Window(node) { Scale = 1 };

        node.Measure(new Size(100, 100));
        node.Arrange(new Rect(0, 0, 100, 100));
        scene.Scale = 2;
        node.Measure(new Size(100, 100));
        node.Arrange(new Rect(0, 0, 100, 100));

        Assert.Equal(2, node.MeasureCoreCalls);
        Assert.Equal(2, node.ArrangeCoreCalls);
    }

    [Fact]
    public void ScaleChangeInvalidatesLayoutWhenRoundingIsDisabled()
    {
        var node = new TestNode
        {
            CoreDesiredSize = new Size(10.1, 5.1)
        };
        var scene = new Window(node) { Scale = 1, UseLayoutRounding = false };

        node.Measure(new Size(100, 100));
        node.Arrange(new Rect(0, 0, 100, 100));
        scene.Scale = 2;
        node.Measure(new Size(100, 100));
        node.Arrange(new Rect(0, 0, 100, 100));

        Assert.Equal(2, node.MeasureCoreCalls);
        Assert.Equal(2, node.ArrangeCoreCalls);
    }

    [Fact]
    public void DetachedNodeUsesScaleOneLayoutRoundingByDefault()
    {
        var node = new TestNode
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            CoreDesiredSize = new Size(10.25, 5.25)
        };

        node.Measure(new Size(100, 100));
        node.Arrange(new Rect(0.5, 1.5, 100, 100));

        Assert.Equal(new Size(11, 6), node.DesiredSize);
        Assert.Equal(new Rect(0, 2, 11, 6), node.Bounds);
    }

    [Fact]
    public void DisabledLayoutRoundingPreservesFractionalLayoutValues()
    {
        var node = new TestNode
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            CoreDesiredSize = new Size(10.25, 5.25)
        };
        _ = new Window(node) { UseLayoutRounding = false };

        node.Measure(new Size(100, 100));
        node.Arrange(new Rect(0.5, 1.5, 100, 100));

        Assert.Equal(new Size(10.25, 5.25), node.DesiredSize);
        Assert.Equal(new Rect(0.5, 1.5, 10.25, 5.25), node.Bounds);
    }

    [Fact]
    public void MeasureRoundsMarginAndDesiredSizeWithoutChangingPreciseContentSize()
    {
        var node = new TestNode
        {
            Margin = new Thickness(0.4),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            CoreDesiredSize = new Size(10.1, 5.1)
        };
        _ = new Window(node) { Scale = 1.25 };

        node.Measure(new Size(20, 20));
        node.Arrange(new Rect(0, 0, 20, 20));

        Assert.Equal(20, node.LastMeasureConstraint.Width, 12);
        Assert.Equal(20, node.LastMeasureConstraint.Height, 12);
        Assert.Equal(10.4, node.DesiredSize.Width, 12);
        Assert.Equal(5.6, node.DesiredSize.Height, 12);
        Assert.Equal(new Rect(0, 0, 10.4, 5.6), node.Bounds);
        Assert.Equal(new Size(10.4, 5.6), node.LastArrangeSize);
    }

    [Fact]
    public void ArrangeRoundsOriginAndRoundsSizeUp()
    {
        var node = new TestNode
        {
            Width = 2.2,
            Height = 0.1,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top
        };
        _ = new Window(node) { Scale = 2 };
        node.Measure(new Size(10, 10));

        node.Arrange(new Rect(0.25, -0.25, 10, 10));

        Assert.Equal(new Rect(0, 0, 2.5, 0.5), node.Bounds);
        Assert.Equal(new Size(2.5, 0.5), node.LastArrangeSize);
    }

    [Fact]
    public void ArrangeRejectsMeasureInvalidatedByScaleChange()
    {
        var node = new TestNode { CoreDesiredSize = new Size(10.1, 5.1) };
        var scene = new Window(node) { Scale = 1 };
        node.Measure(new Size(100, 100));
        scene.Scale = 2;

        Assert.Throws<InvalidOperationException>(() =>
            node.Arrange(new Rect(0, 0, 100, 100)));
        Assert.False(node.IsArrangeValid);

        node.Measure(new Size(100, 100));
        node.Arrange(new Rect(0, 0, 100, 100));

        Assert.True(node.IsArrangeValid);
    }

    [Fact]
    public void CollapsedLayoutRevalidatesAfterScaleChangeWithoutCallingCore()
    {
        var node = new TestNode { Visibility = Visibility.Collapsed };
        var scene = new Window(node) { Scale = 1 };

        node.Measure(new Size(100, 100));
        node.Arrange(new Rect(0, 0, 100, 100));
        scene.Scale = 2;
        node.Measure(new Size(100, 100));
        node.Arrange(new Rect(0, 0, 100, 100));
        node.Measure(new Size(100, 100));
        node.Arrange(new Rect(0, 0, 100, 100));

        Assert.Equal(0, node.MeasureCoreCalls);
        Assert.Equal(0, node.ArrangeCoreCalls);
        Assert.Equal(Size.Zero, node.DesiredSize);
        Assert.Equal(Rect.Zero, node.Bounds);
    }

    [Fact]
    public void ArrangeRequiresValidMeasureAndCachesEqualRect()
    {
        var node = new TestNode { CoreDesiredSize = new Size(10, 10) };
        var finalRect = new Rect(2, 3, 20, 30);

        Assert.Throws<InvalidOperationException>(() => node.Arrange(finalRect));
        Assert.Equal(0, node.ArrangeCoreCalls);

        node.Measure(new Size(100, 100));
        node.Arrange(finalRect);
        node.Arrange(finalRect);

        Assert.Equal(1, node.ArrangeCoreCalls);
        Assert.True(node.IsArrangeValid);
    }

    [Fact]
    public void BoundsNotifyOnlyWhenTheArrangedRectangleChanges()
    {
        var node = new TestNode();
        var changes = new List<(Rect, Rect)>();
        using var subscription = node.Subscribe(UIElement.BoundsProperty, (_, args) =>
            changes.Add((args.OldValue, args.NewValue)));
        var first = new Rect(1, 2, 20, 30);
        var moved = new Rect(5, 2, 20, 30);
        var resized = new Rect(5, 2, 25, 30);

        node.Measure(new Size(100, 100));
        node.Arrange(first);
        node.Arrange(new Rect(1.1, 2, 20, 30));
        node.Arrange(moved);
        node.Arrange(resized);

        Assert.Equal(new[] { (Rect.Zero, first), (first, moved), (moved, resized) }, changes);
    }

    [Fact]
    public void BoundsNotificationCanInvalidateTheCommittedArrangement()
    {
        var node = new TestNode();
        using var subscription = node.Subscribe(UIElement.BoundsProperty, (_, args) =>
        {
            Assert.True(node.IsArrangeValid);
            Assert.Equal(args.NewValue, node.Bounds);
            Assert.Same(node, node.HitTest(Point.Zero));
            node.InvalidateArrange();
        });

        ValidateLayout(node);
        Assert.False(node.IsArrangeValid);
        Assert.Same(node, node.HitTest(Point.Zero));

        node.Arrange(node.Bounds);
        Assert.True(node.IsArrangeValid);
    }

    [Theory]
    [InlineData(HorizontalAlignment.Left, 12)]
    [InlineData(HorizontalAlignment.Center, 47)]
    [InlineData(HorizontalAlignment.Right, 82)]
    public void ArrangeComputesHorizontalNonStretchBounds(
        HorizontalAlignment alignment,
        double expectedX)
    {
        var node = new TestNode
        {
            HorizontalAlignment = alignment,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(2, 3, 8, 7),
            CoreDesiredSize = new Size(20, 10)
        };
        node.Measure(new Size(100, 100));

        node.Arrange(new Rect(10, 20, 100, 50));

        Assert.Equal(new Rect(expectedX, 23, 20, 10), node.Bounds);
        Assert.Equal(new Size(20, 10), node.LastArrangeSize);
    }

    [Theory]
    [InlineData(VerticalAlignment.Top, 23)]
    [InlineData(VerticalAlignment.Center, 38)]
    [InlineData(VerticalAlignment.Bottom, 53)]
    public void ArrangeComputesVerticalNonStretchBounds(
        VerticalAlignment alignment,
        double expectedY)
    {
        var node = new TestNode
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = alignment,
            Margin = new Thickness(2, 3, 8, 7),
            CoreDesiredSize = new Size(20, 10)
        };
        node.Measure(new Size(100, 100));

        node.Arrange(new Rect(10, 20, 100, 50));

        Assert.Equal(new Rect(12, expectedY, 20, 10), node.Bounds);
    }

    [Fact]
    public void ArrangeStretchesAutoSizeInsideMargin()
    {
        var node = new TestNode
        {
            Margin = new Thickness(2, 3, 8, 7),
            CoreDesiredSize = new Size(20, 10)
        };
        node.Measure(new Size(100, 100));

        node.Arrange(new Rect(10, 20, 100, 50));

        Assert.Equal(new Rect(12, 23, 90, 40), node.Bounds);
        Assert.Equal(new Size(90, 40), node.LastArrangeSize);
    }

    [Fact]
    public void ExplicitSizeOverridesStretchAndMaxUsesCenteredFallback()
    {
        var explicitNode = new TestNode
        {
            Width = 20,
            Height = 10,
            CoreDesiredSize = new Size(5, 5)
        };
        explicitNode.Measure(new Size(100, 50));
        explicitNode.Arrange(new Rect(0, 0, 100, 50));

        Assert.Equal(new Rect(40, 20, 20, 10), explicitNode.Bounds);

        var maxNode = new TestNode
        {
            MaxWidth = 30,
            MaxHeight = 20,
            CoreDesiredSize = new Size(5, 5)
        };
        maxNode.Measure(new Size(100, 50));
        maxNode.Arrange(new Rect(0, 0, 100, 50));

        Assert.Equal(new Rect(35, 15, 30, 20), maxNode.Bounds);
    }

    [Fact]
    public void ArrangeUsesTheSameOffsetsWhenContentOverflowsTheSlot()
    {
        var node = new TestNode
        {
            MinWidth = 30,
            MinHeight = 20,
            CoreDesiredSize = Size.Zero
        };
        node.Measure(new Size(10, 10));

        node.Arrange(new Rect(5, 7, 10, 10));

        Assert.Equal(new Rect(-5, 2, 30, 20), node.Bounds);
    }

    [Fact]
    public void ZeroSlotsAndPositiveInfinityMeasureConstraintsAreDeterministic()
    {
        var infiniteNode = new TestNode
        {
            Margin = new Thickness(2),
            CoreDesiredSize = Size.Zero
        };

        infiniteNode.Measure(Size.Infinite);
        Assert.Equal(Size.Infinite, infiniteNode.LastMeasureConstraint);
        Assert.Equal(new Size(4, 4), infiniteNode.DesiredSize);

        var overflowNode = new TestNode
        {
            Margin = new Thickness(double.MaxValue),
            CoreDesiredSize = Size.Zero
        };
        Assert.Throws<InvalidOperationException>(() =>
            overflowNode.Measure(new Size(double.MaxValue, double.MaxValue)));
        Assert.False(overflowNode.IsMeasureValid);

        var zeroNode = new TestNode { CoreDesiredSize = Size.Zero };
        zeroNode.Measure(Size.Zero);
        zeroNode.Arrange(Rect.Zero);

        Assert.Equal(Size.Zero, zeroNode.LastMeasureConstraint);
        Assert.Equal(Rect.Zero, zeroNode.Bounds);
    }

    [Fact]
    public void InvalidCoreResultDoesNotValidateThePass()
    {
        var infiniteResult = new TestNode { CoreDesiredSize = Size.Infinite };
        Assert.Throws<InvalidOperationException>(() =>
            infiniteResult.Measure(Size.Infinite));
        Assert.False(infiniteResult.IsMeasureValid);
    }

    [Fact]
    public void CoreExceptionsPropagateWithoutCommittingThePass()
    {
        var measureException = new InvalidOperationException("measure failed");
        var measureNode = new TestNode { MeasureException = measureException };

        var actualMeasureException = Assert.Throws<InvalidOperationException>(() =>
            measureNode.Measure(new Size(100, 100)));
        Assert.Same(measureException, actualMeasureException);
        Assert.Equal(Size.Zero, measureNode.DesiredSize);
        Assert.False(measureNode.IsMeasureValid);

        var arrangeException = new InvalidOperationException("arrange failed");
        var arrangeNode = new TestNode();
        ValidateLayout(arrangeNode);
        var committed = arrangeNode.Bounds;
        var notified = false;
        using var subscription = arrangeNode.Subscribe(UIElement.BoundsProperty, (_, _) => notified = true);
        arrangeNode.ArrangeException = arrangeException;

        var actualArrangeException = Assert.Throws<InvalidOperationException>(() =>
            arrangeNode.Arrange(new Rect(1, 2, 20, 30)));
        Assert.Same(arrangeException, actualArrangeException);
        Assert.False(notified);
        Assert.Equal(committed, arrangeNode.Bounds);
        Assert.False(arrangeNode.IsArrangeValid);
    }

    [Fact]
    public void CoreInvalidationIsNotOverwrittenByPassCompletion()
    {
        var measureNode = new TestNode { CoreDesiredSize = new Size(10, 10) };
        measureNode.MeasureAction = measureNode.InvalidateMeasure;

        measureNode.Measure(new Size(100, 100));

        Assert.Equal(Size.Zero, measureNode.DesiredSize);
        Assert.False(measureNode.IsMeasureValid);
        Assert.False(measureNode.IsArrangeValid);

        var arrangeNode = new TestNode();
        ValidateLayout(arrangeNode);
        var committed = arrangeNode.Bounds;
        arrangeNode.ArrangeAction = arrangeNode.InvalidateArrange;
        var notified = false;
        using var subscription = arrangeNode.Subscribe(UIElement.BoundsProperty, (_, _) => notified = true);

        arrangeNode.Arrange(new Rect(1, 2, 20, 30));

        Assert.False(notified);
        Assert.Equal(committed, arrangeNode.Bounds);
        Assert.True(arrangeNode.IsMeasureValid);
        Assert.False(arrangeNode.IsArrangeValid);

        var measureInvalidatedArrangeNode = new TestNode
        {
            CoreDesiredSize = new Size(10, 10)
        };
        measureInvalidatedArrangeNode.Measure(new Size(100, 100));
        measureInvalidatedArrangeNode.ArrangeAction = measureInvalidatedArrangeNode.InvalidateMeasure;

        measureInvalidatedArrangeNode.Arrange(new Rect(1, 2, 20, 30));

        Assert.Equal(Rect.Zero, measureInvalidatedArrangeNode.Bounds);
        Assert.False(measureInvalidatedArrangeNode.IsMeasureValid);
        Assert.False(measureInvalidatedArrangeNode.IsArrangeValid);
    }

    [Fact]
    public void ReentrantMeasureDoesNotAllowAnOlderArrangePassToCommit()
    {
        var node = new TestNode { CoreDesiredSize = new Size(10, 10) };
        node.Measure(new Size(100, 100));
        node.ArrangeAction = () =>
        {
            node.ArrangeAction = null;
            node.CoreDesiredSize = new Size(5, 5);
            node.Measure(new Size(50, 50));
        };

        node.Arrange(new Rect(1, 2, 20, 30));

        Assert.Equal(new Size(5, 5), node.DesiredSize);
        Assert.Equal(Rect.Zero, node.Bounds);
        Assert.True(node.IsMeasureValid);
        Assert.False(node.IsArrangeValid);
    }

    [Fact]
    public void InvalidateMeasurePropagatesMeasureAndArrangeToAllAncestors()
    {
        var root = new TestParent();
        var middle = new TestParent();
        var child = new TestNode();
        root.Add(middle);
        middle.Add(child);
        ValidateLayout(root);
        ValidateLayout(middle);
        ValidateLayout(child);

        child.InvalidateMeasure();

        Assert.False(child.IsMeasureValid);
        Assert.False(child.IsArrangeValid);
        Assert.False(middle.IsMeasureValid);
        Assert.False(middle.IsArrangeValid);
        Assert.False(root.IsMeasureValid);
        Assert.False(root.IsArrangeValid);
    }

    [Fact]
    public void InvalidateArrangePropagatesArrangeOnlyToAllAncestors()
    {
        var root = new TestParent();
        var middle = new TestParent();
        var child = new TestNode();
        root.Add(middle);
        middle.Add(child);
        ValidateLayout(root);
        ValidateLayout(middle);
        ValidateLayout(child);

        child.InvalidateArrange();

        Assert.True(child.IsMeasureValid);
        Assert.False(child.IsArrangeValid);
        Assert.True(middle.IsMeasureValid);
        Assert.False(middle.IsArrangeValid);
        Assert.True(root.IsMeasureValid);
        Assert.False(root.IsArrangeValid);
    }

    [Fact]
    public void RepeatedInvalidationIsIdempotent()
    {
        var root = new TestParent();
        var child = new TestNode();
        root.Add(child);
        ValidateLayout(root);
        ValidateLayout(child);

        child.InvalidateMeasure();
        child.InvalidateMeasure();
        child.InvalidateArrange();

        Assert.False(child.IsMeasureValid);
        Assert.False(child.IsArrangeValid);
        Assert.False(root.IsMeasureValid);
        Assert.False(root.IsArrangeValid);
    }

    [Fact]
    public void TreeStructureHookInvalidatesTheVisitedAncestors()
    {
        var root = new TestParent();
        var parent = new TestParent();
        root.Add(parent);
        ValidateLayout(root);
        ValidateLayout(parent);

        parent.Add(new TestNode());

        Assert.False(parent.IsMeasureValid);
        Assert.False(parent.IsArrangeValid);
        Assert.False(root.IsMeasureValid);
        Assert.False(root.IsArrangeValid);
    }

    [Fact]
    public void PropertyMetadataConnectsMeasureArrangeAndIgnoresRender()
    {
        var node = new TestNode { CoreDesiredSize = new Size(10, 10) };
        ValidateLayout(node);

        node.HorizontalAlignment = HorizontalAlignment.Left;
        Assert.True(node.IsMeasureValid);
        Assert.False(node.IsArrangeValid);

        node.Arrange(new Rect(0, 0, 20, 20));
        node.RenderOnlyValue = 1;
        Assert.True(node.IsMeasureValid);
        Assert.True(node.IsArrangeValid);

        var observedMeasureValid = true;
        node.PropertyChanged += (_, args) =>
        {
            if (ReferenceEquals(args.Property, UIElement.WidthProperty))
                observedMeasureValid = node.IsMeasureValid;
        };
        node.Width = 12;

        Assert.False(observedMeasureValid);
        Assert.False(node.IsMeasureValid);
        Assert.False(node.IsArrangeValid);
    }

    [Fact]
    public void HiddenParticipatesInTheSameLayoutAsVisible()
    {
        var visible = new TestNode
        {
            CoreDesiredSize = new Size(20, 10),
            Margin = new Thickness(2)
        };
        var hidden = new TestNode
        {
            Visibility = Visibility.Hidden,
            CoreDesiredSize = visible.CoreDesiredSize,
            Margin = visible.Margin
        };

        visible.Measure(new Size(100, 80));
        hidden.Measure(new Size(100, 80));
        visible.Arrange(new Rect(5, 7, 60, 40));
        hidden.Arrange(new Rect(5, 7, 60, 40));

        Assert.Equal(visible.DesiredSize, hidden.DesiredSize);
        Assert.Equal(visible.Bounds, hidden.Bounds);
        Assert.Equal(1, hidden.MeasureCoreCalls);
        Assert.Equal(1, hidden.ArrangeCoreCalls);
    }

    [Fact]
    public void CollapsedCommitsZeroLayoutWithoutCallingCoreMethods()
    {
        var node = new TestNode
        {
            CoreDesiredSize = new Size(20, 10),
            Margin = new Thickness(4)
        };
        node.Measure(new Size(100, 80));
        node.Arrange(new Rect(5, 7, 60, 40));
        var committed = node.Bounds;
        var changes = new List<(Rect, Rect)>();
        using var subscription = node.Subscribe(UIElement.BoundsProperty, (_, args) =>
            changes.Add((args.OldValue, args.NewValue)));

        node.Visibility = Visibility.Collapsed;
        Assert.False(node.IsMeasureValid);
        Assert.False(node.IsArrangeValid);

        node.Measure(new Size(100, 80));
        Assert.Equal(Size.Zero, node.DesiredSize);
        Assert.Equal(committed, node.Bounds);
        Assert.True(node.IsMeasureValid);
        Assert.False(node.IsArrangeValid);
        Assert.Equal(1, node.MeasureCoreCalls);

        node.Arrange(new Rect(5, 7, 60, 40));
        Assert.Equal(new[] { (committed, Rect.Zero) }, changes);
        Assert.Equal(Rect.Zero, node.Bounds);
        Assert.True(node.IsArrangeValid);
        Assert.Equal(1, node.ArrangeCoreCalls);
    }

    [Fact]
    public void VisibilityChangesInvalidateNodeAndAncestorsThroughPropertyPaths()
    {
        var root = new TestParent();
        var child = new TestNode { CoreDesiredSize = new Size(10, 10) };
        root.Add(child);
        ValidateLayout(root);
        ValidateLayout(child);

        child.Visibility = Visibility.Hidden;

        Assert.False(child.IsMeasureValid);
        Assert.False(child.IsArrangeValid);
        Assert.False(root.IsMeasureValid);
        Assert.False(root.IsArrangeValid);

        ValidateLayout(root);
        ValidateLayout(child);
        var source = new LayoutSource { Visibility = Visibility.Collapsed };
        child.Bind(UIElement.VisibilityProperty, source, item => item.Visibility);

        Assert.Equal(Visibility.Collapsed, child.Visibility);
        Assert.False(child.IsMeasureValid);
        Assert.False(root.IsMeasureValid);
    }

    [Fact]
    public void VisibilityClearBindingUpdateAndUnbindUseThePropertyPipeline()
    {
        var root = new TestParent();
        var child = new TestNode
        {
            Visibility = Visibility.Hidden,
            CoreDesiredSize = new Size(10, 10)
        };
        root.Add(child);
        ValidateLayout(root);
        ValidateLayout(child);

        child.ClearValue(UIElement.VisibilityProperty);

        Assert.Equal(Visibility.Visible, child.Visibility);
        Assert.False(child.IsMeasureValid);
        Assert.False(root.IsMeasureValid);

        ValidateLayout(root);
        ValidateLayout(child);
        var source = new LayoutSource { Visibility = Visibility.Hidden };
        child.Bind(UIElement.VisibilityProperty, source, item => item.Visibility);
        Assert.Equal(Visibility.Hidden, child.Visibility);
        Assert.False(child.IsMeasureValid);

        ValidateLayout(root);
        ValidateLayout(child);
        source.Visibility = Visibility.Collapsed;
        Assert.Equal(Visibility.Collapsed, child.Visibility);
        Assert.False(child.IsMeasureValid);
        Assert.False(root.IsMeasureValid);

        ValidateLayout(root);
        ValidateLayout(child);
        child.Unbind(UIElement.VisibilityProperty);
        source.Visibility = Visibility.Visible;

        Assert.False(child.IsBound(UIElement.VisibilityProperty));
        Assert.Equal(Visibility.Collapsed, child.Visibility);
        Assert.True(child.IsMeasureValid);
        Assert.True(child.IsArrangeValid);
    }

    [Fact(Skip = UIThreadTestAttribute.DebugOnly)]
    [UIThreadTest]
    public void ActiveVisibilityMutationRejectsWrongThreadWithoutPartialState()
    {
        var node = new TestNode { CoreDesiredSize = new Size(10, 10) };
        var scene = new Window(node);
        ValidateLayout(node);
        scene.Show();

        var setterError = RunOnBackgroundThread(() =>
            Record.Exception(() => node.Visibility = Visibility.Hidden));
        var source = new LayoutSource { Visibility = Visibility.Collapsed };
        var bindingError = RunOnBackgroundThread(() =>
            Record.Exception(() =>
                node.Bind(UIElement.VisibilityProperty, source, item => item.Visibility)));

        Assert.IsType<InvalidOperationException>(setterError);
        Assert.IsType<InvalidOperationException>(bindingError);
        Assert.Equal(Visibility.Visible, node.Visibility);
        Assert.False(node.IsBound(UIElement.VisibilityProperty));
        Assert.True(node.IsMeasureValid);
        Assert.True(node.IsArrangeValid);
        scene.Close();
    }

    [Fact]
    public void LayoutPropertySetClearAndBindingUseTheSameInvalidationPath()
    {
        var node = new TestNode { Width = 10, CoreDesiredSize = new Size(5, 5) };
        ValidateLayout(node);

        node.ClearValue(UIElement.WidthProperty);
        Assert.False(node.IsMeasureValid);
        Assert.True(double.IsNaN(node.Width));

        ValidateLayout(node);
        var source = new LayoutSource { Width = 20 };
        node.Bind(UIElement.WidthProperty, source, item => item.Width);
        Assert.False(node.IsMeasureValid);
        Assert.Equal(20, node.Width);

        ValidateLayout(node);
        source.Width = 30;
        Assert.False(node.IsMeasureValid);
        Assert.Equal(30, node.Width);

        ValidateLayout(node);
        node.Unbind(UIElement.WidthProperty);
        Assert.True(node.IsMeasureValid);
        Assert.Equal(30, node.Width);
    }

    [Fact]
    public void InactiveNodesAllowBackgroundLayoutOperations()
    {
        var node = RunOnBackgroundThread(() =>
        {
            var created = new TestNode
            {
                Width = 20,
                CoreDesiredSize = new Size(10, 10)
            };
            created.Measure(new Size(100, 100));
            created.Arrange(new Rect(1, 2, 20, 30));
            created.InvalidateArrange();
            return created;
        });

        Assert.Equal(20, node.Width);
        Assert.True(node.IsMeasureValid);
        Assert.False(node.IsArrangeValid);
    }

    [Fact(Skip = UIThreadTestAttribute.DebugOnly)]
    [UIThreadTest]
    public void ActiveNodesRejectWrongThreadLayoutMutationWithoutPartialState()
    {
        var node = new TestNode { Width = 10, CoreDesiredSize = new Size(5, 5) };
        var scene = new Window(node);
        ValidateLayout(node);
        scene.Show();

        var setError = RunOnBackgroundThread(() =>
            Record.Exception(() => node.Width = 20));
        Assert.IsType<InvalidOperationException>(setError);
        Assert.Equal(10, node.Width);
        Assert.True(node.IsMeasureValid);
        Assert.True(node.IsArrangeValid);

        var invalidateError = RunOnBackgroundThread(() =>
            Record.Exception(node.InvalidateMeasure));
        Assert.IsType<InvalidOperationException>(invalidateError);
        Assert.True(node.IsMeasureValid);
        Assert.True(node.IsArrangeValid);

        var measureError = RunOnBackgroundThread(() =>
            Record.Exception(() => node.Measure(new Size(100, 100))));
        var arrangeError = RunOnBackgroundThread(() =>
            Record.Exception(() => node.Arrange(new Rect(0, 0, 100, 100))));
        Assert.IsType<InvalidOperationException>(measureError);
        Assert.IsType<InvalidOperationException>(arrangeError);
        Assert.True(node.IsMeasureValid);
        Assert.True(node.IsArrangeValid);

        var source = new LayoutSource { Width = 30 };
        var bindError = RunOnBackgroundThread(() =>
            Record.Exception(() => node.Bind(UIElement.WidthProperty, source, item => item.Width)));
        Assert.IsType<InvalidOperationException>(bindError);
        Assert.False(node.IsBound(UIElement.WidthProperty));
        Assert.Equal(10, node.Width);

        var twoWaySource = new LayoutSource { Width = node.Width };
        node.BindTwoWay(UIElement.WidthProperty, twoWaySource, item => item.Width);
        var equalSetError = RunOnBackgroundThread(() =>
            Record.Exception(() => node.SetValue(UIElement.WidthProperty, node.Width)));
        Assert.IsType<InvalidOperationException>(equalSetError);

        var clearError = RunOnBackgroundThread(() =>
            Record.Exception(() => node.ClearValue(UIElement.WidthProperty)));
        var unbindError = RunOnBackgroundThread(() =>
            Record.Exception(() => node.Unbind(UIElement.WidthProperty)));
        var bindingWriteError = RunOnBackgroundThread(() =>
            Record.Exception(() => twoWaySource.Width = 20));
        Assert.IsType<InvalidOperationException>(clearError);
        Assert.IsType<InvalidOperationException>(unbindError);
        Assert.IsType<InvalidOperationException>(bindingWriteError);
        Assert.Equal(10, node.Width);
        Assert.True(node.IsBound(UIElement.WidthProperty));
        Assert.True(node.IsMeasureValid);
        Assert.True(node.IsArrangeValid);
        scene.Close();
    }

    [Fact(Skip = UIThreadTestAttribute.DebugOnly)]
    [UIThreadTest]
    public void BindingRechecksLayoutAccessAfterInitialSourceEvaluation()
    {
        var node = new TestNode { Width = 10, CoreDesiredSize = new Size(5, 5) };
        var scene = new Window(node);
        ValidateLayout(node);
        using var evaluated = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var source = new LayoutSource
        {
            Width = 20,
            WidthReadAction = () =>
            {
                evaluated.Set();
                release.Wait();
            }
        };

        Exception? actual = null;
        var background = new Thread(() =>
        {
            try
            {
                actual = Record.Exception(() =>
                    node.Bind(UIElement.WidthProperty, source, item => item.Width));
            }
            finally
            {
                evaluated.Set();
            }
        });
        background.Start();
        evaluated.Wait();
        try
        {
            scene.Show();
        }
        finally
        {
            release.Set();
            background.Join();
        }

        Assert.IsType<InvalidOperationException>(actual);
        Assert.Equal(10, node.Width);
        Assert.False(node.IsBound(UIElement.WidthProperty));
        Assert.True(node.IsMeasureValid);
        Assert.True(node.IsArrangeValid);
        Assert.Same(scene, node.Window);
        scene.Close();
    }

    private static void ValidateLayout(UIElement node)
    {
        node.Measure(new Size(100, 100));
        node.Arrange(new Rect(0, 0, 100, 100));
    }

    private sealed class TestNode : UIElement
    {
        internal static readonly Property<int> RenderOnlyProperty =
            Property.Register<TestNode, int>(
                nameof(RenderOnlyValue));

        internal Size CoreDesiredSize { get; set; }
        internal Size LastMeasureConstraint { get; private set; }
        internal Size LastArrangeSize { get; private set; }
        internal int MeasureCoreCalls { get; private set; }
        internal int ArrangeCoreCalls { get; private set; }
        internal Exception? MeasureException { get; set; }
        internal Exception? ArrangeException { get; set; }
        internal Action? MeasureAction { get; set; }
        internal Action? ArrangeAction { get; set; }

        internal int RenderOnlyValue
        {
            get => GetValue(RenderOnlyProperty);
            set => SetValue(RenderOnlyProperty, value);
        }

        protected override Size MeasureCore(Size availableSize)
        {
            MeasureCoreCalls++;
            LastMeasureConstraint = availableSize;
            if (MeasureException is not null)
                throw MeasureException;

            MeasureAction?.Invoke();
            return CoreDesiredSize;
        }

        protected override void ArrangeCore(Size finalSize)
        {
            ArrangeCoreCalls++;
            LastArrangeSize = finalSize;
            if (ArrangeException is not null)
                throw ArrangeException;

            ArrangeAction?.Invoke();
        }
    }

    private sealed class TestParent : Container
    {
        internal void Add(UIElement child) =>
            Children.Add(child);
    }

    private sealed class LayoutSource : INotifyPropertyChanged
    {
        private double _width;
        private Visibility _visibility = Visibility.Visible;

        public event PropertyChangedEventHandler? PropertyChanged;

        internal Action? WidthReadAction { get; set; }

        public double Width
        {
            get
            {
                WidthReadAction?.Invoke();
                return _width;
            }
            set
            {
                if (_width.Equals(value))
                    return;

                _width = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Width)));
            }
        }

        public Visibility Visibility
        {
            get => _visibility;
            set
            {
                if (_visibility == value)
                    return;

                _visibility = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Visibility)));
            }
        }
    }
}