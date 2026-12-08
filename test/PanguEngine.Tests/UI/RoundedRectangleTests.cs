using System.Numerics;
using System.Runtime.InteropServices;
using PanguEngine.Graphics;
using PanguEngine.UI;
using PanguEngine.UI.Controls;
using PanguEngine.UI.Drawing;
using PanguEngine.UI.Drawing.Geometry;
using PanguEngine.UI.Rendering;
using PanguEngine.UI.Styling;
using Rectangle = PanguEngine.UI.Controls.Rectangle;

namespace PanguEngine.Tests.UI;

public sealed class RoundedRectangleTests
{
    [Fact]
    public void GpuStorageRecordsMatchShaderLayouts()
    {
        Assert.Equal(48, Marshal.SizeOf<GpuDrawData>());
        Assert.Equal(64, Marshal.SizeOf<GpuClipData>());
        Assert.Equal(32, Marshal.OffsetOf<GpuDrawData>(nameof(GpuDrawData.ClipIndex)).ToInt32());
        Assert.Equal(48, Marshal.OffsetOf<GpuClipData>(nameof(GpuClipData.ParentIndex)).ToInt32());
        Assert.Equal(52, Marshal.OffsetOf<GpuClipData>(nameof(GpuClipData.Exclude)).ToInt32());
    }

    [Fact]
    public void EllipticalRectangleFillUsesOneQuadAndUpdatesPhysicalRadii()
    {
        var shape = new Rectangle { RadiusX = 8, RadiusY = 3 };
        var commands = Record(shape, 32);
        var builder = Build(commands);
        Assert.Equal(4, builder.VertexCount);
        Assert.Equal(0, builder.CellCoverageEvaluations);
        AssertClipContainsShape(builder, new RoundedRectangle(new Rect(0, 0, 32, 32),
            new Point(8, 3), new Point(8, 3), new Point(8, 3), new Point(8, 3)));
        builder.Build(new DrawCommandList([
                new PushTransformCommand(new Point(2, 4), 1.5), .. commands, PopCommand.Instance
            ]),
            128, 128);
        Assert.Equal(4, builder.VertexCount);
        Assert.Equal(0, builder.CellCoverageEvaluations);
        AssertClipContainsShape(builder, new RoundedRectangle(new Rect(2, 4, 48, 48),
            new Point(12, 4.5), new Point(12, 4.5), new Point(12, 4.5), new Point(12, 4.5)));
        shape.RadiusY = 0;
        var square = Record(shape, 32);
        var squareBuilder = Build(square);
        AssertClipContainsShape(squareBuilder, new RoundedRectangle(new Rect(0, 0, 32, 32), CornerRadius.Zero));
        Assert.Equal(4, squareBuilder.VertexCount);
    }

    [Fact]
    public void RadiusChangesUpdateClipParameters()
    {
        var builder = new DrawBuilder();
        var fill = new FillRectangleCommand(new Rect(0, 0, 32, 32), Color.White);
        builder.Build(new DrawCommandList([Clip(new Rect(0, 0, 32, 32), 8), fill, PopCommand.Instance]), 64, 64);
        AssertClipContainsShape(builder, new RoundedRectangle(new Rect(0, 0, 32, 32), new CornerRadius(8)));
        builder.Build(new DrawCommandList([Clip(new Rect(0, 0, 32, 32), 16), fill, PopCommand.Instance]), 64, 64);
        AssertClipContainsShape(builder, new RoundedRectangle(new Rect(0, 0, 32, 32), new CornerRadius(16)));
        Assert.Equal(4, builder.VertexCount);
        Assert.Equal(0, builder.CellCoverageEvaluations);
    }

    [Theory]
    [InlineData(24)]
    [InlineData(1024)]
    public void RoundedSolidFillUsesOneQuadWithoutCpuCoverage(double size)
    {
        var commands = new List<DrawCommand>();
        new DrawingContext(commands).FillRoundedRectangle(
            new RoundedClipGeometry(new RoundedRectangle(new Rect(0, 0, size, size),
                new CornerRadius(size / 2))), new SolidColorBrush(Color.White));
        var builder = new DrawBuilder();
        builder.Build(new DrawCommandList(commands), 1200, 1200);
        Assert.Equal(4, builder.VertexCount);
        Assert.Equal(6, builder.IndexCount);
        Assert.Equal(0, builder.CellCoverageEvaluations);
        Assert.NotEqual(0u, builder.Vertices[0].DrawDataIndex);
    }

    [Fact]
    public void SolidBackgroundAndBorderShareOneAnalyticDecoration()
    {
        var builder = Build(Record(new TestRegion
        {
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(2),
            Background = new SolidColorBrush(255, 0, 0, 128),
            BorderBrush = new SolidColorBrush(0, 255, 0, 192)
        }, 32));
        Assert.Equal(4, builder.VertexCount);
        Assert.Equal(0, builder.CellCoverageEvaluations);
        var data = builder.DrawData[(int)builder.Vertices[0].DrawDataIndex];
        Assert.Equal(1u, data.Decoration);
        Assert.Equal(128 / 255f, data.Background.W);
        Assert.Equal(192 / 255f, data.Border.W);
        Assert.NotEqual(0u, data.OuterIndex);
        Assert.NotEqual(0u, data.InnerIndex);
    }

    [Fact]
    public void AnalyticDecorationKeepsLinearRgbAndOnlyScalesAlpha()
    {
        var color = Color.FromLinear(0.25f, 0.002f, 0.75f, 0.4f);
        var commands = Record(new TestRegion
        {
            Opacity = 0.5,
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(2),
            Background = new SolidColorBrush(color),
            BorderBrush = new SolidColorBrush(color)
        }, 32);
        var builder = new DrawBuilder();

        builder.Build(new DrawCommandList([.. commands]), 64, 64);

        var data = builder.DrawData[(int)builder.Vertices[0].DrawDataIndex];
        Assert.Equal(0.25f, data.Background.X);
        Assert.Equal(0.002f, data.Background.Y);
        Assert.Equal(0.75f, data.Border.Z);
        Assert.Equal(0.2f, data.Background.W);
        Assert.Equal(0.2f, data.Border.W);
    }

    [Fact]
    public void CornerRadiusRejectsInvalidLengths()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new CornerRadius(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CornerRadius(double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CornerRadius(1, 2, double.PositiveInfinity, 4));
        Assert.Equal(8, new CornerRadius(2, 4, 6, 8).BottomLeft);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(128, 0)]
    [InlineData(0, 192)]
    public void RoundedRegionDecorationHandlesTransparentBrushes(byte backgroundAlpha, byte borderAlpha)
    {
        var builder = Build(Record(new TestRegion
        {
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(2),
            Background = new SolidColorBrush(255, 0, 0, backgroundAlpha),
            BorderBrush = new SolidColorBrush(0, 255, 0, borderAlpha)
        }, 32));
        Assert.Equal(0, builder.CellCoverageEvaluations);
        if (backgroundAlpha == 0 && borderAlpha == 0)
        {
            Assert.Equal(0, builder.VertexCount);
            return;
        }

        Assert.Equal(4, builder.VertexCount);
        var data = builder.DrawData[(int)builder.Vertices[0].DrawDataIndex];
        Assert.Equal(1u, data.Decoration);
        Assert.Equal(backgroundAlpha == 0 ? Vector4.Zero : new Vector4(1, 0, 0, backgroundAlpha / 255f),
            data.Background);
        Assert.Equal(borderAlpha == 0 ? Vector4.Zero : new Vector4(0, 1, 0, borderAlpha / 255f), data.Border);
        Assert.NotEqual(0u, data.InnerIndex);
    }

    [Theory]
    [InlineData("2", 2, 2, 2, 2)]
    [InlineData("2px 4px", 2, 4, 2, 4)]
    [InlineData("2 4 6", 2, 4, 6, 4)]
    [InlineData("2 4 6 8", 2, 4, 6, 8)]
    public void CssExpandsCornersClockwise(string text, double tl, double tr, double br, double bl) =>
        Assert.Equal(new CornerRadius(tl, tr, br, bl), CssValueConverters.ParseCornerRadius(text));

    [Theory]
    [InlineData("20%")]
    [InlineData("2 / 4")]
    [InlineData("1 2 3 4 5")]
    public void CssRejectsUnsupportedSyntax(string text) =>
        Assert.Throws<FormatException>(() => CssValueConverters.ParseCornerRadius(text));

    [Fact]
    public void OversizedCornersShrinkTogether()
    {
        var rounded = new RoundedRectangle(new Rect(0, 0, 20, 10), new CornerRadius(20, 10, 10, 20));
        Assert.Equal(new Point(5, 5), rounded.TopLeft);
        Assert.Equal(new Point(2.5, 2.5), rounded.TopRight);
        Assert.False(rounded.Contains(new Point(0, 0)));
        Assert.True(rounded.Contains(new Point(10, 5)));
    }

    [Fact]
    public void UnequalBordersProduceNormalizedInnerEllipses()
    {
        var outer = new RoundedRectangle(new Rect(0, 0, 100, 100), new CornerRadius(50));
        var inner = outer.Deflate(new Rect(80, 2, 20, 96));
        Assert.Equal(Point.Zero, inner.TopLeft);
        Assert.True(inner.TopRight.X <= 20);
        Assert.True(inner.TopRight.Y + inner.BottomRight.Y <= 96);
    }

    [Fact]
    public void RectangleRadiusChangesItsHitGeometry()
    {
        var shape = new Rectangle();
        shape.Measure(new Size(40, 40));
        shape.Arrange(new Rect(0, 0, 40, 40));
        Assert.True(shape.Contains(new Point(1, 1)));
        shape.RadiusX = 20;
        shape.RadiusY = 20;
        shape.Measure(new Size(40, 40));
        shape.Arrange(new Rect(0, 0, 40, 40));
        Assert.False(shape.Contains(new Point(1, 1)));
        Assert.True(shape.Contains(new Point(20, 20)));
    }

    [Fact]
    public void DescendantsAreClippedOnlyWhenExplicitlyEnabled()
    {
        var parent = new TestRegion { CornerRadius = new CornerRadius(20) };
        var child = new TestRegion();
        parent.Add(child);
        parent.Measure(new Size(40, 40));
        parent.Arrange(new Rect(0, 0, 40, 40));
        Assert.Same(child, parent.HitTest(new Point(1, 1)));
        parent.ClipToBounds = true;
        Assert.Same(parent, parent.HitTest(new Point(1, 1)));
        Assert.Same(child, parent.HitTest(new Point(20, 20)));
        parent.CornerRadius = CornerRadius.Zero;
        Assert.Same(child, parent.HitTest(new Point(1, 1)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    public void RepeatingTheSameClipPreservesCoverageAndOneGpuConstraint(double radius)
    {
        DrawCommand clip = radius == 0
            ? new PushClipCommand(new Rect(0, 0, 8, 8))
            : Clip(new Rect(0, 0, 8, 8), radius);
        var mesh = new TriangleMesh([
            new Point(0, 0), new Point(8, 0),
            new Point(8, 8), new Point(0, 8)
        ], [0u, 1u, 2u, 0u, 2u, 3u]);
        var fill = new DrawGeometryCommand(mesh, Color.White);
        var once = Build(clip, fill, PopCommand.Instance);
        var twice = Build(clip, clip, fill, PopCommand.Instance, PopCommand.Instance);
        Assert.NotEmpty(once.Vertices.ToArray());
        for (var y = 0; y < 8; y++)
        for (var x = 0; x < 8; x++)
            Assert.Equal(SubmittedAlphaAt(once, x, y), SubmittedAlphaAt(twice, x, y), 6);

        var gpu = Build(clip, clip,
            new FillRectangleCommand(new Rect(0, 0, 8, 8), Color.White),
            PopCommand.Instance, PopCommand.Instance);
        Assert.Single(GetClips(gpu));
        AssertClipContainsShape(gpu, new RoundedRectangle(new Rect(0, 0, 8, 8), new CornerRadius(radius)));
        Assert.Equal(4, gpu.VertexCount);
        Assert.Equal(0, gpu.CellCoverageEvaluations);
    }

    [Fact]
    public void RoundedBorderSubmitsItsInnerContourAsAHole()
    {
        var outer = new RoundedRectangle(new Rect(0, 0, 12, 12), new CornerRadius(4));
        var inner = outer.Deflate(new Rect(2, 2, 8, 8));
        var builder = Build(
            new PushRoundedClipCommand(new RoundedClipGeometry(outer, inner)),
            new FillRectangleCommand(outer.Bounds, Color.White),
            PopCommand.Instance);
        AssertClipContainsShape(builder, inner, exclude: true);
        AssertClipContainsShape(builder, outer);
        Assert.Equal(4, builder.VertexCount);
        Assert.Equal(0, builder.CellCoverageEvaluations);
    }

    [Fact]
    public void AbsoluteTransformDoesNotMoveAnEstablishedRoundedClip()
    {
        var builder = Build(
            new PushTransformCommand(new Point(10, 10), 1),
            Clip(new Rect(0, 0, 8, 8), 4),
            new SetTransformCommand(Point.Zero, 1),
            new FillRectangleCommand(new Rect(0, 0, 32, 32), Color.White),
            PopCommand.Instance, PopCommand.Instance, PopCommand.Instance);
        var clipIndex = builder.DrawData[(int)builder.Vertices[0].DrawDataIndex].ClipIndex;
        AssertShape(builder.ClipData[(int)clipIndex],
            new RoundedRectangle(new Rect(10, 10, 8, 8), new CornerRadius(4)));
        Assert.Equal(10f, builder.Vertices[0].X);
        Assert.Equal(18f, builder.Vertices[2].X);
    }

    [Theory]
    [InlineData("radius-x: -1px")]
    [InlineData("radius-y: -2")]
    [InlineData("border-radius: -1")]
    public void NegativeCssRadiiUseStyleErrorWrapping(string declaration)
    {
        _ = new Rectangle();
        _ = new TestRegion();
        var rule = Assert.Single(StyleSheet.Parse($"* {{ {declaration}; }}").Rules);
        var type = declaration.StartsWith("border-radius", StringComparison.Ordinal)
            ? typeof(TestRegion)
            : typeof(Rectangle);
        Assert.Throws<StyleParseException>(() => rule.Bind(type));
    }

    [Fact]
    public void ExtremeBorderBackgroundStaysInsideOuterContour()
    {
        var outer = new RoundedRectangle(new Rect(0, 0, 100, 100), new CornerRadius(50));
        var inner = outer.Deflate(new Rect(80, 2, 20, 96));
        var builder = new DrawBuilder();
        builder.Build(new DrawCommandList([
            new PushRoundedClipCommand(new RoundedClipGeometry(inner, constraint: outer)),
            new FillRectangleCommand(inner.Bounds, Color.White),
            PopCommand.Instance
        ]), 128, 128);
        AssertClipContainsShape(builder, outer);
        AssertClipContainsShape(builder, inner);
        Assert.Equal(4, builder.VertexCount);
    }

    [Fact]
    public void EmptyAndExhaustedInnerBoundsHaveNoBackground()
    {
        var empty = new RoundedRectangle(Rect.Zero, new CornerRadius(10));
        Assert.Empty(empty.GetContour(1));
        var region = new TestRegion
        {
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(30),
            Background = new SolidColorBrush(Color.Red),
            BorderBrush = new SolidColorBrush(0, 255, 0, 128)
        };
        var builder = Build(Record(region, 20));
        var data = builder.DrawData[(int)builder.Vertices[0].DrawDataIndex];
        Assert.Equal(0u, data.InnerIndex);
        Assert.Equal(Vector4.Zero, data.Background);
        Assert.Equal(new Vector4(0, 1, 0, 128 / 255f), data.Border);
    }

    [Fact]
    public void ExhaustedBackgroundAndZeroThicknessBorderProduceNoQuads()
    {
        var exhausted = Build(Record(new TestRegion
        {
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(30),
            Background = new SolidColorBrush(Color.Red)
        }, 20));
        Assert.Equal(0, exhausted.VertexCount);
        var border = Build(Record(new TestRegion
        {
            CornerRadius = new CornerRadius(8),
            BorderBrush = new SolidColorBrush(Color.Red)
        }, 20));
        Assert.Equal(0, border.VertexCount);
    }

    [Fact]
    public void DescendantDrawingRespectsExplicitClipAndNestedHitBounds()
    {
        var outer = new TestRegion { CornerRadius = new CornerRadius(20) };
        var inner = new TestRegion { CornerRadius = new CornerRadius(10) };
        var child = new TestRegion { Background = new SolidColorBrush(Color.White) };
        outer.Add(inner);
        inner.Add(child);
        Assert.Equal(1f, SubmittedAlphaAt(Build(Record(outer, 40)), 0, 0));
        Assert.Same(child, outer.HitTest(new Point(1, 1)));
        outer.ClipToBounds = true;
        inner.ClipToBounds = true;
        var clipped = Build(Record(outer, 40));
        Assert.NotEqual(0u, clipped.Vertices[0].DrawDataIndex);
        Assert.Contains(GetClips(clipped), data => data.RadiusX == new Vector4(20));
        Assert.Contains(GetClips(clipped), data => data.RadiusX == new Vector4(10));
        Assert.Equal(0, clipped.CellCoverageEvaluations);
        Assert.Same(outer, outer.HitTest(new Point(1, 1)));
        Assert.Same(child, outer.HitTest(new Point(20, 20)));
    }

    [Fact]
    public void DifferentRoundedAndRectangularClipsIntersectAndPopRestoresState()
    {
        var fill = new FillRectangleCommand(new Rect(0, 0, 32, 32), Color.White);
        var builder = Build(Clip(new Rect(0, 0, 20, 20), 10),
            Clip(new Rect(10, 0, 20, 20), 10), new PushClipCommand(new Rect(0, 8, 32, 4)),
            fill, PopCommand.Instance, PopCommand.Instance, PopCommand.Instance);
        AssertClipContainsShape(builder, new RoundedRectangle(new Rect(0, 8, 32, 4), CornerRadius.Zero));
        AssertClipContainsShape(builder, new RoundedRectangle(new Rect(10, 0, 20, 20), new CornerRadius(10)));
        AssertClipContainsShape(builder,
            new RoundedRectangle(new Rect(0, 0, 20, 20), new CornerRadius(10)));
        var restored = Build(Clip(new Rect(0, 0, 20, 20), 10),
            Clip(new Rect(40, 40, 4, 4), 2), fill, PopCommand.Instance,
            fill, PopCommand.Instance);
        Assert.Equal(1f, SubmittedAlphaAt(restored, 10, 10));
        Assert.Equal(4, restored.VertexCount);
        AssertClipContainsShape(restored, new RoundedRectangle(new Rect(0, 0, 20, 20), new CornerRadius(10)));
    }

    [Fact]
    public void ChangingClipRadiusInvalidatesMeshCoverage()
    {
        var mesh = new TriangleMesh([
            new Point(0, 0), new Point(20, 0),
            new Point(20, 20), new Point(0, 20)
        ], [0u, 1u, 2u, 0u, 2u, 3u]);
        var command = new DrawGeometryCommand(mesh, Color.White);
        var builder = new DrawBuilder();
        builder.Build(new DrawCommandList([
            Clip(new Rect(0, 0, 20, 20), 2), command,
            PopCommand.Instance
        ]), 64, 64);
        var smallRadius = SubmittedAlphaAt(builder, 1, 1);
        builder.Build(new DrawCommandList([
            Clip(new Rect(0, 0, 20, 20), 10), command,
            PopCommand.Instance
        ]), 64, 64);
        Assert.True(smallRadius > SubmittedAlphaAt(builder, 1, 1));
        Assert.Equal(1f, SubmittedAlphaAt(builder, 10, 10));
        Assert.All(builder.Vertices.ToArray(), vertex => Assert.Equal(0u, vertex.DrawDataIndex));
        Assert.True(builder.CellCoverageEvaluations > 0);
    }

    [Fact]
    public void RectangleColorsAndRadiiUpdateDrawing()
    {
        var shape = new Rectangle
        {
            RadiusX = 10, RadiusY = 10,
            Stroke = new SolidColorBrush(Color.Red), StrokeThickness = 2
        };
        var initial = Build(Record(shape, 20));
        var initialData = initial.DrawData[(int)initial.Vertices[0].DrawDataIndex];
        shape.Fill = new SolidColorBrush(Color.Lime);
        var recolored = Build(Record(shape, 20));
        var recoloredData = recolored.DrawData[(int)recolored.Vertices[0].DrawDataIndex];
        Assert.Equal(new Vector4(0, 1, 0, 1), recoloredData.Background);
        Assert.Equal(initialData.Border, recoloredData.Border);
        shape.RadiusX = 2;
        var changed = Build(Record(shape, 20));
        var changedData = changed.DrawData[(int)changed.Vertices[0].DrawDataIndex];
        Assert.NotEqual(initial.ClipData[(int)initialData.OuterIndex].RadiusX,
            changed.ClipData[(int)changedData.OuterIndex].RadiusX);
        Assert.Equal(4, changed.VertexCount);
    }

    [Theory]
    [InlineData(32, false)]
    [InlineData(1024, false)]
    [InlineData(32, true)]
    [InlineData(1024, true)]
    public void EllipticalRectangleUsesBoundedQuadsAndSkipsLargeStrokeHoles(double size, bool filled)
    {
        var commands = Record(new Rectangle
        {
            RadiusX = 12, RadiusY = 5, Fill = filled ? new SolidColorBrush(32, 53, 83) : null,
            Stroke = new SolidColorBrush(79, 141, 245), StrokeThickness = 4
        }, size);
        var builder = new DrawBuilder();
        builder.Build(new DrawCommandList([.. commands]), 1200, 1200);
        var split = !filled && size == 1024;
        Assert.Equal(split ? 16 : 4, builder.VertexCount);
        Assert.Equal(split ? 24 : 6, builder.IndexCount);
        Assert.Equal(0, builder.CellCoverageEvaluations);
        Assert.Single(builder.Batches.ToArray());
        if (split)
            Assert.Equal(0f, SubmittedAlphaAt(builder, 512, 512));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EllipticalStrokeScalesWidthAndCenterlineAndRetainsEstablishedClip(bool filled)
    {
        var commands = Record(new Rectangle
        {
            RadiusX = 8, RadiusY = 3, Fill = filled ? new SolidColorBrush(0, 255, 0, 192) : null,
            Stroke = new SolidColorBrush(255, 0, 0, 128), StrokeThickness = 4
        }, 32);
        var builder = Build([
            Clip(new Rect(0, 0, 32, 32), 8),
            new SetTransformCommand(new Point(2, 4), 1.5), .. commands,
            PopCommand.Instance, PopCommand.Instance
        ]);
        Assert.Equal(4, builder.VertexCount);
        Assert.Equal(0, builder.CellCoverageEvaluations);
        var data = builder.DrawData[(int)builder.Vertices[0].DrawDataIndex];
        Assert.Equal(2u, data.Decoration);
        Assert.Equal(BitConverter.SingleToUInt32Bits(3f), data.InnerIndex);
        Assert.Equal(filled ? new Vector4(0, 1, 0, 192 / 255f) : Vector4.Zero, data.Background);
        Assert.Equal(128 / 255f, data.Border.W);
        AssertShape(builder.ClipData[(int)data.OuterIndex], new RoundedRectangle(new Rect(5, 7, 42, 42),
            new Point(12, 4.5), new Point(12, 4.5), new Point(12, 4.5), new Point(12, 4.5)));
        AssertShape(builder.ClipData[(int)data.ClipIndex],
            new RoundedRectangle(new Rect(0, 0, 32, 32), new CornerRadius(8)));
    }

    [Theory]
    [InlineData(8, 3, 32)]
    [InlineData(0, 0, 32)]
    public void CollapsedRectangleStrokesRetainGeometry(double radiusX, double radiusY, double thickness)
    {
        var commands = Record(new Rectangle
        {
            RadiusX = radiusX, RadiusY = radiusY, Fill = null,
            Stroke = new SolidColorBrush(Color.White), StrokeThickness = thickness,
            StrokeLineJoin = StrokeLineJoin.Bevel
        }, 32);
        Assert.Equal(0, Build(commands).VertexCount);
    }

    [Theory]
    [InlineData(StrokeLineJoin.Miter, 4, 3)]
    [InlineData(StrokeLineJoin.Miter, 1, 4)]
    [InlineData(StrokeLineJoin.Bevel, 4, 4)]
    [InlineData(StrokeLineJoin.Round, 4, 5)]
    public void StraightRectangleUsesAnalyticStrokeAndPreservesJoin(StrokeLineJoin join, double miterLimit, uint mode)
    {
        var commands = Record(new Rectangle
        {
            Fill = new SolidColorBrush(255, 0, 0, 128), Stroke = new SolidColorBrush(0, 0, 255, 192),
            StrokeThickness = 4, StrokeLineJoin = join, StrokeMiterLimit = miterLimit
        }, 32);
        var builder = Build(commands);
        Assert.Equal(4, builder.VertexCount);
        Assert.Equal(6, builder.IndexCount);
        Assert.Equal(0, builder.CellCoverageEvaluations);
        var data = builder.DrawData[(int)builder.Vertices[0].DrawDataIndex];
        Assert.Equal(mode, data.Decoration);
        AssertShape(builder.ClipData[(int)data.OuterIndex],
            new RoundedRectangle(new Rect(2, 2, 28, 28), CornerRadius.Zero));
        Assert.Equal(BitConverter.SingleToUInt32Bits(2f), data.InnerIndex);
        Assert.Equal(128 / 255f, data.Background.W);
        Assert.Equal(192 / 255f, data.Border.W);
    }

    [Theory]
    [InlineData(0, 3)]
    [InlineData(8, 0)]
    public void AZeroRadiusAxisUsesStraightRectangleGpuPath(double radiusX, double radiusY)
    {
        var commands = Record(new Rectangle
        {
            RadiusX = radiusX, RadiusY = radiusY, Fill = null,
            Stroke = new SolidColorBrush(Color.White), StrokeThickness = 4
        }, 32);
        var builder = Build(commands);
        Assert.Equal(4, builder.VertexCount);
        Assert.Equal(0, builder.CellCoverageEvaluations);
        Assert.Equal(3u, builder.DrawData[(int)builder.Vertices[0].DrawDataIndex].Decoration);
    }

    [Theory]
    [InlineData(0, 0, StrokeLineJoin.Miter)]
    [InlineData(0, 0, StrokeLineJoin.Bevel)]
    [InlineData(0, 0, StrokeLineJoin.Round)]
    [InlineData(12, 5, StrokeLineJoin.Miter)]
    public void StrokeOnlyRectangleQuadsSkipSafeHoleWithoutOverlap(double radiusX, double radiusY, StrokeLineJoin join)
    {
        var builder = new DrawBuilder();
        builder.Build(new DrawCommandList([
            .. Record(new Rectangle
            {
                RadiusX = radiusX, RadiusY = radiusY, Fill = null,
                Stroke = new SolidColorBrush(255, 255, 255, 128), StrokeThickness = 4, StrokeLineJoin = join
            }, 128)
        ]), 160, 160);
        Assert.Equal(16, builder.VertexCount);
        Assert.Equal(24, builder.IndexCount);
        Assert.Single(builder.Batches.ToArray());
        Assert.Equal(0, builder.CellCoverageEvaluations);
        Assert.Equal(0f, SubmittedAlphaAt(builder, 64, 64));
        for (var y = 0; y < 130; y++)
        for (var x = 0; x < 130; x++)
            Assert.InRange(SubmittedAlphaAt(builder, x, y), 0, 1);
        foreach (var vertex in builder.Vertices)
            Assert.Equal(builder.Vertices[0].DrawDataIndex, vertex.DrawDataIndex);
    }

    [Fact]
    public void AViewportEntirelyInsideTheStrokeHoleSubmitsNoQuads()
    {
        var builder = Build([
            new PushTransformCommand(new Point(-400, -400), 1),
            .. Record(new Rectangle
            {
                RadiusX = 12, RadiusY = 5, Fill = null,
                Stroke = new SolidColorBrush(Color.White), StrokeThickness = 4
            }, 1024),
            PopCommand.Instance
        ]);
        Assert.Equal(0, builder.VertexCount);
        Assert.Equal(0, builder.IndexCount);
        Assert.Equal(0, builder.CellCoverageEvaluations);
    }

    [Fact]
    public void ALineCenterlineRetainsItsGeometryStroke()
    {
        var shape = new Rectangle
        {
            RadiusX = 8, RadiusY = 3, Fill = null,
            Stroke = new SolidColorBrush(Color.White), StrokeThickness = 32
        };
        shape.Measure(new Size(32, 64));
        shape.Arrange(new Rect(0, 0, 32, 64));
        var commands = new List<DrawCommand>();
        shape.AppendDrawCommands(commands, 1);
        var builder = Build([.. commands]);
        Assert.True(builder.VertexCount > 0);
        Assert.True(builder.CellCoverageEvaluations > 0);
        Assert.All(builder.Vertices.ToArray(), vertex => Assert.Equal(0u, vertex.DrawDataIndex));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ZeroWidthRoundedStrokeSubmitsOnlyItsFill(bool filled)
    {
        var builder = Build(Record(new Rectangle
        {
            RadiusX = 8, RadiusY = 3, Fill = filled ? new SolidColorBrush(Color.Red) : null,
            Stroke = new SolidColorBrush(Color.White), StrokeThickness = 0
        }, 32));
        Assert.Equal(filled ? 4 : 0, builder.VertexCount);
        Assert.Equal(0, builder.CellCoverageEvaluations);
    }

    [Theory]
    [InlineData(StrokeLineJoin.Miter)]
    [InlineData(StrokeLineJoin.Round)]
    [InlineData(StrokeLineJoin.Bevel)]
    public void ThickRoundedStrokeRetainsNormalizedCenterlineAndWidth(StrokeLineJoin join)
    {
        var commands = Record(new Rectangle
        {
            RadiusX = 12, RadiusY = 5, Fill = null,
            Stroke = new SolidColorBrush(Color.White), StrokeThickness = 24, StrokeLineJoin = join
        }, 32);
        var builder = Build(commands);
        var data = builder.DrawData[(int)builder.Vertices[0].DrawDataIndex];
        var radius = new Point(12, 5);
        AssertShape(builder.ClipData[(int)data.OuterIndex],
            new RoundedRectangle(new Rect(12, 12, 8, 8), radius, radius, radius, radius));
        Assert.Equal(4, builder.VertexCount);
        Assert.Equal(0, builder.CellCoverageEvaluations);
        Assert.Equal(BitConverter.SingleToUInt32Bits(12f),
            builder.DrawData[(int)builder.Vertices[0].DrawDataIndex].InnerIndex);
    }

    [Fact]
    public void RoundedShapeJointDrawRetainsIndependentColorsAndOpacity()
    {
        var commands = Record(new Rectangle
        {
            RadiusX = 8, RadiusY = 3, Opacity = 0.5,
            Fill = new SolidColorBrush(255, 0, 0, 128),
            Stroke = new SolidColorBrush(0, 0, 255, 192), StrokeThickness = 4
        }, 32);
        var builder = Build(commands);
        Assert.Equal(4, builder.VertexCount);
        Assert.Equal(6, builder.IndexCount);
        Assert.Equal(0, builder.CellCoverageEvaluations);
        var data = builder.DrawData[(int)builder.Vertices[0].DrawDataIndex];
        Assert.Equal(2u, data.Decoration);
        Assert.Equal(new Vector4(1, 0, 0, 64 / 255f), data.Background);
        Assert.Equal(new Vector4(0, 0, 1, 96 / 255f), data.Border);
        Assert.Equal(BitConverter.SingleToUInt32Bits(2f), data.InnerIndex);
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(128, 0, 4)]
    [InlineData(0, 192, 4)]
    public void RoundedShapeJointDrawHandlesTransparentBrushes(byte fillAlpha, byte strokeAlpha, int vertexCount)
    {
        var builder = Build(Record(new Rectangle
        {
            RadiusX = 8, RadiusY = 3, Fill = new SolidColorBrush(255, 0, 0, fillAlpha),
            Stroke = new SolidColorBrush(0, 0, 255, strokeAlpha), StrokeThickness = 4
        }, 32));
        Assert.Equal(vertexCount, builder.VertexCount);
        Assert.Equal(0, builder.CellCoverageEvaluations);
    }

    [Theory]
    [InlineData(ImageSamplingMode.Nearest, 0)]
    [InlineData(ImageSamplingMode.Nearest, 4)]
    [InlineData(ImageSamplingMode.Linear, 0)]
    [InlineData(ImageSamplingMode.Linear, 4)]
    public void ClippedImagesRetainOriginalUvAndClamp(ImageSamplingMode sampling, double radius)
    {
        using var resources = new RenderResourcesContext();
        resources.Images.Resolve(Image.FromRgba(new byte[4], 1, 1));
        var image = Image.FromRgba(new byte[64], 4, 4);
        var binding = Assert.IsType<TextureBinding>(resources.Images.Resolve(image));
        var builder = new DrawBuilder();
        builder.Build(new DrawCommandList([
                radius == 0 ? new PushClipCommand(new Rect(0, 0, 8, 8)) : Clip(new Rect(0, 0, 8, 8), radius),
                new DrawImageCommand(new Rect(-2, 0, 8, 8), image, new Rect(1, 1, 2, 2), sampling),
                PopCommand.Instance
            ]), 64, 64,
            resources.Images);
        Assert.NotEmpty(builder.Vertices.ToArray());
        Assert.Equal(4, builder.VertexCount);
        Assert.Equal(0, builder.CellCoverageEvaluations);
        foreach (var vertex in builder.Vertices)
        {
            Assert.Equal((binding.Region.X + 1 + (vertex.X + 2) / 4) / binding.TextureWidth, vertex.U, 6);
            Assert.Equal((binding.Region.Y + 1 + vertex.Y / 4) / binding.TextureHeight, vertex.V, 6);
            Assert.Equal((binding.Region.X + 1.5f) / binding.TextureWidth, vertex.ClampMinU);
            Assert.Equal((binding.Region.Y + 1.5f) / binding.TextureHeight, vertex.ClampMinV);
            Assert.Equal((binding.Region.X + 2.5f) / binding.TextureWidth, vertex.ClampMaxU);
            Assert.Equal((binding.Region.Y + 2.5f) / binding.TextureHeight, vertex.ClampMaxV);
            Assert.Equal(sampling == ImageSamplingMode.Nearest ? MaterialKind.ImageNearest : MaterialKind.ImageLinear,
                vertex.MaterialKind);
            Assert.Equal(binding.TextureIndex, vertex.TextureIndex);
        }
    }

    [Theory]
    [InlineData(ImageSamplingMode.Nearest, false)]
    [InlineData(ImageSamplingMode.Linear, false)]
    [InlineData(ImageSamplingMode.Nearest, true)]
    [InlineData(ImageSamplingMode.Linear, true)]
    public void NineSliceFractionalPartitionsCoverTheInteriorOnce(ImageSamplingMode sampling, bool border)
    {
        using var resources = new RenderResourcesContext();
        var image = Image.FromRgba(new byte[256], 8, 8);
        var brush = new NineSliceImageBrush(image, new ImageSlice(2), samplingMode: sampling);
        var outer = new RoundedRectangle(new Rect(0.25, 0.25, 20, 20), new CornerRadius(6));
        var geometry = new RoundedClipGeometry(outer, border ? outer.Deflate(new Rect(3.5, 3.5, 13.5, 13.5)) : null);
        var commands = new List<DrawCommand>();
        var context = new DrawingContext(commands);
        using (context.PushTransform(Point.Zero, 1.25))
        {
            if (border)
                context.FillRoundedBorder(geometry, brush);
            else
                context.FillRoundedRectangle(geometry, brush);
        }

        var textured = new DrawBuilder();
        textured.Build(new DrawCommandList(commands), 64, 64,
            resources.Images);
        Assert.InRange(textured.VertexCount, 4, 36);
        Assert.Equal(0, textured.CellCoverageEvaluations);
        for (var y = 0; y < 28; y++)
        for (var x = 0; x < 28; x++)
        {
            var submittedAlpha = SubmittedAlphaAt(textured, x, y);
            Assert.InRange(submittedAlpha, 0, 1);
            var local = new Point((x + 0.5) / 1.25, (y + 0.5) / 1.25);
            if (outer.Contains(local) && !(geometry.Inner?.Contains(local) ?? false))
                Assert.Equal(1f, submittedAlpha);
        }
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void NineSlicePartitionsPreserveFractionalAncestorClipEdges(bool horizontal, bool clipAtStart)
    {
        using var resources = new RenderResourcesContext();
        var image = Image.FromRgba(new byte[256], 8, 8);
        var binding = Assert.IsType<TextureBinding>(resources.Images.Resolve(image));
        var brush = new NineSliceImageBrush(image, new ImageSlice(2));
        var origin = clipAtStart ? 0.75 : 0.25;
        var outer = new RoundedRectangle(new Rect(origin, origin, 20, 20), new CornerRadius(1));
        var ancestor = horizontal
            ? clipAtStart ? new Rect(2.8, 0, 29.2, 32) : new Rect(0, 0, 2.2, 32)
            : clipAtStart
                ? new Rect(0, 2.8, 32, 29.2)
                : new Rect(0, 0, 32, 2.2);
        var commands = new List<DrawCommand>();
        var context = new DrawingContext(commands);
        using (context.PushClip(ancestor))
            context.FillRoundedRectangle(new RoundedClipGeometry(outer), brush);
        var builder = new DrawBuilder();
        builder.Build(new DrawCommandList(commands), 64, 64,
            resources.Images);

        var x = horizontal ? 2 : 10;
        var y = horizontal ? 10 : 2;
        var vertexIndex = Assert.Single(Enumerable.Range(0, builder.VertexCount / 4)
            .Select(index => index * 4)
            .Where(index => x + 0.5 >= builder.Vertices[index].X && x + 0.5 < builder.Vertices[index + 2].X &&
                            y + 0.5 >= builder.Vertices[index].Y && y + 0.5 < builder.Vertices[index + 2].Y));
        Assert.Equal(1f, SubmittedAlphaAt(builder, x, y));
        AssertClipContainsShape(builder, new RoundedRectangle(ancestor, CornerRadius.Zero), vertexIndex: vertexIndex);
        for (var i = vertexIndex; i < vertexIndex + 4; i++)
        {
            var vertex = builder.Vertices[i];
            var coordinate = horizontal ? vertex.X : vertex.Y;
            var source = clipAtStart ? coordinate - origin : 2 + (coordinate - 2.25) / 4;
            Assert.Equal(source / binding.TextureWidth, horizontal ? vertex.U : vertex.V, 6);
            Assert.Equal((clipAtStart ? 0.5f : 2.5f) / binding.TextureWidth,
                horizontal ? vertex.ClampMinU : vertex.ClampMinV);
            Assert.Equal((clipAtStart ? 1.5f : 5.5f) / binding.TextureWidth,
                horizontal ? vertex.ClampMaxU : vertex.ClampMaxV);
        }

        Assert.Equal(0, builder.CellCoverageEvaluations);
        Assert.Single(builder.Batches.ToArray());
    }

    [Theory]
    [InlineData(ImageStretch.None)]
    [InlineData(ImageStretch.Fill)]
    [InlineData(ImageStretch.Uniform)]
    [InlineData(ImageStretch.UniformToFill)]
    public void RoundedBrushRetainsStretchDestinationAndSource(ImageStretch stretch)
    {
        var image = Image.FromRgba(new byte[128], 8, 4);
        var brush = new ImageBrush(image, stretch);
        var bounds = new Rect(0, 0, 20, 20);
        var square = new List<DrawCommand>();
        new DrawingContext(square).FillRectangle(bounds, brush);
        var rounded = new List<DrawCommand>();
        new DrawingContext(rounded).FillRoundedRectangle(
            new RoundedClipGeometry(new RoundedRectangle(bounds, new CornerRadius(6))), brush);
        var expected = Assert.Single(square.OfType<DrawImageCommand>());
        var actual = Assert.Single(rounded.OfType<DrawImageCommand>());
        Assert.Equal(expected.Bounds, actual.Bounds);
        Assert.Equal(expected.SourceRect, actual.SourceRect);
        Assert.Equal(expected.SamplingMode, actual.SamplingMode);
    }

    [Fact]
    public void ReusedBuilderDoesNotRetainPreviousImageClip()
    {
        using var resources = new RenderResourcesContext();
        var image = Image.FromRgba(new byte[64], 4, 4);
        var commands = new DrawCommandList([
            Clip(new Rect(0, 0, 20, 20), 6),
            new DrawImageCommand(new Rect(0, 0, 8, 20), image, image.FullSourceRect, ImageSamplingMode.Linear),
            new DrawImageCommand(new Rect(8, 0, 12, 20), image, image.FullSourceRect, ImageSamplingMode.Linear),
            PopCommand.Instance
        ]);
        var builder = new DrawBuilder();
        builder.Build(commands, 64, 64, resources.Images);
        Assert.Equal(8, builder.VertexCount);
        builder.Build(new DrawCommandList([
            new DrawImageCommand(new Rect(24, 0, 4, 4), image, image.FullSourceRect, ImageSamplingMode.Linear)
        ]), 64, 64, resources.Images);
        Assert.Equal(4, builder.VertexCount);
        Assert.Equal(24f, builder.Vertices[0].X);
        Assert.Equal(28f, builder.Vertices[2].X);
        Assert.Equal(0u, builder.DrawData[(int)builder.Vertices[0].DrawDataIndex].ClipIndex);
        Assert.Equal(0, builder.CellCoverageEvaluations);
    }

    [Fact]
    public void RectangularAndRoundedClipsShareOneParameterBatch()
    {
        var builder = Build(new PushClipCommand(new Rect(4, 4, 56, 56)),
            new FillRectangleCommand(new Rect(8, 8, 4, 4), Color.Red),
            Clip(new Rect(16, 16, 16, 16), 8),
            new FillRectangleCommand(new Rect(0, 0, 64, 64), Color.Lime), PopCommand.Instance,
            Clip(new Rect(36, 16, 16, 16), 8),
            new FillRectangleCommand(new Rect(0, 0, 64, 64), Color.Blue), PopCommand.Instance,
            PopCommand.Instance);
        var batch = Assert.Single(builder.Batches.ToArray());
        Assert.Equal(new Scissor(0, 0, 64, 64), batch.Scissor);
        Assert.Equal((uint)builder.IndexCount, batch.IndexCount);
        Assert.Equal(12, builder.VertexCount);
        AssertClipContainsShape(builder, new RoundedRectangle(new Rect(16, 16, 16, 16), new CornerRadius(8)),
            vertexIndex: 4);
        AssertClipContainsShape(builder, new RoundedRectangle(new Rect(36, 16, 16, 16), new CornerRadius(8)),
            vertexIndex: 8);
        Assert.Equal(0, builder.CellCoverageEvaluations);
        Assert.Equal(0f, SubmittedAlphaAt(builder, 4, 4));
        Assert.Equal(1f, SubmittedAlphaAt(builder, 24, 24));
        Assert.Equal(1f, SubmittedAlphaAt(builder, 44, 24));
    }

    [Fact]
    public void RectangleInsideRoundedClipIsBakedIntoGeometry()
    {
        var builder = Build(Clip(new Rect(0, 0, 32, 32), 8),
            new PushClipCommand(new Rect(12, 12, 4, 4)),
            new FillRectangleCommand(new Rect(0, 0, 32, 32), Color.White),
            PopCommand.Instance, PopCommand.Instance);
        Assert.Equal(new Scissor(0, 0, 64, 64), Assert.Single(builder.Batches.ToArray()).Scissor);
        Assert.Equal(4, builder.VertexCount);
        Assert.Equal(1f, SubmittedAlphaAt(builder, 14, 14));
        Assert.Equal(0f, SubmittedAlphaAt(builder, 10, 14));
        Assert.Equal(12f, builder.Vertices[0].X);
        Assert.Equal(16f, builder.Vertices[2].X);
    }

    [Fact]
    public void BakedRectangleClipKeepsImageUvAndAtlasClamp()
    {
        using var resources = new RenderResourcesContext();
        var image = Image.FromRgba(new byte[64], 4, 4);
        var binding = Assert.IsType<TextureBinding>(resources.Images.Resolve(image));
        var builder = new DrawBuilder();
        builder.Build(new DrawCommandList([
                Clip(new Rect(0, 0, 32, 32), 8),
                new PushClipCommand(new Rect(12, 12, 4, 4)),
                new DrawImageCommand(new Rect(0, 0, 32, 32), image, image.FullSourceRect, ImageSamplingMode.Linear),
                PopCommand.Instance, PopCommand.Instance
            ]), 64, 64,
            resources.Images);
        Assert.Equal(4, builder.VertexCount);
        Assert.Equal(12f, builder.Vertices[0].X);
        Assert.Equal(1.5f / binding.TextureWidth, builder.Vertices[0].U);
        Assert.Equal(1.5f / binding.TextureHeight, builder.Vertices[0].V);
        Assert.Equal(2f / binding.TextureWidth, builder.Vertices[2].U);
        Assert.Equal(2f / binding.TextureHeight, builder.Vertices[2].V);
        Assert.Equal(0.5f / binding.TextureWidth, builder.Vertices[0].ClampMinU);
        Assert.Equal(3.5f / binding.TextureWidth, builder.Vertices[0].ClampMaxU);
        Assert.Equal(new Scissor(0, 0, 64, 64), Assert.Single(builder.Batches.ToArray()).Scissor);
    }

    [Fact]
    public void StraightMiddleHeightDoesNotMultiplyRoundedDecorationVertices()
    {
        var shortCount = BuildDecoration(96).VertexCount;
        var tallCount = BuildDecoration(1024).VertexCount;
        Assert.Equal(8, shortCount);
        Assert.Equal(shortCount, tallCount);

        static DrawBuilder BuildDecoration(double height)
        {
            var outer = new RoundedRectangle(new Rect(0, 0, 160, height), new CornerRadius(24));
            var inner = outer.Deflate(new Rect(6, 6, 148, height - 12));
            var builder = new DrawBuilder();
            builder.Build(new DrawCommandList([
                new PushRoundedClipCommand(new RoundedClipGeometry(inner, constraint: outer)),
                new FillRectangleCommand(inner.Bounds, Color.FromSrgbBytes(32, 53, 83)), PopCommand.Instance,
                new PushRoundedClipCommand(new RoundedClipGeometry(outer, inner)),
                new FillRectangleCommand(outer.Bounds, Color.FromSrgbBytes(79, 141, 245)), PopCommand.Instance
            ]), 256, 1200);
            return builder;
        }
    }

    [Fact]
    public void PhysicalIntersectionTracksParentAndTransformChanges()
    {
        var geometry = new RoundedClipGeometry(
            new RoundedRectangle(new Rect(0, 0, 20, 20), new CornerRadius(6)));
        var parent = new ConvexClip(ConvexClip.Rectangle(new Rect(0, 0, 16, 20)));
        var first = geometry.GetPhysicalClip(1, 0, 0, parent);
        var equivalentParent = new ConvexClip(parent.Outer.ToArray());
        Assert.True(geometry.GetPhysicalClip(1, 0, 0, equivalentParent).Contains(new Rect(10, 8, 2, 2)));
        var narrower = new ConvexClip(ConvexClip.Rectangle(new Rect(0, 0, 8, 20)));
        var changed = geometry.GetPhysicalClip(1, 0, 0, narrower);
        Assert.True(first.Contains(new Rect(10, 8, 2, 2)));
        Assert.False(changed.Contains(new Rect(10, 8, 2, 2)));
        Assert.True(changed.Contains(new Rect(4, 8, 2, 2)));
        Assert.False(geometry.GetPhysicalClip(1, 10, 0, narrower).Contains(new Rect(4, 8, 2, 2)));
    }

    [Fact]
    public void BorderOnlyDecorationUsesNonOverlappingQuadsAroundItsSafeHole()
    {
        var builder = new DrawBuilder();
        builder.Build(new DrawCommandList(Record(new TestRegion
        {
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(2),
            BorderBrush = new SolidColorBrush(255, 255, 255, 128)
        }, 128).ToList()), 160, 160);
        Assert.Equal(16, builder.VertexCount);
        var draw = builder.DrawData[(int)builder.Vertices[0].DrawDataIndex];
        Assert.Equal(128 / 255f, draw.Border.W);
        Assert.Equal(0f, draw.Background.W);
        for (var y = 0; y < 130; y++)
        for (var x = 0; x < 130; x++)
            Assert.InRange(SubmittedAlphaAt(builder, x, y), 0, 1);
        Assert.Equal(0f, SubmittedAlphaAt(builder, 64, 64));
        Assert.All(builder.Vertices.ToArray(), vertex =>
            Assert.Equal(builder.Vertices[0].DrawDataIndex, vertex.DrawDataIndex));
        Assert.Equal(0, builder.CellCoverageEvaluations);
    }

    [Fact]
    public void RectangularClipMatchesTheZeroRadiusGpuClip()
    {
        var bounds = new Rect(1.25, 2.5, 20.75, 21.25);
        var fill = new FillRectangleCommand(new Rect(0, 0, 32, 32), Color.White);
        var rectangle = Build(new PushClipCommand(bounds), fill, PopCommand.Instance);
        var rounded = Build(Clip(bounds, 0), fill, PopCommand.Instance);
        Assert.Equal(rounded.Vertices.ToArray().Select(vertex => (vertex.X, vertex.Y, vertex.A)),
            rectangle.Vertices.ToArray().Select(vertex => (vertex.X, vertex.Y, vertex.A)));
        AssertClipContainsShape(rectangle, new RoundedRectangle(bounds, CornerRadius.Zero));
        AssertClipContainsShape(rounded, new RoundedRectangle(bounds, CornerRadius.Zero));
        Assert.Equal(0, rectangle.CellCoverageEvaluations);
    }

    [Fact]
    public void RectangularAndRoundedClipsShareBatchWithoutReorderingMaterials()
    {
        using var resources = new RenderResourcesContext();
        var image = Image.FromRgba(new byte[4], 1, 1);
        var builder = new DrawBuilder();
        builder.Build(new DrawCommandList([
            new PushClipCommand(new Rect(0, 0, 8, 8)),
            new FillRectangleCommand(new Rect(0, 0, 8, 8), Color.Red), PopCommand.Instance,
            Clip(new Rect(12, 0, 8, 8), 4),
            new DrawImageCommand(new Rect(12, 0, 8, 8), image, image.FullSourceRect, ImageSamplingMode.Linear),
            PopCommand.Instance,
            new FillRectangleCommand(new Rect(24, 0, 4, 4), Color.Lime)
        ]), 64, 64, resources.Images);
        var binding = Assert.IsType<TextureBinding>(resources.Images.Resolve(image));
        Assert.Equal(12, builder.VertexCount);
        Assert.Equal(18u, Assert.Single(builder.Batches.ToArray()).IndexCount);
        AssertClipContainsShape(builder, new RoundedRectangle(new Rect(0, 0, 8, 8), CornerRadius.Zero));
        AssertClipContainsShape(builder, new RoundedRectangle(new Rect(12, 0, 8, 8), new CornerRadius(4)),
            vertexIndex: 4);
        Assert.Equal(0u, builder.Vertices[8].DrawDataIndex);
        Assert.Equal(MaterialKind.Solid, builder.Vertices[0].MaterialKind);
        Assert.Equal(MaterialKind.ImageLinear, builder.Vertices[4].MaterialKind);
        Assert.Equal(binding.TextureIndex, builder.Vertices[4].TextureIndex);
        Assert.Equal(MaterialKind.Solid, builder.Vertices[8].MaterialKind);
        Assert.Equal(1f, builder.Vertices[8].G);
        Assert.Equal(0, builder.CellCoverageEvaluations);
    }

    [Fact]
    public void RectangularClipKeepsCpuGeometryCoverageAndSharesTheAnalyticBatch()
    {
        var mesh = new TriangleMesh([
            new Point(0, 0), new Point(4, 0),
            new Point(4, 4), new Point(0, 4)
        ], [0u, 1u, 2u, 0u, 2u, 3u]);
        var builder = Build(new PushClipCommand(new Rect(0.25, 0.25, 1.5, 1.5)),
            new FillRectangleCommand(new Rect(0, 0, 4, 4), Color.Red),
            new DrawGeometryCommand(mesh, Color.Lime), PopCommand.Instance,
            new FillRectangleCommand(new Rect(8, 8, 2, 2), Color.Blue));
        Assert.NotEqual(0u, builder.Vertices[0].DrawDataIndex);
        Assert.Equal(1f, builder.Vertices[0].A);
        var geometry = builder.Vertices.ToArray().Where(vertex => vertex.G == 1).ToArray();
        Assert.NotEmpty(geometry);
        Assert.All(geometry, vertex =>
        {
            Assert.Equal(0u, vertex.DrawDataIndex);
            Assert.Equal(0.5625f, vertex.A, 6);
        });
        Assert.Equal(0u, builder.Vertices[^1].DrawDataIndex);
        Assert.True(builder.CellCoverageEvaluations > 0);
        var batch = Assert.Single(builder.Batches.ToArray());
        Assert.Equal(new Scissor(0, 0, 64, 64), batch.Scissor);
        Assert.Equal((uint)builder.IndexCount, batch.IndexCount);
    }

    private static PushRoundedClipCommand Clip(Rect bounds, double radius) =>
        new(new RoundedClipGeometry(new RoundedRectangle(bounds, new CornerRadius(radius))));

    private static DrawCommand[] Record(UIElement node, double size)
    {
        node.Measure(new Size(size, size));
        node.Arrange(new Rect(0, 0, size, size));
        var commands = new List<DrawCommand>();
        node.AppendDrawCommands(commands, 1);
        return commands.ToArray();
    }

    private static DrawBuilder Build(params DrawCommand[] commands)
    {
        var builder = new DrawBuilder();
        builder.Build(new DrawCommandList([.. commands]), 64, 64);
        return builder;
    }

    private static float SubmittedAlphaAt(DrawBuilder builder, int x, int y)
    {
        var result = 0f;
        for (var i = 0; i < builder.VertexCount; i += 4)
        {
            var first = builder.Vertices[i];
            var last = builder.Vertices[i + 2];
            if (x + 0.5 >= first.X && x + 0.5 < last.X && y + 0.5 >= first.Y && y + 0.5 < last.Y)
                result += first.A;
        }

        return result;
    }

    private static void AssertShape(GpuClipData data, RoundedRectangle shape)
    {
        Assert.Equal(new Vector4((float)shape.Bounds.X, (float)shape.Bounds.Y,
            (float)(shape.Bounds.X + shape.Bounds.Width), (float)(shape.Bounds.Y + shape.Bounds.Height)), data.Bounds);
        Assert.Equal(new Vector4((float)shape.TopLeft.X, (float)shape.TopRight.X,
            (float)shape.BottomRight.X, (float)shape.BottomLeft.X), data.RadiusX);
        Assert.Equal(new Vector4((float)shape.TopLeft.Y, (float)shape.TopRight.Y,
            (float)shape.BottomRight.Y, (float)shape.BottomLeft.Y), data.RadiusY);
    }

    private static void AssertClipContainsShape(DrawBuilder builder, RoundedRectangle shape,
        bool exclude = false, int vertexIndex = 0)
    {
        var bounds = new Vector4((float)shape.Bounds.X, (float)shape.Bounds.Y,
            (float)(shape.Bounds.X + shape.Bounds.Width), (float)(shape.Bounds.Y + shape.Bounds.Height));
        var radiusX = new Vector4((float)shape.TopLeft.X, (float)shape.TopRight.X,
            (float)shape.BottomRight.X, (float)shape.BottomLeft.X);
        var radiusY = new Vector4((float)shape.TopLeft.Y, (float)shape.TopRight.Y,
            (float)shape.BottomRight.Y, (float)shape.BottomLeft.Y);
        Assert.Contains(GetClips(builder, vertexIndex), clip => clip.Bounds == bounds && clip.RadiusX == radiusX &&
                                                                clip.RadiusY == radiusY &&
                                                                clip.Exclude == (exclude ? 1u : 0u));
    }

    private static IEnumerable<GpuClipData> GetClips(DrawBuilder builder, int vertexIndex = 0)
    {
        var index = builder.DrawData[(int)builder.Vertices[vertexIndex].DrawDataIndex].ClipIndex;
        while (index != 0)
        {
            var clip = builder.ClipData[(int)index];
            yield return clip;
            index = clip.ParentIndex;
        }
    }

    private sealed class TestRegion : Region
    {
        internal void Add(UIElement node) => Children.Add(node);
    }
}