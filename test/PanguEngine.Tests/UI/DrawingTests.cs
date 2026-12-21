using System.Numerics;
using PanguEngine.Client.UI;
using PanguEngine.Graphics;
using PanguEngine.UI;
using PanguEngine.UI.Controls;
using PanguEngine.UI.Drawing;
using PanguEngine.UI.Rendering;
using static PanguEngine.Tests.UI.TestThread;

namespace PanguEngine.Tests.UI;

[Collection(UIToolkitCollection.Name)]
public sealed class DrawingTests
{
    [Fact]
    public void InvisibleInsetLayersKeepTheCombinedRoundedDecorationAndLayout()
    {
        var panel = new Panel
        {
            Background = new SolidColorBrush(Color.Red),
            BorderBrush = new SolidColorBrush(Color.Blue),
            BorderThickness = new Thickness(3),
            CornerRadius = new CornerRadius(12)
        };
        var scene = new Window(panel);
        Arrange(panel, new Rect(0, 0, 100, 60));
        var content = panel.ContentBounds;
        panel.BoxShadow = [new BoxShadow(0, 0, inset: true), new BoxShadow(2, 3, 4, color: Color.Transparent, inset: true)];

        Assert.True(panel.IsMeasureValid);
        Assert.True(panel.IsArrangeValid);
        Assert.Equal(content, panel.ContentBounds);
        Assert.IsType<DrawRoundedDecorationCommand>(Assert.Single(scene.CreateDrawCommandList()));
    }

    [Fact]
    public void RoundedShadowsSurroundTheBackgroundEvenWhenDecorationsAreRemoved()
    {
        var panel = new Panel
        {
            Background = new SolidColorBrush(Color.White),
            BorderBrush = new SolidColorBrush(Color.Black),
            BorderThickness = new Thickness(2, 4, 6, 8),
            CornerRadius = new CornerRadius(10),
            BoxShadow =
            [
                new BoxShadow(1, 2, color: Color.Red),
                new BoxShadow(0, 1, inset: true),
                new BoxShadow(2, 4, color: Color.Blue)
            ]
        };
        var scene = new Window(panel);
        Arrange(panel, new Rect(0, 0, 100, 60));

        Assert.Collection(scene.CreateDrawCommandList(),
            command => Assert.Equal(Color.Blue, Assert.IsType<DrawBoxShadowCommand>(command).Color),
            command => Assert.Equal(Color.Red, Assert.IsType<DrawBoxShadowCommand>(command).Color),
            command => Assert.IsType<FillRoundedRectangleCommand>(command),
            command => Assert.Equal(new Rect(2, 4, 92, 48), Assert.IsType<DrawBoxShadowCommand>(command).Inner.Bounds),
            command => Assert.IsType<DrawRoundedDecorationCommand>(command));

        panel.Background = null;
        panel.BorderBrush = null;
        panel.Color = Color.Lime;
        var shadows = scene.CreateDrawCommandList().OfType<DrawBoxShadowCommand>().ToArray();
        Assert.Equal(3, shadows.Length);
        Assert.Equal(Color.Lime, shadows[^1].Color);
    }

    [Fact]
    public void EmptyAndNonDrawableRootsProduceNoCommands()
    {
        Assert.Empty(new Window().CreateDrawCommandList());

        var unarranged = new DrawingNode
        {
            DrawAction = DrawUnitRectangle
        };
        Assert.Empty(new Window(unarranged).CreateDrawCommandList());

        var hidden = new DrawingNode
        {
            Visibility = Visibility.Hidden,
            DrawAction = DrawUnitRectangle
        };
        var hiddenScene = new Window(hidden);
        Arrange(hidden, new Rect(0, 0, 10, 10));
        Assert.Empty(hiddenScene.CreateDrawCommandList());

        var collapsed = new DrawingNode
        {
            Visibility = Visibility.Collapsed,
            DrawAction = DrawUnitRectangle
        };
        var collapsedScene = new Window(collapsed);
        Arrange(collapsed, new Rect(0, 0, 10, 10));
        Assert.Empty(collapsedScene.CreateDrawCommandList());

        var transparent = new DrawingNode
        {
            Opacity = 0,
            DrawAction = DrawUnitRectangle
        };
        var transparentScene = new Window(transparent);
        Arrange(transparent, new Rect(0, 0, 10, 10));
        Assert.Empty(transparentScene.CreateDrawCommandList());
    }

    [Fact]
    public void ClosedSceneRecordsScaleOnlyAroundNonEmptyCommands()
    {
        var emptyScene = new Window { Scale = 1.5 };
        var node = new DrawingNode { DrawAction = DrawUnitRectangle };
        var scene = new Window(node) { Scale = 2 };
        Arrange(node, new Rect(0, 0, 10, 10));

        var empty = emptyScene.CreateDrawCommandList();
        var nonEmpty = scene.CreateDrawCommandList();

        Assert.Empty(empty);
        Assert.Single(nonEmpty.OfType<FillRectangleCommand>());
        var transform = Assert.Single(nonEmpty.OfType<PushTransformCommand>());
        Assert.Equal(Point.Zero, transform.Translation);
        Assert.Equal(2, transform.Scale);
    }

    [Fact]
    [UIThreadTest]
    public void ScaleChangeProducesEmptySnapshotUntilLayoutUpdates()
    {
        var node = new DrawingNode { DrawAction = DrawUnitRectangle };
        var scene = new Window(node);
        scene.Show();
        scene.PrepareFrame(new Size(100, 100));
        var before = scene.CreateDrawCommandList();

        scene.Scale = 2;
        var pending = scene.CreateDrawCommandList();
        scene.PrepareFrame(new Size(100, 100));
        var after = scene.CreateDrawCommandList();

        Assert.Single(before.OfType<FillRectangleCommand>());
        Assert.Empty(before.OfType<PushTransformCommand>());
        Assert.Empty(pending);
        Assert.Single(after.OfType<FillRectangleCommand>());
        Assert.Equal(2, Assert.Single(after.OfType<PushTransformCommand>()).Scale);
        scene.Close();
    }

    [Fact]
    [UIThreadTest]
    public void LayoutRoundingChangeProducesEmptySnapshotUntilLayoutUpdates()
    {
        var node = new DrawingNode { DrawAction = DrawUnitRectangle };
        var scene = new Window(node);
        scene.Show();
        scene.PrepareFrame(new Size(100, 100));
        var before = scene.CreateDrawCommandList();

        scene.UseLayoutRounding = false;
        var pending = scene.CreateDrawCommandList();
        scene.PrepareFrame(new Size(100, 100));
        var after = scene.CreateDrawCommandList();

        Assert.Single(before.OfType<FillRectangleCommand>());
        Assert.Empty(pending);
        Assert.Single(after.OfType<FillRectangleCommand>());
        scene.Close();
    }

    [Fact]
    [UIThreadTest]
    public void OpenEmptySceneDoesNotLeaveAnEmptyScaleScope()
    {
        var scene = new Window { Scale = 2 };
        scene.Show();
        scene.PrepareFrame(new Size(100, 100));

        var commands = scene.CreateDrawCommandList();

        Assert.Empty(commands);
        scene.Close();
    }

    [Fact]
    public void CustomFractionalDrawBoundsRemainUnroundedThroughBuilder()
    {
        var node = new DrawingNode
        {
            DrawAction = context => context.FillRectangle(
                new Rect(0.3, 0.7, 3.1, 4.1),
                Color.White)
        };
        var scene = new Window(node) { Scale = 1.5 };
        Arrange(node, new Rect(0, 0, 10, 10));
        var commands = scene.CreateDrawCommandList();

        Assert.Equal(
            new Rect(0.3, 0.7, 3.1, 4.1),
            Assert.Single(commands.OfType<FillRectangleCommand>()).Bounds);

        var builder = new DrawBuilder();
        builder.Build(commands, 100, 100);

        Assert.Equal(new Vertex(0.45f, 1.05f, 1, 1, 1, 1), builder.Vertices[0]);
        Assert.Equal(new Vertex(5.1f, 7.2f, 1, 1, 1, 1), builder.Vertices[2]);
    }

    [Fact]
    public void NestedNodesEmitLocalBoundsAndBuilderResolvesPositions()
    {
        var root = new DrawingParent
        {
            DrawAction = context =>
                context.FillRectangle(new Rect(1, 2, 3, 4), Color.FromSrgbBytes(1, 0, 0))
        };
        var first = new DrawingNode
        {
            DrawAction = context =>
                context.FillRectangle(new Rect(2, 3, 4, 5), Color.FromSrgbBytes(2, 0, 0))
        };
        var second = new DrawingNode
        {
            DrawAction = context =>
                context.FillRectangle(new Rect(3, 4, 5, 6), Color.FromSrgbBytes(3, 0, 0))
        };
        root.Add(first);
        root.Add(second);
        var scene = new Window(root);
        Arrange(root, new Rect(10, 20, 100, 100));
        Arrange(first, new Rect(5, 6, 20, 20));
        Arrange(second, new Rect(7, 8, 20, 20));

        var list = scene.CreateDrawCommandList();
        var commands = list.OfType<FillRectangleCommand>().ToArray();

        Assert.Equal(
            [Color.FromSrgbBytes(1, 0, 0), Color.FromSrgbBytes(2, 0, 0), Color.FromSrgbBytes(3, 0, 0)],
            commands.Select(command => command.Color));
        Assert.Equal(new Rect(1, 2, 3, 4), commands[0].Bounds);
        Assert.Equal(new Rect(2, 3, 4, 5), commands[1].Bounds);
        Assert.Equal(new Rect(3, 4, 5, 6), commands[2].Bounds);

        var builder = new DrawBuilder();
        builder.Build(list, 400, 300);

        Assert.Equal(11f, builder.Vertices[0].X);
        Assert.Equal(22f, builder.Vertices[0].Y);
        Assert.Equal(14f, builder.Vertices[2].X);
        Assert.Equal(26f, builder.Vertices[2].Y);
        Assert.Equal(17f, builder.Vertices[4].X);
        Assert.Equal(29f, builder.Vertices[4].Y);
        Assert.Equal(21f, builder.Vertices[6].X);
        Assert.Equal(34f, builder.Vertices[6].Y);
        Assert.Equal(20f, builder.Vertices[8].X);
        Assert.Equal(32f, builder.Vertices[8].Y);
        Assert.Equal(25f, builder.Vertices[10].X);
        Assert.Equal(38f, builder.Vertices[10].Y);
    }

    [Fact]
    public void RegionBackgroundUsesBorderInnerBoundsWithoutVisibleBorder()
    {
        var background = Color.FromSrgbBytes(10, 20, 30, 140);
        var region = new DrawingRegion
        {
            Background = new SolidColorBrush(background),
            BorderThickness = new Thickness(2, 3, 4, 5)
        };
        var scene = new Window(region);
        Arrange(region, new Rect(5, 7, 20, 30));

        var command = Assert.Single(scene.CreateDrawCommandList().OfType<FillRectangleCommand>());

        Assert.Equal(new Rect(2, 3, 14, 22), command.Bounds);
        Assert.Equal(background, command.Color);
    }

    [Fact]
    public void RegionDrawsDecorationAndCustomContentBeforeChild()
    {
        var background = Color.FromSrgbBytes(10, 20, 30, 140);
        var border = Color.FromSrgbBytes(40, 50, 60, 170);
        var customColor = Color.FromSrgbBytes(65, 75, 85);
        var childColor = Color.FromSrgbBytes(70, 80, 90);
        var region = new DrawingRegion
        {
            Background = new SolidColorBrush(background),
            BorderBrush = new SolidColorBrush(border),
            BorderThickness = new Thickness(10, 20, 30, 40),
            DrawAction = context =>
                context.FillRectangle(new Rect(2, 3, 1, 1), customColor)
        };
        region.Add(new DrawingNode
        {
            DrawAction = context =>
                context.FillRectangle(new Rect(0, 0, 1, 1), childColor)
        });
        var scene = new Window(region);
        Arrange(region, new Rect(5, 7, 100, 120));

        var commands = scene.CreateDrawCommandList()
            .OfType<FillRectangleCommand>()
            .ToArray();

        Assert.Equal(
            [background, border, border, border, border, customColor, childColor],
            commands.Select(command => command.Color));
        Assert.Equal(new Rect(10, 20, 60, 60), commands[0].Bounds);
        Assert.Equal(new Rect(0, 0, 100, 20), commands[1].Bounds);
        Assert.Equal(new Rect(70, 20, 30, 60), commands[2].Bounds);
        Assert.Equal(new Rect(0, 80, 100, 40), commands[3].Bounds);
        Assert.Equal(new Rect(0, 20, 10, 60), commands[4].Bounds);
        Assert.Equal(new Rect(2, 3, 1, 1), commands[5].Bounds);
        Assert.Equal(new Rect(0, 0, 1, 1), commands[6].Bounds);
    }

    [Fact]
    public void OversizedRegionBorderPartitionsWithoutOverlap()
    {
        var region = new DrawingRegion
        {
            BorderBrush = new SolidColorBrush(40, 50, 60, 170),
            BorderThickness = new Thickness(25, 20, 30, 15)
        };
        var scene = new Window(region);
        Arrange(region, new Rect(0, 0, 40, 30));

        var commands = scene.CreateDrawCommandList()
            .OfType<FillRectangleCommand>()
            .ToArray();

        Assert.Equal(2, commands.Length);
        Assert.Equal(new Rect(0, 0, 40, 20), commands[0].Bounds);
        Assert.Equal(new Rect(0, 20, 40, 10), commands[1].Bounds);
    }

    [Fact]
    public void PartialRegionBorderEmitsOnlyVisibleEdge()
    {
        var region = new DrawingRegion
        {
            BorderBrush = new SolidColorBrush(40, 50, 60),
            BorderThickness = new Thickness(4, 0, 0, 0)
        };
        var scene = new Window(region);
        Arrange(region, new Rect(0, 0, 20, 30));

        var command = Assert.Single(scene.CreateDrawCommandList().OfType<FillRectangleCommand>());

        Assert.Equal(new Rect(0, 0, 4, 30), command.Bounds);
    }

    [Fact]
    public void RegionDrawingUsesCommittedBorderInnerBounds()
    {
        var background = Color.FromSrgbBytes(10, 20, 30, 140);
        var border = Color.FromSrgbBytes(40, 50, 60, 170);
        var region = new DrawingRegion
        {
            Background = new SolidColorBrush(background),
            BorderBrush = new SolidColorBrush(border),
            BorderThickness = new Thickness(0.6)
        };
        var scene = new Window(region) { Scale = 1.25 };
        Arrange(region, new Rect(0, 0, 40, 30));

        var commands = scene.CreateDrawCommandList()
            .OfType<FillRectangleCommand>()
            .ToArray();

        Assert.Equal(5, commands.Length);
        Assert.Equal(background, commands[0].Color);
        AssertBounds(new Rect(0.8, 0.8, 38.4, 28.8), commands[0].Bounds);
        AssertBounds(new Rect(0, 0, 40, 0.8), commands[1].Bounds);
        AssertBounds(new Rect(39.2, 0.8, 0.8, 28.8), commands[2].Bounds);
        AssertBounds(new Rect(0, 29.6, 40, 0.8), commands[3].Bounds);
        AssertBounds(new Rect(0, 0.8, 0.8, 28.8), commands[4].Bounds);
    }

    [Fact]
    public void InvalidatedRegionHidesPriorDecorationFromDrawing()
    {
        var region = new DrawingRegion
        {
            Background = new SolidColorBrush(10, 20, 30),
            BorderBrush = new SolidColorBrush(40, 50, 60),
            BorderThickness = new Thickness(2)
        };
        var scene = new Window(region);
        Arrange(region, new Rect(0, 0, 20, 20));
        Assert.NotEmpty(scene.CreateDrawCommandList());

        region.InvalidateArrange();

        Assert.Empty(scene.CreateDrawCommandList());
    }

    [Fact]
    public void RegionWithoutBaseSkipsDecorationButStillDrawsSelfAndChildren()
    {
        var customColor = Color.FromSrgbBytes(70, 80, 90);
        var childColor = Color.FromSrgbBytes(100, 110, 120);
        var region = new DrawingRegion
        {
            DrawBase = false,
            Background = new SolidColorBrush(10, 20, 30),
            BorderBrush = new SolidColorBrush(40, 50, 60),
            BorderThickness = new Thickness(2),
            DrawAction = context =>
                context.FillRectangle(new Rect(0, 0, 1, 1), customColor)
        };
        region.Add(new DrawingNode
        {
            DrawAction = context =>
                context.FillRectangle(new Rect(0, 0, 1, 1), childColor)
        });
        var scene = new Window(region);
        Arrange(region, new Rect(0, 0, 20, 20));

        var list = scene.CreateDrawCommandList();
        var commands = list.OfType<FillRectangleCommand>().ToArray();

        Assert.Equal([customColor, childColor], commands.Select(command => command.Color));
        Assert.Equal(new Rect(0, 0, 1, 1), commands[0].Bounds);
        Assert.Equal(new Rect(0, 0, 1, 1), commands[1].Bounds);

        var builder = new DrawBuilder();
        builder.Build(list, 100, 100);
        Assert.Equal(0f, builder.Vertices[0].X);
        Assert.Equal(0f, builder.Vertices[0].Y);
        Assert.Equal(2f, builder.Vertices[4].X);
        Assert.Equal(2f, builder.Vertices[4].Y);
    }

    [Fact]
    public void RegionDecorationUsesInheritedClipAndOpacity()
    {
        var parent = new DrawingParent { ClipToBounds = true, Opacity = 0.5 };
        var region = new DrawingRegion
        {
            Opacity = 0.5,
            Background = new SolidColorBrush(10, 20, 30)
        };
        parent.Add(region);
        var scene = new Window(parent);
        Arrange(parent, new Rect(10, 20, 30, 30));
        Arrange(region, new Rect(20, 20, 40, 40));

        var list = scene.CreateDrawCommandList();
        var command = Assert.Single(list.OfType<FillRectangleCommand>());

        Assert.Equal(new Rect(0, 0, 40, 40), command.Bounds);
        Assert.Equal(new Rect(0, 0, 30, 30), Assert.Single(list.OfType<PushClipCommand>()).Clip);

        var builder = new DrawBuilder();
        builder.Build(list, 100, 100);
        Assert.Equal(new Scissor(0, 0, 100, 100), Assert.Single(builder.Batches.ToArray()).Scissor);
        var data = builder.DrawData[(int)builder.Vertices[0].DrawDataIndex];
        Assert.Equal(new Vector4(10, 20, 40, 50), builder.ClipData[(int)data.ClipIndex].Bounds);
        Assert.Equal(0.25f, builder.Vertices[0].A);
    }

    [Theory]
    [InlineData(ImageStretch.Fill, 0, 0, 100, 100)]
    [InlineData(ImageStretch.None, -50, 0, 200, 100)]
    [InlineData(ImageStretch.Uniform, 0, 25, 100, 50)]
    [InlineData(ImageStretch.UniformToFill, -50, 0, 200, 100)]
    public void ImageBrushBackgroundUsesExpectedStretch(
        ImageStretch stretch,
        double x,
        double y,
        double width,
        double height)
    {
        var image = CreateImage(200, 100);
        var region = new DrawingRegion
        {
            Background = new ImageBrush(image, stretch)
        };
        var scene = new Window(region);
        Arrange(region, new Rect(0, 0, 100, 100));

        var list = scene.CreateDrawCommandList();
        var command = Assert.Single(list.OfType<DrawImageCommand>());

        Assert.Equal(new Rect(x, y, width, height), command.Bounds);
        Assert.Equal(new Rect(0, 0, 200, 100), command.SourceRect);
        Assert.Equal(new Rect(0, 0, 100, 100), Assert.Single(list.OfType<PushClipCommand>()).Clip);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ImageBrushBackgroundUsesExactLogicalStretchGeometry(
        bool useLayoutRounding)
    {
        var region = new DrawingRegion
        {
            Background = new ImageBrush(
                CreateImage(101, 99),
                ImageStretch.None)
        };
        var scene = new Window(region)
        {
            Scale = 1.5,
            UseLayoutRounding = useLayoutRounding
        };
        Arrange(region, new Rect(0, 0, 100, 100));

        var list = scene.CreateDrawCommandList();
        var command = Assert.Single(list.OfType<DrawImageCommand>());

        Assert.Equal(new Rect(-0.5, 0.5, 101, 99), command.Bounds);
        Assert.Equal(new Rect(0, 0, 100, 100), Assert.Single(list.OfType<PushClipCommand>()).Clip);
    }

    [Theory]
    [InlineData(ImageStretch.Fill, 0, 0, 100, 80, true)]
    [InlineData(ImageStretch.None, -50, -10, 200, 100, true)]
    [InlineData(ImageStretch.Uniform, 0, 15, 100, 50, false)]
    [InlineData(ImageStretch.UniformToFill, -30, 0, 160, 80, true)]
    public void ImageBrushBorderUsesOneContinuousOuterMapping(
        ImageStretch stretch,
        double x,
        double y,
        double width,
        double height,
        bool includesBottom)
    {
        var image = CreateImage(200, 100);
        var region = new DrawingRegion
        {
            BorderBrush = new ImageBrush(image, stretch),
            BorderThickness = new Thickness(10, 20, 30, 15)
        };
        var scene = new Window(region);
        Arrange(region, new Rect(5, 7, 100, 80));

        var list = scene.CreateDrawCommandList();
        var commands = list.OfType<DrawImageCommand>().ToArray();

        var expectedClips = new List<Rect>
        {
            new(0, 0, 100, 20),
            new(70, 20, 30, 45),
            new(0, 65, 100, 15),
            new(0, 20, 10, 45)
        };

        Assert.Equal(expectedClips.Count, commands.Length);
        Assert.All(commands, command =>
        {
            Assert.Same(image, command.Image);
            Assert.Equal(new Rect(x, y, width, height), command.Bounds);
            Assert.Equal(new Rect(0, 0, 200, 100), command.SourceRect);
        });
        Assert.Equal(
            expectedClips,
            list.OfType<PushClipCommand>().Select(command => command.Clip));

        using var resources = new RenderResourcesContext();
        var builder = new DrawBuilder();
        builder.Build(list, 200, 200, resources.Images);
        Assert.Equal(includesBottom ? 4 : 3, builder.RectangleCount);
    }

    [Fact]
    public void NineSliceBackgroundMapsSubregionInRowMajorOrder()
    {
        var image = CreateImage(30, 30);
        var region = new DrawingRegion
        {
            Background = new NineSliceImageBrush(
                image,
                new Rect(5, 4, 20, 18),
                new ImageSlice(3, 2, 5, 4))
        };
        var scene = new Window(region);
        Arrange(region, new Rect(0, 0, 40, 30));

        var list = scene.CreateDrawCommandList();
        var commands = list.OfType<DrawImageCommand>().ToArray();
        var sourceX = new[] { 5d, 8, 20, 25 };
        var sourceY = new[] { 4d, 6, 18, 22 };
        var destinationX = new[] { 0d, 3, 35, 40 };
        var destinationY = new[] { 0d, 2, 26, 30 };

        Assert.Equal(9, commands.Length);
        for (var row = 0; row < 3; row++)
        {
            for (var column = 0; column < 3; column++)
            {
                var command = commands[row * 3 + column];
                Assert.Same(image, command.Image);
                Assert.Equal(ImageSamplingMode.Linear, command.SamplingMode);
                AssertBounds(
                    RectFromCuts(destinationX, destinationY, column, row),
                    command.Bounds);
                AssertBounds(
                    RectFromCuts(sourceX, sourceY, column, row),
                    command.SourceRect);
            }
        }

        Assert.Empty(list.OfType<PushClipCommand>());
    }

    [Fact]
    public void NineSliceBackgroundShrinksFixedEdgesForSmallTarget()
    {
        var image = CreateImage(20, 12);
        var region = new DrawingRegion
        {
            Background = new NineSliceImageBrush(
                image,
                new ImageSlice(7, 4, 5, 4))
        };
        var scene = new Window(region);
        Arrange(region, new Rect(0, 0, 10, 6));

        var commands = scene.CreateDrawCommandList()
            .OfType<DrawImageCommand>()
            .ToArray();
        var split = 70d / 12;

        Assert.Equal(4, commands.Length);
        AssertBounds(new Rect(0, 0, split, 3), commands[0].Bounds);
        AssertBounds(new Rect(split, 0, 10 - split, 3), commands[1].Bounds);
        AssertBounds(new Rect(0, 3, split, 3), commands[2].Bounds);
        AssertBounds(new Rect(split, 3, 10 - split, 3), commands[3].Bounds);
        Assert.Equal(
            [
                new Rect(0, 0, 7, 4),
                new Rect(15, 0, 5, 4),
                new Rect(0, 8, 7, 4),
                new Rect(15, 8, 5, 4)
            ],
            commands.Select(command => command.SourceRect));
    }

    [Fact]
    public void NineSliceBorderMapsSourceEdgesToCommittedBorderBounds()
    {
        var image = CreateImage(30, 24);
        var region = new DrawingRegion
        {
            BorderBrush = new NineSliceImageBrush(
                image,
                new ImageSlice(4, 3, 6, 5)),
            BorderThickness = new Thickness(10, 20, 30, 15)
        };
        var scene = new Window(region);
        Arrange(region, new Rect(5, 7, 100, 80));

        var commands = scene.CreateDrawCommandList()
            .OfType<DrawImageCommand>()
            .ToArray();
        var expectedBounds = new[]
        {
            new Rect(0, 0, 10, 20),
            new Rect(10, 0, 60, 20),
            new Rect(70, 0, 30, 20),
            new Rect(0, 20, 10, 45),
            new Rect(70, 20, 30, 45),
            new Rect(0, 65, 10, 15),
            new Rect(10, 65, 60, 15),
            new Rect(70, 65, 30, 15)
        };
        var expectedSources = new[]
        {
            new Rect(0, 0, 4, 3),
            new Rect(4, 0, 20, 3),
            new Rect(24, 0, 6, 3),
            new Rect(0, 3, 4, 16),
            new Rect(24, 3, 6, 16),
            new Rect(0, 19, 4, 5),
            new Rect(4, 19, 20, 5),
            new Rect(24, 19, 6, 5)
        };

        Assert.Equal(8, commands.Length);
        for (var index = 0; index < commands.Length; index++)
        {
            AssertBounds(expectedBounds[index], commands[index].Bounds);
            AssertBounds(expectedSources[index], commands[index].SourceRect);
        }

        Assert.DoesNotContain(commands, command =>
            command.Bounds == new Rect(10, 20, 60, 45));
    }

    [Fact]
    public void NineSliceBorderLeavesTargetEdgeTransparentForZeroSourceSlice()
    {
        var region = new DrawingRegion
        {
            BorderBrush = new NineSliceImageBrush(
                CreateImage(20, 20),
                new ImageSlice(0, 4, 4, 4)),
            BorderThickness = new Thickness(5)
        };
        var scene = new Window(region);
        Arrange(region, new Rect(0, 0, 20, 20));

        var commands = scene.CreateDrawCommandList()
            .OfType<DrawImageCommand>()
            .ToArray();

        Assert.Equal(5, commands.Length);
        Assert.All(commands, command => Assert.True(command.SourceRect.Width > 0));
        Assert.DoesNotContain(commands, command => command.Bounds.X == 0);
    }

    [Fact]
    public void NineSliceBorderUsesCollapsedCommittedInnerBounds()
    {
        var region = new DrawingRegion
        {
            BorderBrush = new NineSliceImageBrush(
                CreateImage(30, 24),
                new ImageSlice(4, 3, 6, 5)),
            BorderThickness = new Thickness(25, 20, 30, 15)
        };
        var scene = new Window(region);
        Arrange(region, new Rect(0, 0, 40, 30));

        var commands = scene.CreateDrawCommandList()
            .OfType<DrawImageCommand>()
            .ToArray();

        Assert.Equal(4, commands.Length);
        Assert.Equal(
            [
                new Rect(0, 0, 25, 20),
                new Rect(25, 0, 15, 20),
                new Rect(0, 20, 25, 10),
                new Rect(25, 20, 15, 10)
            ],
            commands.Select(command => command.Bounds));
    }

    [Fact]
    public void NineSliceBackgroundUsesInheritedClipAndOpacity()
    {
        var parent = new DrawingParent { ClipToBounds = true, Opacity = 0.5 };
        var region = new DrawingRegion
        {
            Opacity = 0.5,
            Background = new NineSliceImageBrush(
                CreateImage(12, 12),
                new ImageSlice(2))
        };
        parent.Add(region);
        var scene = new Window(parent);
        Arrange(parent, new Rect(10, 20, 30, 30));
        Arrange(region, new Rect(20, 20, 40, 40));

        var list = scene.CreateDrawCommandList();
        var commands = list.OfType<DrawImageCommand>().ToArray();

        Assert.Equal(9, commands.Length);
        Assert.Equal(new Rect(0, 0, 30, 30), Assert.Single(list.OfType<PushClipCommand>()).Clip);

        using var resources = new RenderResourcesContext();
        var builder = new DrawBuilder();
        builder.Build(
            list,
            200,
            200,
            resources.Images);
        Assert.Equal(4, builder.RectangleCount);
        Assert.Equal(new Scissor(0, 0, 200, 200), Assert.Single(builder.Batches.ToArray()).Scissor);
        var clipped = builder.Vertices.ToArray().First(vertex => vertex.DrawDataIndex != 0);
        var data = builder.DrawData[(int)clipped.DrawDataIndex];
        Assert.Equal(new Vector4(10, 20, 40, 50), builder.ClipData[(int)data.ClipIndex].Bounds);
        Assert.Equal(0.25f, builder.Vertices[0].A);
    }

    [Fact]
    public void RegionDecorationPropertiesCannotChangeWhileDrawing()
    {
        var region = new DrawingRegion();
        Exception? brushError = null;
        Exception? thicknessError = null;
        region.DrawAction = _ =>
        {
            brushError = Record.Exception(() =>
                region.BorderBrush = new SolidColorBrush(10, 20, 30));
            thicknessError = Record.Exception(() =>
                region.BorderThickness = new Thickness(1));
        };
        var scene = new Window(region);
        Arrange(region, new Rect(0, 0, 20, 20));

        _ = scene.CreateDrawCommandList();

        Assert.IsType<InvalidOperationException>(brushError);
        Assert.IsType<InvalidOperationException>(thicknessError);
        Assert.Null(region.BorderBrush);
        Assert.Equal(Thickness.Zero, region.BorderThickness);
    }

    [Fact]
    public void CommandListDoesNotTrackLaterNodeChanges()
    {
        var firstColor = Color.FromSrgbBytes(1, 2, 3);
        var secondColor = Color.FromSrgbBytes(4, 5, 6);
        var node = new DrawingNode
        {
            DrawAction = context =>
                context.FillRectangle(new Rect(0, 0, 2, 3), firstColor)
        };
        var scene = new Window(node);
        Arrange(node, new Rect(5, 7, 10, 10));

        var firstSnapshot = scene.CreateDrawCommandList();
        node.DrawAction = context =>
            context.FillRectangle(new Rect(1, 1, 4, 5), secondColor);
        var secondSnapshot = scene.CreateDrawCommandList();

        var firstCommand = Assert.Single(firstSnapshot.OfType<FillRectangleCommand>());
        Assert.Equal(new Rect(0, 0, 2, 3), firstCommand.Bounds);
        Assert.Equal(firstColor, firstCommand.Color);
        var secondCommand = Assert.Single(secondSnapshot.OfType<FillRectangleCommand>());
        Assert.Equal(new Rect(1, 1, 4, 5), secondCommand.Bounds);
        Assert.Equal(secondColor, secondCommand.Color);
    }

    [Fact]
    public void MoveCommandsChangeOnlySubsequentDrawingOrder()
    {
        var root = new DrawingParent();
        var first = CreateColorNode(1);
        var second = CreateColorNode(2);
        root.Add(first);
        root.Add(second);
        var scene = new Window(root);
        Arrange(root, new Rect(0, 0, 10, 10));
        Arrange(first, new Rect(0, 0, 10, 10));
        Arrange(second, new Rect(0, 0, 10, 10));

        var original = scene.CreateDrawCommandList();
        first.MoveToFront();
        Arrange(root, new Rect(0, 0, 10, 10));
        var reordered = scene.CreateDrawCommandList();

        Assert.Equal(
            [Color.FromSrgbBytes(1, 0, 0), Color.FromSrgbBytes(2, 0, 0)],
            original.OfType<FillRectangleCommand>().Select(command => command.Color));
        Assert.Equal(
            [Color.FromSrgbBytes(2, 0, 0), Color.FromSrgbBytes(1, 0, 0)],
            reordered.OfType<FillRectangleCommand>().Select(command => command.Color));
    }

    [Fact]
    public void ParentAndContextClipsIntersectWithoutChangingOriginalBounds()
    {
        var root = new DrawingParent { ClipToBounds = true };
        var child = new DrawingNode
        {
            DrawAction = context =>
            {
                using var clip = context.PushClip(new Rect(5, 5, 20, 20));
                context.FillRectangle(
                    new Rect(0, 0, 40, 40),
                    Color.FromSrgbBytes(10, 20, 30));
            }
        };
        root.Add(child);
        var scene = new Window(root);
        Arrange(root, new Rect(10, 20, 30, 30));
        Arrange(child, new Rect(20, 20, 40, 40));

        var list = scene.CreateDrawCommandList();
        var command = Assert.Single(list.OfType<FillRectangleCommand>());

        Assert.Equal(new Rect(0, 0, 40, 40), command.Bounds);

        var builder = new DrawBuilder();
        builder.Build(list, 200, 200);
        Assert.Equal(new Scissor(0, 0, 200, 200), Assert.Single(builder.Batches.ToArray()).Scissor);
        Assert.Equal(35f, builder.Vertices[0].X);
        Assert.Equal(45f, builder.Vertices[0].Y);
        Assert.Equal(40f, builder.Vertices[2].X);
        Assert.Equal(50f, builder.Vertices[2].Y);
    }

    [Fact]
    public void ClipToBoundsOnlyClipsDescendants()
    {
        var root = new DrawingParent
        {
            ClipToBounds = true,
            DrawAction = context =>
                context.FillRectangle(new Rect(20, 0, 5, 5), Color.FromSrgbBytes(1, 0, 0))
        };
        var child = new DrawingNode
        {
            DrawAction = context =>
                context.FillRectangle(new Rect(20, 0, 5, 5), Color.FromSrgbBytes(2, 0, 0))
        };
        root.Add(child);
        var scene = new Window(root);
        Arrange(root, new Rect(0, 0, 10, 10));
        Arrange(child, new Rect(0, 0, 10, 10));

        var list = scene.CreateDrawCommandList();
        var commands = list.OfType<FillRectangleCommand>().ToArray();

        Assert.Equal(2, commands.Length);
        Assert.Equal(new Rect(20, 0, 5, 5), commands[0].Bounds);
        Assert.Equal(new Rect(20, 0, 5, 5), commands[1].Bounds);

        var builder = new DrawBuilder();
        builder.Build(list, 100, 100);
        Assert.Equal(1, builder.RectangleCount);
        Assert.Equal(Color.FromSrgbBytes(1, 0, 0).R, builder.Vertices[0].R);
        Assert.Equal(0f, builder.Vertices[0].G);
    }

    [Fact]
    public void UnclippedParentAllowsOverflowingDescendant()
    {
        var root = new DrawingParent();
        var child = new DrawingNode
        {
            DrawAction = context =>
                context.FillRectangle(new Rect(20, 0, 5, 5), Color.FromSrgbBytes(1, 0, 0))
        };
        root.Add(child);
        var scene = new Window(root);
        Arrange(root, new Rect(0, 0, 10, 10));
        Arrange(child, new Rect(0, 0, 10, 10));

        var list = scene.CreateDrawCommandList();
        var command = Assert.Single(list.OfType<FillRectangleCommand>());

        Assert.Equal(new Rect(20, 0, 5, 5), command.Bounds);

        var builder = new DrawBuilder();
        builder.Build(list, 100, 100);
        Assert.Equal(1, builder.RectangleCount);
    }

    [Fact]
    public void StateDependentCullingIsDeferredToBuilder()
    {
        var node = new DrawingNode
        {
            DrawAction = context =>
            {
                context.FillRectangle(Rect.Zero, Color.FromSrgbBytes(1, 1, 1));
                context.FillRectangle(new Rect(0, 0, 1, 1), Color.FromSrgbBytes(1, 1, 1, 0));
                using (context.PushClip(Rect.Zero))
                    context.FillRectangle(new Rect(0, 0, 1, 1), Color.FromSrgbBytes(1, 1, 1));
                using (context.PushClip(new Rect(5, 5, 1, 1)))
                    context.FillRectangle(new Rect(0, 0, 1, 1), Color.FromSrgbBytes(1, 1, 1));
                using (context.PushOpacity(0))
                    context.FillRectangle(new Rect(0, 0, 1, 1), Color.FromSrgbBytes(1, 1, 1));
            }
        };
        var scene = new Window(node);
        Arrange(node, new Rect(0, 0, 10, 10));

        var list = scene.CreateDrawCommandList();

        Assert.Equal(3, list.OfType<FillRectangleCommand>().Count());

        var builder = new DrawBuilder();
        builder.Build(list, 10, 10);
        Assert.Empty(builder.Vertices.ToArray());
        Assert.Empty(builder.Batches.ToArray());
    }

    [Fact]
    public void BrushRectangleOverloadUsesExistingSolidCommandSemantics()
    {
        var color = Color.FromSrgbBytes(10, 20, 30, 140);
        var node = new DrawingNode
        {
            Opacity = 0.5,
            DrawAction = context =>
            {
                using var clip = context.PushClip(new Rect(1, 2, 3, 4));
                context.FillRectangle(
                    new Rect(0, 0, 5, 6),
                    new SolidColorBrush(color));
            }
        };
        var scene = new Window(node);
        Arrange(node, new Rect(10, 20, 10, 10));

        var list = scene.CreateDrawCommandList();
        var command = Assert.Single(list.OfType<FillRectangleCommand>());

        Assert.Equal(new Rect(0, 0, 5, 6), command.Bounds);
        Assert.Equal(color, command.Color);
        Assert.Equal(new Rect(1, 2, 3, 4), Assert.Single(list.OfType<PushClipCommand>()).Clip);
        Assert.Equal(0.5, Assert.Single(list.OfType<PushOpacityCommand>()).Opacity);
    }

    [Fact]
    public void NodeAndContextOpacityMultiplyWithoutChangingColorAlpha()
    {
        var color = Color.FromSrgbBytes(10, 20, 30, 128);
        var root = new DrawingParent { Opacity = 0.5 };
        var child = new DrawingNode
        {
            Opacity = 0.5,
            DrawAction = context =>
            {
                using var opacity = context.PushOpacity(0.25);
                context.FillRectangle(new Rect(0, 0, 10, 10), color);
            }
        };
        root.Add(child);
        var scene = new Window(root);
        Arrange(root, new Rect(0, 0, 10, 10));
        Arrange(child, new Rect(0, 0, 10, 10));

        var list = scene.CreateDrawCommandList();
        var command = Assert.Single(list.OfType<FillRectangleCommand>());

        Assert.Equal(color, command.Color);
        Assert.Equal(new Rect(0, 0, 10, 10), command.Bounds);

        var builder = new DrawBuilder();
        builder.Build(list, 100, 100);
        Assert.Equal((float)(128 / 255f * 0.0625), builder.Vertices[0].A);
    }

    [Fact]
    public void PushOpacityRejectsInvalidValuesWithoutLosingCurrentState()
    {
        var errors = new List<Exception?>();
        var node = new DrawingNode
        {
            DrawAction = context =>
            {
                errors.Add(Record.Exception(() => { _ = context.PushOpacity(double.NaN); }));
                errors.Add(Record.Exception(() => { _ = context.PushOpacity(double.PositiveInfinity); }));
                errors.Add(Record.Exception(() => { _ = context.PushOpacity(-0.01); }));
                errors.Add(Record.Exception(() => { _ = context.PushOpacity(1.01); }));
                context.FillRectangle(new Rect(0, 0, 1, 1), Color.FromSrgbBytes(1, 1, 1));
            }
        };
        var scene = new Window(node);
        Arrange(node, new Rect(0, 0, 10, 10));

        var list = scene.CreateDrawCommandList();

        Assert.All(errors, error => Assert.IsType<ArgumentOutOfRangeException>(error));
        Assert.Equal(
            new Rect(0, 0, 1, 1),
            Assert.Single(list.OfType<FillRectangleCommand>()).Bounds);
    }

    [Fact]
    public void ScopeRequiresLifoAndSingleDisposal()
    {
        Exception? outOfOrderError = null;
        Exception? duplicateError = null;
        var node = new DrawingNode
        {
            DrawAction = context =>
            {
                var first = context.PushClip(new Rect(0, 0, 5, 5));
                var second = context.PushOpacity(0.5);
                try
                {
                    first.Dispose();
                }
                catch (Exception exception)
                {
                    outOfOrderError = exception;
                }

                second.Dispose();
                first.Dispose();
                try
                {
                    first.Dispose();
                }
                catch (Exception exception)
                {
                    duplicateError = exception;
                }
            }
        };
        var scene = new Window(node);
        Arrange(node, new Rect(0, 0, 10, 10));

        _ = scene.CreateDrawCommandList();
        default(DrawingScope).Dispose();

        Assert.IsType<InvalidOperationException>(outOfOrderError);
        Assert.IsType<InvalidOperationException>(duplicateError);
    }

    [Fact]
    public void MissingScopeStopsGenerationAndLaterGenerationCanRecover()
    {
        var node = new DrawingNode
        {
            DrawAction = context =>
                _ = context.PushClip(new Rect(0, 0, 1, 1))
        };
        var scene = new Window(node);
        Arrange(node, new Rect(0, 0, 10, 10));

        Assert.Throws<InvalidOperationException>(scene.CreateDrawCommandList);

        node.DrawAction = DrawUnitRectangle;
        Assert.Single(scene.CreateDrawCommandList().OfType<FillRectangleCommand>());
    }

    [Fact]
    public void ContextCannotBeUsedAfterDrawCoreReturns()
    {
        DrawingContext? captured = null;
        var node = new DrawingNode
        {
            DrawAction = context => captured = context
        };
        var scene = new Window(node);
        Arrange(node, new Rect(0, 0, 10, 10));

        _ = scene.CreateDrawCommandList();

        Assert.Throws<InvalidOperationException>(() =>
            captured!.FillRectangle(
                new Rect(0, 0, 1, 1),
                Color.FromSrgbBytes(1, 1, 1)));
    }

    [Fact]
    public void DrawCoreExceptionPreservesInstanceAndDrawingStateRecovers()
    {
        var expected = new InvalidOperationException("draw failed");
        var node = new DrawingNode
        {
            DrawAction = _ => throw expected
        };
        var scene = new Window(node);
        Arrange(node, new Rect(0, 0, 10, 10));

        var actual = Assert.Throws<InvalidOperationException>(scene.CreateDrawCommandList);

        Assert.Same(expected, actual);
        node.DrawAction = DrawUnitRectangle;
        Assert.Single(scene.CreateDrawCommandList().OfType<FillRectangleCommand>());
    }

    [Fact]
    [UIThreadTest]
    public void DrawingRejectsRootTreeLayoutAndPropertyMutationsBeforeCommit()
    {
        var root = new DrawingParent();
        var first = new DrawingNode();
        var second = new DrawingNode();
        var added = new DrawingNode();
        var replacement = new DrawingNode();
        root.Add(first);
        root.Add(second);
        var scene = new Window(root);
        Arrange(root, new Rect(0, 0, 100, 100));
        Arrange(first, new Rect(0, 0, 10, 10));
        Arrange(second, new Rect(20, 0, 10, 10));
        scene.Show();
        scene.PrepareFrame(new Size(100, 100));
        var errors = new List<Exception?>();
        root.DrawAction = _ =>
        {
            errors.Add(Record.Exception(() => scene.Content = replacement));
            errors.Add(Record.Exception(() => root.Add(added)));
            errors.Add(Record.Exception(() => root.Remove(first)));
            errors.Add(Record.Exception(root.Clear));
            errors.Add(Record.Exception(first.MoveToFront));
            errors.Add(Record.Exception(() => root.Measure(new Size(100, 100))));
            errors.Add(Record.Exception(() => root.Arrange(new Rect(0, 0, 100, 100))));
            errors.Add(Record.Exception(root.InvalidateMeasure));
            errors.Add(Record.Exception(root.InvalidateArrange));
            errors.Add(Record.Exception(() => root.Opacity = 0.5));
            errors.Add(Record.Exception(() => root.Width = 50));
            errors.Add(Record.Exception(() => root.Focusable = true));
            errors.Add(Record.Exception(() => scene.Scale = 2));
            errors.Add(Record.Exception(() => scene.UseLayoutRounding = false));
        };

        _ = scene.CreateDrawCommandList();

        Assert.Equal(14, errors.Count);
        Assert.All(errors, error => Assert.IsType<InvalidOperationException>(error));
        Assert.Same(root, scene.Content);
        Assert.Equal(new UIElement[] { first, second }, root.Children);
        Assert.Null(added.Parent);
        Assert.Null(replacement.Window);
        Assert.Equal(1, root.Opacity);
        Assert.True(double.IsNaN(root.Width));
        Assert.False(root.Focusable);
        Assert.Equal(1, scene.Scale);
        Assert.True(scene.UseLayoutRounding);
        Assert.True(root.IsMeasureValid);
        Assert.True(root.IsArrangeValid);
        scene.Close();
    }

    [Fact]
    [UIThreadTest]
    public void ModelPrechecksRejectDrawingMutationsBeforeCommittingState()
    {
        var model = new NumericSliderValueModel<int>();
        var slider = new Slider<int>(model);
        var group = new RadioGroup<int?>();
        var radio = new RadioButton<int?> { Group = group, Value = 1 };
        var root = new DrawingParent();
        root.Add(slider);
        root.Add(radio);
        var scene = new Window(root);
        scene.Show();
        scene.PrepareFrame(new Size(100, 100));
        Exception? sliderError = null;
        Exception? groupError = null;
        root.DrawAction = _ =>
        {
            sliderError = Record.Exception(() => model.Minimum = 5);
            groupError = Record.Exception(() => group.SelectedValue = 1);
        };

        _ = scene.CreateDrawCommandList();

        Assert.IsType<InvalidOperationException>(sliderError);
        Assert.IsType<InvalidOperationException>(groupError);
        Assert.Equal(0, model.Minimum);
        Assert.Null(group.SelectedButton);

        model.Minimum = 5;
        group.SelectedValue = 1;
        Assert.Equal(5, slider.Value);
        Assert.Same(radio, group.SelectedButton);
        scene.Close();
    }

    [Fact]
    public void ExistingNoOpTreeOperationsRemainNoOpsWhileDrawing()
    {
        var root = new DrawingParent();
        var first = new DrawingNode();
        var emptyFront = new DrawingParent();
        var foreign = new DrawingNode();
        var independent = new DrawingNode();
        root.Add(first);
        root.Add(emptyFront);
        var scene = new Window(root);
        Arrange(root, new Rect(0, 0, 100, 100));
        Arrange(first, new Rect(0, 0, 10, 10));
        Arrange(emptyFront, new Rect(20, 0, 10, 10));
        var errors = new List<Exception?>();
        root.DrawAction = _ =>
        {
            errors.Add(Record.Exception(() => scene.Content = root));
            errors.Add(Record.Exception(independent.MoveToFront));
            errors.Add(Record.Exception(emptyFront.MoveToFront));
            errors.Add(Record.Exception(() => root.Remove(foreign)));
            errors.Add(Record.Exception(emptyFront.Clear));
        };

        _ = scene.CreateDrawCommandList();

        Assert.All(errors, Assert.Null);
        Assert.Equal(new UIElement[] { first, emptyFront }, root.Children);
        Assert.Null(foreign.Parent);
        Assert.Null(independent.Parent);
    }

    [Fact]
    [UIThreadTest]
    public void DrawingRejectsManagerLifecycleOperationsBeforeManagerStateChanges()
    {
        var manager = new UIManager();
        var root = new DrawingNode();
        var scene = new GameMenu(root);
        manager.Open(scene);
        Arrange(root, new Rect(0, 0, 10, 10));
        var errors = new List<Exception?>();
        root.DrawAction = _ =>
        {
            errors.Add(Record.Exception(() => manager.Open(new GameMenu())));
            errors.Add(Record.Exception(manager.Close));
            errors.Add(Record.Exception(manager.Destroy));
        };

        _ = scene.CreateDrawCommandList();

        Assert.All(errors, error => Assert.IsType<InvalidOperationException>(error));
        Assert.Same(scene, manager.CurrentMenu);
        manager.Close();
    }

    [Fact]
    [UIThreadTest]
    public void ClosedDrawingSceneCannotOpenUntilGenerationReturns()
    {
        var manager = new UIManager();
        var node = new DrawingNode();
        var scene = new GameMenu(node);
        Arrange(node, new Rect(0, 0, 10, 10));
        Exception? openError = null;
        node.DrawAction = _ =>
            openError = Record.Exception(() => manager.Open(scene));

        _ = scene.CreateDrawCommandList();

        Assert.IsType<InvalidOperationException>(openError);
        Assert.Null(manager.CurrentMenu);
        manager.Open(scene);
        manager.Close();
    }

    [Fact]
    public void DrawingRejectsReentrantGeneration()
    {
        Exception? error = null;
        var node = new DrawingNode();
        var scene = new Window(node);
        node.DrawAction = _ =>
            error = Record.Exception(scene.CreateDrawCommandList);
        Arrange(node, new Rect(0, 0, 10, 10));

        _ = scene.CreateDrawCommandList();

        Assert.IsType<InvalidOperationException>(error);
    }

    [Fact]
    [UIThreadTest]
    public void DrawingAllowsPostButDoesNotRunItSynchronously()
    {
        var calls = 0;
        var node = new DrawingNode();
        var scene = new Window(node);
        node.DrawAction = _ => UIToolkit.Post(() => calls++);
        Arrange(node, new Rect(0, 0, 10, 10));
        scene.Show();

        _ = scene.CreateDrawCommandList();
        Assert.Equal(0, calls);

        UIToolkit.UpdateFrame(TimeSpan.Zero);
        scene.PrepareFrame(new Size(10, 10));
        Assert.Equal(1, calls);
        scene.Close();
    }

    [Fact]
    [UIThreadTest]
    public void OpenSceneRequiresOwnerThreadAndClosedSceneAllowsBackgroundDrawing()
    {
        var node = new DrawingNode { DrawAction = DrawUnitRectangle };
        var scene = new Window(node);
        Arrange(node, new Rect(0, 0, 10, 10));
        scene.Show();

#if DEBUG
        var openError = RunOnBackgroundThread(() =>
            Record.Exception(scene.CreateDrawCommandList));

        Assert.IsType<InvalidOperationException>(openError);
#endif
        scene.Close();

        var closedCount = RunOnBackgroundThread(() =>
            scene.CreateDrawCommandList().OfType<FillRectangleCommand>().Count());
        Assert.Equal(1, closedCount);
    }

    [Fact]
    public void CoordinateOverflowFailsAtBuild()
    {
        var node = new DrawingNode
        {
            DrawAction = context =>
                context.FillRectangle(
                    new Rect(double.MaxValue, 0, 1, 1),
                    Color.FromSrgbBytes(1, 1, 1))
        };
        var scene = new Window(node);
        Arrange(node, new Rect(double.MaxValue, 0, 1, 1));

        var list = scene.CreateDrawCommandList();

        var builder = new DrawBuilder();
        Assert.Throws<InvalidOperationException>(() => builder.Build(list, 100, 100));
    }

    [Fact]
    public void OverflowingLayoutWithNoOutputDoesNotComputeCoordinates()
    {
        var drawCalls = 0;
        var root = new DrawingParent();
        var child = new DrawingNode
        {
            DrawAction = _ => drawCalls++
        };
        root.Add(child);
        var scene = new Window(root);
        Arrange(root, new Rect(double.MaxValue, 0, 1, 1));
        Arrange(child, new Rect(double.MaxValue, 0, 1, 1));

        var list = scene.CreateDrawCommandList();

        Assert.Empty(list);
        Assert.Equal(1, drawCalls);

        var builder = new DrawBuilder();
        builder.Build(list, 100, 100);
        Assert.Empty(builder.Vertices.ToArray());
    }

    [Fact]
    public void PushClipCoordinateOverflowFailsAtBuild()
    {
        var node = new DrawingNode
        {
            DrawAction = context =>
            {
                using (context.PushClip(new Rect(double.MaxValue, 0, 1, 1)))
                    context.FillRectangle(new Rect(0, 0, 1, 1), Color.FromSrgbBytes(1, 1, 1));
            }
        };
        var scene = new Window(node);
        Arrange(node, new Rect(double.MaxValue, 0, 1, 1));

        var list = scene.CreateDrawCommandList();

        var builder = new DrawBuilder();
        Assert.Throws<InvalidOperationException>(() => builder.Build(list, 100, 100));
    }

    [Fact]
    public void DrawImageUsesLocalBoundsClipAndOpacityState()
    {
        var image = Image.FromRgba(new byte[16], 2, 2);
        var node = new DrawingNode
        {
            Opacity = 0.5,
            DrawAction = context =>
            {
                using (context.PushClip(new Rect(1, 2, 3, 4)))
                    context.DrawImage(new Rect(0, 0, 5, 6), image, new Rect(0, 0, 1, 2));
            }
        };
        var scene = new Window(node);
        Arrange(node, new Rect(10, 20, 10, 10));

        var list = scene.CreateDrawCommandList();
        var command = Assert.Single(list.OfType<DrawImageCommand>());

        Assert.Same(image, command.Image);
        Assert.Equal(new Rect(0, 0, 5, 6), command.Bounds);
        Assert.Equal(new Rect(0, 0, 1, 2), command.SourceRect);
        Assert.Equal(new Rect(1, 2, 3, 4), Assert.Single(list.OfType<PushClipCommand>()).Clip);
        Assert.Equal(0.5, Assert.Single(list.OfType<PushOpacityCommand>()).Opacity);
    }

    private static DrawingNode CreateColorNode(byte red) =>
        new()
        {
            DrawAction = context =>
                context.FillRectangle(
                    new Rect(0, 0, 1, 1),
                    Color.FromSrgbBytes(red, 0, 0))
        };

    private static void DrawUnitRectangle(DrawingContext context) =>
        context.FillRectangle(
            new Rect(0, 0, 1, 1),
            Color.FromSrgbBytes(1, 1, 1));

    private static void AssertBounds(Rect expected, Rect actual)
    {
        Assert.Equal(expected.X, actual.X, 12);
        Assert.Equal(expected.Y, actual.Y, 12);
        Assert.Equal(expected.Width, actual.Width, 12);
        Assert.Equal(expected.Height, actual.Height, 12);
    }

    private static Rect RectFromCuts(
        IReadOnlyList<double> x,
        IReadOnlyList<double> y,
        int column,
        int row) =>
        new(
            x[column],
            y[row],
            x[column + 1] - x[column],
            y[row + 1] - y[row]);

    private static Image CreateImage(int width, int height) =>
        Image.FromRgba(new byte[checked(width * height * 4)], width, height);

    private static void Arrange(UIElement node, Rect bounds)
    {
        node.Measure(new Size(bounds.Width, bounds.Height));
        node.Arrange(bounds);
    }

    private sealed class DrawingNode : UIElement
    {
        internal Action<DrawingContext>? DrawAction { get; set; }

        protected override void DrawCore(DrawingContext context) =>
            DrawAction?.Invoke(context);
    }

    private sealed class DrawingRegion : Region
    {
        internal bool DrawBase { get; set; } = true;
        internal Action<DrawingContext>? DrawAction { get; set; }

        internal void Add(UIElement child) =>
            Children.Add(child);

        protected override void DrawCore(DrawingContext context)
        {
            if (DrawBase)
                base.DrawCore(context);
            DrawAction?.Invoke(context);
        }
    }

    private sealed class DrawingParent : Container
    {
        internal Action<DrawingContext>? DrawAction { get; set; }

        internal void Add(UIElement child) =>
            Children.Add(child);

        internal bool Remove(UIElement child) =>
            Children.Remove(child);

        internal void Clear() =>
            Children.Clear();

        protected override void DrawCore(DrawingContext context) =>
            DrawAction?.Invoke(context);
    }
}
