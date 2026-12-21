using System.Numerics;
using System.Runtime.InteropServices;
using PanguEngine.Graphics;
using PanguEngine.UI;
using PanguEngine.UI.Drawing;
using PanguEngine.UI.Drawing.Geometry;
using PanguEngine.UI.Rendering;

namespace PanguEngine.Tests.UI;

public sealed class DrawBuilderTests
{
    [Fact]
    public void SpreadCanRemoveAnOuterShadowOrFillAnInsetHole()
    {
        var shape = new RoundedRectangle(new Rect(4, 4, 20, 10), new CornerRadius(4));
        var builder = new DrawBuilder();
        builder.Build(CommandList(
            new DrawBoxShadowCommand(shape, shape, new BoxShadow(0, 0, spreadRadius: -5), Color.Red),
            new DrawBoxShadowCommand(shape, shape, new BoxShadow(0, 0, spreadRadius: 5, inset: true), Color.Blue)),
            100, 100);

        Assert.Equal(4, builder.VertexCount);
        var fill = builder.DrawData[(int)builder.Vertices[0].DrawDataIndex];
        Assert.Equal(new Vector4(0, 0, 1, 1), fill.Border);
        Assert.Equal(0u, fill.InnerIndex);
    }

    [Fact]
    public void AnInteriorClipBeyondTheBlurKernelNeedsNoShadowTargets()
    {
        var shape = new RoundedRectangle(new Rect(0, 0, 100, 100), new CornerRadius(16));
        var builder = new DrawBuilder();
        builder.Build(CommandList(
            new PushClipCommand(new Rect(30, 30, 40, 40)),
            new DrawBoxShadowCommand(shape, shape, new BoxShadow(2, 2, 8, 4), Color.Red),
            new DrawBoxShadowCommand(shape, shape, new BoxShadow(2, 2, 8, 4, inset: true), Color.Blue),
            Pop), 100, 100);

        Assert.Equal(0, builder.IndexCount);
        Assert.Empty(builder.Batches.ToArray());
    }

    [Fact]
    public void InsetBlurUsesTheShiftedHoleForTheMaskAndTheOriginalCornersForClipping()
    {
        using var resources = new RenderResourcesContext();
        var atlas = new ShadowAtlas(resources.Device, resources.Table);
        var outer = new RoundedRectangle(new Rect(10, 10, 120, 80), new CornerRadius(24, 16, 8, 0));
        var inner = outer.Deflate(new Rect(14, 18, 100, 68));
        var shadow = new DrawBoxShadowCommand(outer, inner, new BoxShadow(3, -2, 6, 2, inset: true), Color.Red);
        var builder = new DrawBuilder();
        builder.Build(CommandList(shadow), 160, 100, shadows: atlas[0]);

        var output = builder.Vertices[(int)builder.Indices[0]];
        var clip = builder.ClipData[(int)builder.DrawData[(int)output.DrawDataIndex].ClipIndex];
        Assert.Equal(new Vector4(14, 18, 114, 86), clip.Bounds);
        Assert.Equal(20f, clip.RadiusX.X);
        Assert.Equal(16f, clip.RadiusY.X);
        Assert.Equal(0u, clip.Exclude);
        Assert.Equal(new Vector4(10, 10, 130, 90), builder.ClipData[(int)clip.ParentIndex].Bounds);

        var mask = builder.Vertices[(int)builder.Indices[(int)builder.MaskIndexOffset]];
        var hole = builder.ClipData[(int)builder.DrawData[(int)mask.DrawDataIndex].ClipIndex];
        var job = Assert.Single(atlas[0].Pages[0].Jobs);
        Assert.Equal(1u, hole.Exclude);
        Assert.Equal(0u, hole.ParentIndex);
        Assert.Equal(18f, hole.RadiusX.X);
        Assert.Equal(14f, hole.RadiusY.X);
        Assert.Equal(19f, hole.Bounds.X - mask.X - job.Padding + output.X);
        Assert.Equal(18f, hole.Bounds.Y - mask.Y - job.Padding + output.Y);
        atlas.Destroy();
    }

    [Fact]
    public void BoxBlurKeepsOffscreenInputAndReusesOnlyTheCurrentFramesAtlas()
    {
        using var resources = new RenderResourcesContext();
        var atlas = new ShadowAtlas(resources.Device, resources.Table);
        var builder = new DrawBuilder();
        var shape = new RoundedRectangle(new Rect(-12, 4, 10, 10), CornerRadius.Zero);
        var shadow = new DrawBoxShadowCommand(shape, shape, new BoxShadow(0, 0, 4), Color.Black);
        var commands = CommandList(Transform(Point.Zero, 2), shadow, Pop);
        builder.Build(commands, 100, 100, shadows: atlas[0]);
        var page = Assert.Single(atlas[0].Pages);
        var job = Assert.Single(page.Jobs);
        Assert.Equal(4f, job.Sigma);
        Assert.Equal(0f, builder.Vertices[(int)builder.Indices[0]].X);
        Assert.True(job.Region.Width > 2 * job.Padding);

        builder.Build(commands, 100, 100, shadows: atlas[1]);
        Assert.NotSame(page.Result, Assert.Single(atlas[1].Pages).Result);
        builder.Build(commands, 100, 100, shadows: atlas[0]);
        Assert.Same(page, Assert.Single(atlas[0].Pages));
        Assert.Equal(job.Region, Assert.Single(page.Jobs).Region);

        var hard = new DrawBoxShadowCommand(shape, shape, new BoxShadow(16, 0), Color.Red);
        builder.Build(CommandList(hard), 100, 100, shadows: atlas[0]);
        Assert.Empty(page.Jobs);
        Assert.NotEmpty(builder.Vertices.ToArray());
        Assert.Single(atlas[1].Pages[0].Jobs);
        atlas.Destroy();
        Assert.True(page.Mask.IsDestroyed);
        Assert.True(page.Horizontal.IsDestroyed);
        resources.Table.SynchronizeFrame(0);
        Assert.False(page.Result.IsDestroyed);
        resources.Table.SynchronizeFrame(1);
        Assert.True(page.Result.IsDestroyed);
    }

    [Fact]
    public void FailedShadowTargetCreationReleasesTheTextureAndDiscardsTheBuild()
    {
        using var resources = new RenderResourcesContext();
        var atlas = new ShadowAtlas(resources.Device, resources.Table);
        var shape = new RoundedRectangle(new Rect(10, 10, 20, 20), CornerRadius.Zero);
        var shadow = new DrawBoxShadowCommand(shape, shape, new BoxShadow(1, 1, 4), Color.Black);
        var builder = new DrawBuilder();
        resources.Device.ViewCreationException = new InvalidOperationException();

        Assert.Same(resources.Device.ViewCreationException, Assert.Throws<InvalidOperationException>(() =>
            builder.Build(CommandList(shadow), 100, 100, shadows: atlas[0])));
        Assert.True(resources.Device.Textures[^1].IsDestroyed);
        Assert.Empty(atlas[0].Pages);
        Assert.Equal(0, builder.IndexCount);
        atlas.Destroy();
    }

    [Fact]
    public void BorrowedTextureUsesPhysicalDemandAndWholeRegionUv()
    {
        var source = new TextureSource(new TextureBinding(7, 1024, 1024, new AtlasRegion(64, 128, 128, 128)));
        var builder = new DrawBuilder();
        builder.Build(CommandList(
                Transform(Point.Zero, 2),
                new DrawTextureCommand(new Rect(0, 0, 48, 48), source, ImageSamplingMode.Nearest), Pop),
            200, 200);

        Assert.Equal(96, source.RequestedWidth);
        Assert.Equal(64f / 1024, builder.Vertices[0].U);
        Assert.Equal(192f / 1024, builder.Vertices[2].U);
        Assert.Equal(256f / 1024, builder.Vertices[2].V);
        Assert.Equal(7u, builder.Vertices[0].TextureIndex);
    }

    [Theory]
    [InlineData(256u)]
    [InlineData(uint.MaxValue)]
    public void BorrowedTextureRejectsOutOfRangeTextureIndex(uint textureIndex)
    {
        var source = new TextureSource(new TextureBinding(textureIndex, 1024, 1024, new AtlasRegion(0, 0, 64, 64)));
        var builder = new DrawBuilder();

        Assert.Throws<ArgumentOutOfRangeException>(() => builder.Build(CommandList(
                new DrawTextureCommand(new Rect(0, 0, 64, 64), source, ImageSamplingMode.Nearest)),
            100, 100));
        Assert.Equal(0, builder.IndexCount);
        Assert.Empty(builder.Vertices.ToArray());
    }

    [Fact]
    public void AtlasRegionUsesPageUvWithoutSplittingBatch()
    {
        var source = new TextureSource(new TextureBinding(7, 1024, 1024, new AtlasRegion(64, 128, 32, 32)));
        var builder = new DrawBuilder();
        builder.Build(CommandList(
                Fill(new Rect(0, 0, 10, 10), Color.Red),
                new DrawTextureCommand(new Rect(10, 0, 10, 10), source, ImageSamplingMode.Nearest),
                Fill(new Rect(20, 0, 10, 10), Color.Lime)),
            100, 100);

        var batch = Assert.Single(builder.Batches.ToArray());
        Assert.Equal(0u, batch.FirstIndex);
        Assert.Equal(18u, batch.IndexCount);
        Assert.Equal(64f / 1024, builder.Vertices[4].U);
        Assert.Equal(128f / 1024, builder.Vertices[4].V);
    }

    [Fact]
    public void InvisibleBorrowedTextureDoesNotRequestResolution()
    {
        var source = new TextureSource(new TextureBinding(7, 1024, 1024, new AtlasRegion(0, 0, 64, 64)));
        var builder = new DrawBuilder();
        builder.Build(CommandList(Opacity(0),
                new DrawTextureCommand(new Rect(0, 0, 64, 64), source, ImageSamplingMode.Nearest), Pop),
            100, 100);

        Assert.Equal(0, source.RequestedWidth);
        Assert.Equal(0, builder.IndexCount);
    }

    [Theory]
    [InlineData(0, 0, 8, 8, false)]
    [InlineData(120, 0, 8, 8, false)]
    [InlineData(120, 120, 8, 8, false)]
    [InlineData(0, 120, 8, 8, false)]
    [InlineData(8, 8, 32, 32, true)]
    [InlineData(63, 0, 2, 2, true)]
    [InlineData(18, 18, 0.5, 0.5, true)]
    public void RoundedClipOnlyRequestsPotentiallyVisibleTextures(
        double x, double y, double width, double height, bool visible)
    {
        var source = new TextureSource(new TextureBinding(7, 1024, 1024, new AtlasRegion(0, 0, 64, 64)));
        var builder = new DrawBuilder();
        builder.Build(CommandList(
                new PushRoundedClipCommand(new RoundedClipGeometry(
                    new RoundedRectangle(new Rect(0, 0, 128, 128), new CornerRadius(64)))),
                new DrawTextureCommand(new Rect(x, y, width, height), source, ImageSamplingMode.Nearest), Pop),
            128, 128);

        Assert.Equal(visible ? width : 0, source.RequestedWidth);
        Assert.Equal(visible, builder.IndexCount > 0);
    }

    [Theory]
    [InlineData(20, 20)]
    [InlineData(60, 60)]
    public void OppositeLargeCornersKeepPartiallyVisibleTexture(double x, double y)
    {
        var source = new TextureSource(new TextureBinding(7, 1024, 1024, new AtlasRegion(0, 0, 64, 64)));
        var builder = new DrawBuilder();
        builder.Build(CommandList(
                new PushRoundedClipCommand(new RoundedClipGeometry(new RoundedRectangle(
                    new Rect(0, 0, 100, 100), new CornerRadius(100, 0, 100, 0)))),
                new DrawTextureCommand(new Rect(x, y, 30, 30), source, ImageSamplingMode.Nearest), Pop),
            100, 100);

        Assert.Equal(30, source.RequestedWidth);
        Assert.True(builder.IndexCount > 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BorrowedTextureRespectsRoundedAncestorsAndConstraints(bool constraint)
    {
        var source = new TextureSource(new TextureBinding(7, 1024, 1024, new AtlasRegion(0, 0, 64, 64)));
        var rounded = new RoundedRectangle(new Rect(0, 0, 128, 128), new CornerRadius(64));
        var square = new RoundedRectangle(new Rect(0, 0, 128, 128), CornerRadius.Zero);
        var builder = new DrawBuilder();
        builder.Build(CommandList(
                new PushRoundedClipCommand(new RoundedClipGeometry(constraint ? square : rounded,
                    constraint: constraint ? rounded : null)),
                new PushRoundedClipCommand(new RoundedClipGeometry(square)),
                new DrawTextureCommand(new Rect(0, 0, 8, 8), source, ImageSamplingMode.Nearest), Pop, Pop),
            128, 128);

        Assert.Equal(0, source.RequestedWidth);
        Assert.Equal(0, builder.IndexCount);
    }

    [Fact]
    public void BorrowedTextureInsideExcludedRoundedRegionDoesNotRequestResolution()
    {
        var source = new TextureSource(new TextureBinding(7, 1024, 1024, new AtlasRegion(0, 0, 64, 64)));
        var outer = new RoundedRectangle(new Rect(0, 0, 128, 128), new CornerRadius(64));
        var builder = new DrawBuilder();
        builder.Build(CommandList(
                new PushRoundedClipCommand(new RoundedClipGeometry(outer,
                    outer.Deflate(new Rect(8, 8, 112, 112)))),
                new DrawTextureCommand(new Rect(56, 56, 16, 16), source, ImageSamplingMode.Nearest), Pop),
            128, 128);

        Assert.Equal(0, source.RequestedWidth);
        Assert.Equal(0, builder.IndexCount);
    }

    private sealed class TextureSource(TextureBinding binding) : ITextureSource
    {
        internal double RequestedWidth { get; private set; }

        public TextureBinding? Resolve(double pixelWidth, double pixelHeight)
        {
            RequestedWidth = pixelWidth;
            return binding;
        }
    }

    [Fact]
    public void UnifiedVertexInputMatchesFiftyTwoByteLayout()
    {
        Assert.Equal(52u, Vertex.SizeInBytes);
        Assert.Equal(52, Marshal.SizeOf<Vertex>());
        Assert.Equal(48, Marshal.OffsetOf<Vertex>(nameof(Vertex.DrawMetadata)).ToInt32());
        Assert.Equal(52u, Assert.Single(Vertex.VertexInput.Buffers).Stride);
        Assert.Equal(
            [
                (4u, VertexAttributeFormat.UInt32, 48u)
            ],
            Vertex.VertexInput.Attributes.Skip(4)
                .Select(attribute => (attribute.Location, attribute.Format, attribute.Offset)));
    }

    [Theory]
    [InlineData(0u, 0u, 0u, 0u)]
    [InlineData(1u, 255u, 0u, 0x3fdu)]
    [InlineData(2u, 17u, 0x12345u, 0x048d1446u)]
    [InlineData(0u, 0u, 0x200000u, 0x80000000u)]
    [InlineData(3u, 255u, 0x3fffffu, 0xffffffffu)]
    public void DrawMetadataPreservesAllComponentsAtPackingBoundaries(
        uint materialKind, uint textureIndex, uint drawDataIndex, uint expectedMetadata)
    {
        var vertex = new Vertex(0, 0, 1, 1, 1, 1,
            materialKind: (MaterialKind)materialKind, textureIndex: textureIndex, drawDataIndex: drawDataIndex);
        Assert.Equal(expectedMetadata, vertex.DrawMetadata);
        Assert.Equal((MaterialKind)materialKind, vertex.MaterialKind);
        Assert.Equal(textureIndex, vertex.TextureIndex);
        Assert.Equal(drawDataIndex, vertex.DrawDataIndex);
    }

    [Fact]
    public void NonFiniteTransformCompositionFailsAndClearsGeometry()
    {
        var builder = new DrawBuilder();
        builder.Build(
            CommandList(Fill(new Rect(1, 2, 3, 4), Color.White)),
            100,
            100);

        var overflow = CommandList(
            Transform(new Point(double.MaxValue, 0), 1),
            Transform(new Point(double.MaxValue, 0), 1),
            Fill(new Rect(0, 0, 1, 1), Color.White));

        Assert.Throws<InvalidOperationException>(() => builder.Build(overflow, 100, 100));
        Assert.Empty(builder.Vertices.ToArray());
        Assert.Empty(builder.Indices.ToArray());
        Assert.Empty(builder.Batches.ToArray());

        builder.Build(
            CommandList(Fill(new Rect(1, 2, 3, 4), Color.White)),
            100,
            100);
        Assert.Single(builder.Batches.ToArray());
    }

    [Fact]
    public void TransformScaleUnderflowToZeroFailsAndClearsGeometry()
    {
        var builder = new DrawBuilder();
        var commands = CommandList(
            Transform(Point.Zero, 1e-200),
            Transform(Point.Zero, 1e-200),
            Fill(new Rect(0, 0, 1, 1), Color.White));

        Assert.Throws<InvalidOperationException>(() => builder.Build(commands, 100, 100));
        Assert.Empty(builder.Vertices.ToArray());
        Assert.Empty(builder.Batches.ToArray());
    }

    [Fact]
    public void ZeroFramebufferProducesAnEmptyResult()
    {
        var builder = new DrawBuilder();
        var commands = CommandList(Fill(new Rect(1, 2, 3, 4), Color.FromSrgbBytes(1, 2, 3)));

        builder.Build(commands, 0, 100);

        Assert.Empty(builder.Vertices.ToArray());
        Assert.Empty(builder.Indices.ToArray());
        Assert.Empty(builder.Batches.ToArray());
        Assert.Equal(0, builder.RectangleCount);
    }

    [Fact]
    public void BoundsUseScaledFramebufferClampedPhysicalCoordinates()
    {
        var builder = new DrawBuilder();
        builder.Build(
            CommandList(
                Transform(Point.Zero, 1.5),
                Fill(new Rect(-2, 4, 12, 20), Color.Red),
                Pop),
            12,
            20);

        Assert.Equal(
            [
                new Vertex(0, 6, 1, 0, 0, 1),
                new Vertex(12, 6, 1, 0, 0, 1),
                new Vertex(12, 20, 1, 0, 0, 1),
                new Vertex(0, 20, 1, 0, 0, 1)
            ],
            builder.Vertices.ToArray());
    }

    [Fact]
    public void NestedTransformsComposeScaleAndTranslation()
    {
        var builder = new DrawBuilder();
        builder.Build(
            CommandList(
                Transform(new Point(10, 0), 2),
                Transform(new Point(1, 2), 3),
                Fill(new Rect(1, 1, 1, 1), Color.White),
                Pop,
                Pop),
            200,
            200);

        Assert.Equal(new Vertex(18, 10, 1, 1, 1, 1), builder.Vertices[0]);
        Assert.Equal(new Vertex(24, 16, 1, 1, 1, 1), builder.Vertices[2]);
    }

    [Fact]
    public void ReusedBuilderUsesEachStreamStateIndependently()
    {
        var command = Fill(new Rect(1, 2, 3, 4), Color.White);
        var first = CommandList(Transform(Point.Zero, 2), command, Pop);
        var second = CommandList(Transform(Point.Zero, 0.5), command, Pop);
        var builder = new DrawBuilder();

        builder.Build(first, 100, 100);
        Assert.Equal(new Vertex(2, 4, 1, 1, 1, 1), builder.Vertices[0]);

        builder.Build(second, 100, 100);
        Assert.Equal(new Vertex(0.5f, 1, 1, 1, 1, 1), builder.Vertices[0]);
    }

    [Fact]
    public void CompletelyOutsideBoundsProduceNoGeometry()
    {
        var builder = new DrawBuilder();
        builder.Build(
            CommandList(Fill(new Rect(20, 20, 5, 5), Color.White)),
            10,
            10);

        Assert.Empty(builder.Vertices.ToArray());
        Assert.Empty(builder.Indices.ToArray());
        Assert.Empty(builder.Batches.ToArray());
    }

    [Fact]
    public void ScalingClampsToFramebufferWithoutInfiniteVertices()
    {
        var builder = new DrawBuilder();
        builder.Build(
            CommandList(
                Transform(Point.Zero, 1e6),
                Fill(new Rect(0, 0, 1e6, 1), Color.White),
                Pop),
            64,
            48);

        Assert.All(builder.Vertices.ToArray(), vertex =>
        {
            Assert.True(float.IsFinite(vertex.X));
            Assert.True(float.IsFinite(vertex.Y));
        });
        Assert.Equal(new Vertex(0, 0, 1, 1, 1, 1), builder.Vertices[0]);
        Assert.Equal(new Vertex(64, 48, 1, 1, 1, 1), builder.Vertices[2]);
    }

    [Fact]
    public void ClipKeepsFractionalParametersAndRoundsItsQuadBoundsOutward()
    {
        var builder = new DrawBuilder();
        builder.Build(
            CommandList(
                Transform(Point.Zero, 1.5),
                Clip(new Rect(1.2, 2.2, 3.1, 4.1)),
                Fill(new Rect(0, 0, 20, 20), Color.White),
                Pop,
                Pop),
            100,
            100);

        var batch = Assert.Single(builder.Batches.ToArray());
        Assert.Equal(new Scissor(0, 0, 100, 100), batch.Scissor);
        Assert.Equal(1f, builder.Vertices[0].X);
        Assert.Equal(3f, builder.Vertices[0].Y);
        Assert.Equal(7f, builder.Vertices[2].X);
        Assert.Equal(10f, builder.Vertices[2].Y);
        var data = builder.DrawData[(int)builder.Vertices[0].DrawDataIndex];
        var clip = builder.ClipData[(int)data.ClipIndex];
        Assert.Equal(1.8f, clip.Bounds.X, 6);
        Assert.Equal(3.3f, clip.Bounds.Y, 6);
        Assert.Equal(6.45f, clip.Bounds.Z, 6);
        Assert.Equal(9.45f, clip.Bounds.W, 6);
    }

    [Fact]
    public void FractionalZeroAreaClipProducesNoGeometry()
    {
        var builder = new DrawBuilder();
        builder.Build(
            CommandList(
                Clip(new Rect(5.5, 0, 0, 10)),
                Fill(new Rect(0, 0, 20, 20), Color.White),
                Pop),
            10,
            10);

        Assert.Empty(builder.Vertices.ToArray());
        Assert.Empty(builder.Batches.ToArray());
    }

    [Fact]
    public void NullClipUsesFullFramebufferScissor()
    {
        var builder = new DrawBuilder();
        builder.Build(
            CommandList(Fill(new Rect(0, 0, 5, 5), Color.White)),
            80,
            60);

        Assert.Equal(new Scissor(0, 0, 80, 60), Assert.Single(builder.Batches.ToArray()).Scissor);
    }

    [Fact]
    public void EmptyOrNonIntersectingScissorsProduceNoGeometry()
    {
        var builder = new DrawBuilder();
        builder.Build(
            CommandList(
                Clip(new Rect(20, 20, 5, 5)),
                Fill(new Rect(0, 0, 1, 1), Color.White),
                Pop,
                Clip(new Rect(1, 0, 1, 1)),
                Fill(new Rect(0, 0, 1, 1), Color.White),
                Pop),
            10,
            10);

        Assert.Empty(builder.Vertices.ToArray());
        Assert.Empty(builder.Batches.ToArray());
    }

    [Fact]
    public void NestedClipsIntersectAtPushTime()
    {
        var builder = new DrawBuilder();
        builder.Build(
            CommandList(
                Clip(new Rect(0, 0, 10, 10)),
                Transform(new Point(5, 5), 1),
                Clip(new Rect(0, 0, 10, 10)),
                Fill(new Rect(0, 0, 20, 20), Color.White),
                Pop,
                Pop,
                Pop),
            100,
            100);

        Assert.Equal(new Scissor(0, 0, 100, 100), Assert.Single(builder.Batches.ToArray()).Scissor);
        Assert.Equal(5f, builder.Vertices[0].X);
        Assert.Equal(5f, builder.Vertices[0].Y);
        Assert.Equal(10f, builder.Vertices[2].X);
        Assert.Equal(10f, builder.Vertices[2].Y);
        var data = builder.DrawData[(int)builder.Vertices[0].DrawDataIndex];
        var bounds = new List<Vector4>();
        for (var index = data.ClipIndex; index != 0; index = builder.ClipData[(int)index].ParentIndex)
            bounds.Add(builder.ClipData[(int)index].Bounds);
        Assert.Contains(new Vector4(5, 5, 15, 15), bounds);
        Assert.Contains(new Vector4(0, 0, 10, 10), bounds);
    }

    [Fact]
    public void ClipKeepsItsPushTimeTransformWhenLaterTransformsChange()
    {
        var builder = new DrawBuilder();
        builder.Build(
            CommandList(
                Transform(Point.Zero, 2),
                Clip(new Rect(0, 0, 5, 5)),
                Transform(new Point(2, 2), 1),
                Fill(new Rect(0, 0, 5, 5), Color.White),
                Pop,
                Pop,
                Pop),
            100,
            100);

        Assert.Equal(new Scissor(0, 0, 100, 100), Assert.Single(builder.Batches.ToArray()).Scissor);
        Assert.Equal(4f, builder.Vertices[0].X);
        Assert.Equal(4f, builder.Vertices[0].Y);
        Assert.Equal(10f, builder.Vertices[2].X);
        Assert.Equal(10f, builder.Vertices[2].Y);
        var data = builder.DrawData[(int)builder.Vertices[0].DrawDataIndex];
        Assert.Equal(new Vector4(0, 0, 10, 10), builder.ClipData[(int)data.ClipIndex].Bounds);
    }

    [Fact]
    public void PartlyOutsideClipIsIntersectedWithFramebuffer()
    {
        var builder = new DrawBuilder();
        builder.Build(
            CommandList(
                Clip(new Rect(-1, -1, 3, 3)),
                Fill(new Rect(0, 0, 5, 5), Color.White),
                Pop),
            10,
            10);

        Assert.Equal(new Scissor(0, 0, 10, 10), Assert.Single(builder.Batches.ToArray()).Scissor);
        Assert.Equal(2f, builder.Vertices[2].X);
        Assert.Equal(2f, builder.Vertices[2].Y);
    }

    [Fact]
    public void BuildKeepsLinearColorAndOnlyScalesAlpha()
    {
        var builder = new DrawBuilder();
        builder.Build(
            CommandList(
                Opacity(0.5),
                Fill(new Rect(0, 0, 1, 1), Color.FromLinear(0.25f, 0.5f, 0.75f, 0.4f)),
                Pop),
            10,
            10);

        var vertex = builder.Vertices[0];
        Assert.Equal(0.25f, vertex.R);
        Assert.Equal(0.5f, vertex.G);
        Assert.Equal(0.75f, vertex.B);
        Assert.Equal(0.2f, vertex.A);
    }

    [Fact]
    public void NestedOpacityScopesRestorePreviousAlphaAndKeepOneBatch()
    {
        var builder = new DrawBuilder();
        builder.Build(
            CommandList(
                Opacity(0.5),
                Fill(new Rect(0, 0, 1, 1), Color.White),
                Opacity(0.5),
                Fill(new Rect(1, 0, 1, 1), Color.White),
                Pop,
                Fill(new Rect(2, 0, 1, 1), Color.White),
                Pop,
                Fill(new Rect(3, 0, 1, 1), Color.White)),
            10,
            10);

        Assert.Equal(
            [0.5f, 0.25f, 0.5f, 1f],
            builder.Vertices.ToArray().Chunk(4).Select(vertices => vertices[0].A));
        Assert.Equal(24u, Assert.Single(builder.Batches.ToArray()).IndexCount);
    }

    [Fact]
    public void TransformScopesDoNotSplitEqualScissorBatch()
    {
        var builder = new DrawBuilder();
        builder.Build(
            CommandList(
                Transform(Point.Zero, 1),
                Fill(new Rect(0, 0, 1, 1), Color.FromSrgbBytes(1, 0, 0)),
                Transform(new Point(2, 0), 1),
                Fill(new Rect(0, 0, 1, 1), Color.FromSrgbBytes(2, 0, 0)),
                Pop,
                Fill(new Rect(0, 0, 1, 1), Color.FromSrgbBytes(3, 0, 0)),
                Pop),
            10,
            10);

        Assert.Equal(18u, Assert.Single(builder.Batches.ToArray()).IndexCount);
    }

    [Fact]
    public void RectanglesKeepDrawOrderAcrossDifferentClips()
    {
        var firstClip = new Rect(0, 0, 10, 10);
        var secondClip = new Rect(20, 0, 10, 10);
        var builder = new DrawBuilder();
        builder.Build(
            CommandList(
                Clip(firstClip),
                Fill(new Rect(0, 0, 2, 2), Color.FromSrgbBytes(1, 0, 0)),
                Fill(new Rect(2, 0, 2, 2), Color.FromSrgbBytes(2, 0, 0)),
                Pop,
                Clip(secondClip),
                Fill(new Rect(20, 0, 2, 2), Color.FromSrgbBytes(3, 0, 0)),
                Pop,
                Clip(firstClip),
                Fill(new Rect(4, 0, 2, 2), Color.FromSrgbBytes(4, 0, 0)),
                Pop),
            100,
            100);

        Assert.Equal(new byte[] { 1, 2, 3, 4 }
                .Select(value => Color.FromSrgbBytes(value, 0, 0).R)
                .SelectMany(color => Enumerable.Repeat(color, 6)),
            builder.Indices.ToArray().Select(index => builder.Vertices[(int)index].R));
        Assert.Equal(
            [new Batch(new Scissor(0, 0, 100, 100), 0, 24)],
            builder.Batches.ToArray());
    }

    [Fact]
    public void InvisibleCommandDoesNotSplitEqualScissorBatch()
    {
        var clip = new Rect(0, 0, 10, 10);
        var builder = new DrawBuilder();
        builder.Build(
            CommandList(
                Clip(clip),
                Fill(new Rect(0, 0, 2, 2), Color.FromSrgbBytes(1, 0, 0)),
                Fill(new Rect(50, 50, 2, 2), Color.FromSrgbBytes(2, 0, 0)),
                Fill(new Rect(2, 0, 2, 2), Color.FromSrgbBytes(3, 0, 0)),
                Pop),
            20,
            20);

        Assert.Equal(12u, Assert.Single(builder.Batches.ToArray()).IndexCount);
    }

    [Fact]
    public void PreciseClipRejectsGeometryInsideOnlyTheRoundedScissor()
    {
        using var resources = new RenderResourcesContext();
        var image = PanguEngine.Graphics.Image.FromRgba(new byte[4], 1, 1);
        var builder = new DrawBuilder();
        builder.Build(
            CommandList(
                Clip(new Rect(2.2, 0, 0.1, 10)),
                Fill(new Rect(2.05, 0, 0.05, 1), Color.White),
                Image(new Rect(2.05, 0, 0.05, 1), image, image.FullSourceRect, ImageSamplingMode.Linear),
                Pop),
            100, 100,
            resources.Images);

        Assert.DoesNotContain(resources.Device.Uploads, upload => upload.Region is not null);
        Assert.Empty(builder.Vertices.ToArray());
    }

    [Fact]
    public void EmptyIntersectionStaysEmptyUntilItsScopeIsPopped()
    {
        var builder = new DrawBuilder();
        builder.Build(
            CommandList(
                Clip(new Rect(1, 1, 5, 5)),
                Clip(new Rect(10, 10, 5, 5)),
                Transform(new Point(1, 1), 2),
                Clip(new Rect(0, 0, 20, 20)),
                Fill(new Rect(0, 0, 20, 20), Color.Red),
                Pop, Pop, Pop,
                Fill(new Rect(0, 0, 20, 20), Color.Lime),
                Pop,
                Fill(new Rect(0, 0, 20, 20), Color.Blue)),
            100, 100);

        Assert.Equal(2, builder.RectangleCount);
        Assert.Equal(new Vertex(1, 1, 0, 1, 0, 1, drawDataIndex: builder.Vertices[0].DrawDataIndex),
            builder.Vertices[0]);
        Assert.Equal(new Vertex(0, 0, 0, 0, 1, 1), builder.Vertices[4]);
        Assert.Equal(
            [new Batch(new Scissor(0, 0, 100, 100), 0, 12)],
            builder.Batches.ToArray());
        Assert.NotEqual(0u, builder.Vertices[0].DrawDataIndex);
        Assert.Equal(0u, builder.Vertices[4].DrawDataIndex);
    }

    [Fact]
    public void ResourceExceptionDiscardsPartialGeometryAndRestoresBuilderState()
    {
        using var resources = new RenderResourcesContext();
        var image = PanguEngine.Graphics.Image.FromRgba(new byte[4], 1, 1);
        var expected = new InvalidOperationException("view creation failed");
        resources.Device.ViewCreationException = expected;
        var builder = new DrawBuilder();
        var commands = CommandList(
            Transform(new Point(5, 6), 2),
            Fill(new Rect(0, 0, 2, 2), Color.White),
            Image(new Rect(0, 0, 2, 2), image, image.FullSourceRect, ImageSamplingMode.Linear),
            Pop);

        Assert.Same(expected, Assert.Throws<InvalidOperationException>(() =>
            builder.Build(commands, 100, 100, resources.Images)));
        Assert.Empty(builder.Vertices.ToArray());
        Assert.Empty(builder.Indices.ToArray());
        Assert.Empty(builder.Batches.ToArray());

        builder.Build(CommandList(Fill(new Rect(1, 2, 3, 4), Color.White)), 100, 100);
        Assert.Equal(new Vertex(1, 2, 1, 1, 1, 1), builder.Vertices[0]);
    }

    [Fact]
    public void ImageVerticesKeepSourceUvAndClampUnderTransform()
    {
        using var resources = new RenderResourcesContext();
        resources.Images.Resolve(PanguEngine.Graphics.Image.FromRgba(new byte[16], 1, 4));
        var image = PanguEngine.Graphics.Image.FromRgba(new byte[64], 4, 4);
        var binding = Assert.IsType<TextureBinding>(resources.Images.Resolve(image));
        var builder = new DrawBuilder();

        builder.Build(
            CommandList(
                Transform(new Point(10, 20), 2),
                Opacity(0.5),
                Image(new Rect(1, 2, 8, 8), image, new Rect(1, 1, 2, 2), ImageSamplingMode.Linear),
                Pop,
                Pop),
            64,
            64,
            resources.Images);

        var first = builder.Vertices[0];
        Assert.Equal((binding.Region.X + 1) / (float)binding.TextureWidth, first.U);
        Assert.Equal((binding.Region.Y + 1) / (float)binding.TextureHeight, first.V);
        Assert.Equal((binding.Region.X + 1.5f) / binding.TextureWidth, first.ClampMinU);
        Assert.Equal((binding.Region.Y + 1.5f) / binding.TextureHeight, first.ClampMinV);
        Assert.Equal((binding.Region.X + 2.5f) / binding.TextureWidth, first.ClampMaxU);
        Assert.Equal((binding.Region.Y + 2.5f) / binding.TextureHeight, first.ClampMaxV);
        Assert.Equal(0.5f, first.A);
        Assert.Equal(MaterialKind.ImageLinear, first.MaterialKind);
        Assert.Equal(binding.TextureIndex, first.TextureIndex);
        Assert.Single(builder.Batches.ToArray());
        Assert.Equal(12, first.X);
        Assert.Equal(24, first.Y);
        Assert.Equal(28, builder.Vertices[2].X);
        Assert.Equal(40, builder.Vertices[2].Y);
    }

    [Fact]
    public void ZeroOpacityDoesNotResolveImage()
    {
        using var resources = new RenderResourcesContext();
        var image = PanguEngine.Graphics.Image.FromRgba(new byte[4], 1, 1);
        var builder = new DrawBuilder();

        builder.Build(
            CommandList(
                Opacity(0),
                Image(new Rect(0, 0, 1, 1), image, image.FullSourceRect, ImageSamplingMode.Linear),
                Pop),
            10,
            10,
            resources.Images);

        Assert.DoesNotContain(resources.Device.Uploads, upload => upload.Region is not null);
        Assert.Empty(builder.Vertices.ToArray());
    }

    [Theory]
    [InlineData(-4, -2, 2, 1.5f, 3, 3)]
    [InlineData(4, 2, 1, 1, 2, 2.5f)]
    public void FramebufferClippingPreservesImageSourceMappingWithoutExplicitClip(
        double x, double y, float sourceLeft, float sourceTop, float sourceRight, float sourceBottom)
    {
        using var resources = new RenderResourcesContext();
        resources.Images.Resolve(PanguEngine.Graphics.Image.FromRgba(new byte[16], 1, 4));
        var image = PanguEngine.Graphics.Image.FromRgba(new byte[64], 4, 4);
        var binding = Assert.IsType<TextureBinding>(resources.Images.Resolve(image));
        var builder = new DrawBuilder();

        builder.Build(
            CommandList(Image(new Rect(x, y, 8, 8), image, new Rect(1, 1, 2, 2), ImageSamplingMode.Linear)),
            8, 8, resources.Images);

        Assert.Equal(4, builder.VertexCount);
        Assert.Equal((binding.Region.X + sourceLeft) / binding.TextureWidth, builder.Vertices[0].U);
        Assert.Equal((binding.Region.Y + sourceTop) / binding.TextureHeight, builder.Vertices[0].V);
        Assert.Equal((binding.Region.X + sourceRight) / binding.TextureWidth, builder.Vertices[2].U);
        Assert.Equal((binding.Region.Y + sourceBottom) / binding.TextureHeight, builder.Vertices[2].V);
        Assert.All(builder.Vertices.ToArray(), vertex =>
        {
            Assert.InRange(vertex.X, 0, 8);
            Assert.InRange(vertex.Y, 0, 8);
            Assert.Equal((binding.Region.X + 1.5f) / binding.TextureWidth, vertex.ClampMinU);
            Assert.Equal((binding.Region.Y + 1.5f) / binding.TextureHeight, vertex.ClampMinV);
            Assert.Equal((binding.Region.X + 2.5f) / binding.TextureWidth, vertex.ClampMaxU);
            Assert.Equal((binding.Region.Y + 2.5f) / binding.TextureHeight, vertex.ClampMaxV);
        });
    }

    [Fact]
    public void FramebufferClippingPreservesFiniteImageBoundsWhenEndpointSpanWouldOverflow()
    {
        using var resources = new RenderResourcesContext();
        var image = PanguEngine.Graphics.Image.FromRgba(new byte[4], 1, 1);
        var binding = Assert.IsType<TextureBinding>(resources.Images.Resolve(image));
        const double previousMaximum = 1.7976931348623155e308;
        var origin = -1.5 * (double.MaxValue - previousMaximum);
        var builder = new DrawBuilder();

        builder.Build(
            CommandList(Image(new Rect(origin, 0, double.MaxValue, 8), image, image.FullSourceRect,
                ImageSamplingMode.Linear)),
            8, 8, resources.Images);

        Assert.Equal(4, builder.VertexCount);
        Assert.Equal(0f, builder.Vertices[0].X);
        Assert.Equal(8f, builder.Vertices[2].X);
        Assert.Equal((float)(-origin / double.MaxValue / binding.TextureWidth), builder.Vertices[0].U);
        Assert.All(builder.Vertices.ToArray(), vertex =>
        {
            Assert.InRange(vertex.X, 0, 8);
            Assert.InRange(vertex.Y, 0, 8);
            Assert.True(float.IsFinite(vertex.U));
            Assert.True(float.IsFinite(vertex.V));
        });
    }

    [Fact]
    public void SubTexelImageSourceClampsToItsCenter()
    {
        using var resources = new RenderResourcesContext();
        var image = PanguEngine.Graphics.Image.FromRgba(new byte[1025 * 8 * 4], 1025, 8);
        var binding = Assert.IsType<TextureBinding>(resources.Images.Resolve(image));
        var builder = new DrawBuilder();

        builder.Build(
            CommandList(
                Image(
                    new Rect(0, 0, 1, 1),
                    image,
                    new Rect(0.25, 0.125, 0.5, 0.25),
                    ImageSamplingMode.Linear)),
            10,
            10,
            resources.Images);

        var first = builder.Vertices[0];
        Assert.Equal(0.5f / binding.TextureWidth, first.ClampMinU);
        Assert.Equal(first.ClampMinU, first.ClampMaxU);
        Assert.Equal(0.25f / binding.TextureHeight, first.ClampMinV);
        Assert.Equal(first.ClampMinV, first.ClampMaxV);
    }

    [Fact]
    public void PendingImageDoesNotSplitCompatibleSolidBatches()
    {
        using var resources = new RenderResourcesContext();
        resources.Device.UploadHandle = new TestUploadHandle();
        var image = PanguEngine.Graphics.Image.FromRgba(new byte[4], 1, 1);
        var builder = new DrawBuilder();

        builder.Build(
            CommandList(
                Fill(new Rect(0, 0, 1, 1), Color.FromSrgbBytes(1, 0, 0)),
                Image(new Rect(1, 0, 1, 1), image, image.FullSourceRect, ImageSamplingMode.Linear),
                Fill(new Rect(2, 0, 1, 1), Color.FromSrgbBytes(0, 1, 0))),
            10,
            10,
            resources.Images);

        Assert.Equal(12u, Assert.Single(builder.Batches.ToArray()).IndexCount);
    }

    [Fact]
    public void DifferentImageSlotsAndSamplingModesShareScissorBatch()
    {
        using var resources = new RenderResourcesContext();
        var firstImage = PanguEngine.Graphics.Image.FromRgba(new byte[1025 * 4], 1025, 1);
        var secondImage = PanguEngine.Graphics.Image.FromRgba(new byte[1025 * 4], 1025, 1);
        var builder = new DrawBuilder();

        builder.Build(
            CommandList(
                Image(new Rect(0, 0, 1, 1), firstImage, firstImage.FullSourceRect, ImageSamplingMode.Nearest),
                Image(new Rect(1, 0, 1, 1), firstImage, firstImage.FullSourceRect, ImageSamplingMode.Linear),
                Image(new Rect(2, 0, 1, 1), firstImage, firstImage.FullSourceRect, ImageSamplingMode.Linear),
                Image(new Rect(3, 0, 1, 1), secondImage, secondImage.FullSourceRect, ImageSamplingMode.Linear)),
            10,
            10,
            resources.Images);

        var first = Assert.IsType<TextureBinding>(resources.Images.Resolve(firstImage));
        var second = Assert.IsType<TextureBinding>(resources.Images.Resolve(secondImage));
        Assert.NotEqual(first.TextureIndex, second.TextureIndex);
        Assert.Equal(24u, Assert.Single(builder.Batches.ToArray()).IndexCount);
        Assert.Equal(
            [
                (MaterialKind.ImageNearest, first.TextureIndex),
                (MaterialKind.ImageLinear, first.TextureIndex),
                (MaterialKind.ImageLinear, first.TextureIndex),
                (MaterialKind.ImageLinear, second.TextureIndex)
            ],
            builder.Vertices.ToArray().Chunk(4)
                .Select(vertices => (vertices[0].MaterialKind, vertices[0].TextureIndex)));
    }

    private static DrawCommandList CommandList(params DrawCommand[] commands) =>
        new DrawCommandList([.. commands]);

    private static PushTransformCommand Transform(Point translation, double scale = 1) =>
        new(translation, scale);

    private static PushClipCommand Clip(Rect clip) =>
        new(clip);

    private static PushOpacityCommand Opacity(double opacity) =>
        new(opacity);

    private static DrawCommand Pop => PopCommand.Instance;

    private static FillRectangleCommand Fill(Rect bounds, Color color) =>
        new(bounds, color);

    private static DrawImageCommand Image(
        Rect bounds,
        Image image,
        Rect sourceRect,
        ImageSamplingMode samplingMode) =>
        new(bounds, image, sourceRect, samplingMode);
}
