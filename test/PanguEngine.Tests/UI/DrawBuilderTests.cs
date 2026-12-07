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
    public void BorrowedTextureUsesPhysicalDemandAndWholeRegionUv()
    {
        var source = new TextureSource(new TextureBinding(7, 1024, 1024, new AtlasRegion(64, 128, 128, 128)));
        var builder = new DrawBuilder();
        builder.Build(CommandList(
                Transform(Point.Zero, 2),
                new DrawTextureCommand(new Rect(0, 0, 48, 48), source, ImageSamplingMode.Nearest), Pop),
            200, 200, false);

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
            100, 100, false));
        Assert.Equal(0, builder.IndexCount);
        Assert.Empty(builder.Vertices.ToArray());
    }

    [Fact]
    public void AtlasRegionUsesPageUvWithoutSplittingBatch()
    {
        var source = new TextureSource(new TextureBinding(7, 1024, 1024, new AtlasRegion(64, 128, 32, 32)));
        var builder = new DrawBuilder();
        builder.Build(CommandList(
                Fill(new Rect(0, 0, 10, 10), new Color(255, 0, 0)),
                new DrawTextureCommand(new Rect(10, 0, 10, 10), source, ImageSamplingMode.Nearest),
                Fill(new Rect(20, 0, 10, 10), new Color(0, 255, 0))),
            100, 100, false);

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
            100, 100, false);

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
            128, 128, false);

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
            100, 100, false);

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
            128, 128, false);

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
            128, 128, false);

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
            CommandList(Fill(new Rect(1, 2, 3, 4), new Color(255, 255, 255))),
            100,
            100,
            false);

        var overflow = CommandList(
            Transform(new Point(double.MaxValue, 0), 1),
            Transform(new Point(double.MaxValue, 0), 1),
            Fill(new Rect(0, 0, 1, 1), new Color(255, 255, 255)));

        Assert.Throws<InvalidOperationException>(() => builder.Build(overflow, 100, 100, false));
        Assert.Empty(builder.Vertices.ToArray());
        Assert.Empty(builder.Indices.ToArray());
        Assert.Empty(builder.Batches.ToArray());

        builder.Build(
            CommandList(Fill(new Rect(1, 2, 3, 4), new Color(255, 255, 255))),
            100,
            100,
            false);
        Assert.Single(builder.Batches.ToArray());
    }

    [Fact]
    public void TransformScaleUnderflowToZeroFailsAndClearsGeometry()
    {
        var builder = new DrawBuilder();
        var commands = CommandList(
            Transform(Point.Zero, 1e-200),
            Transform(Point.Zero, 1e-200),
            Fill(new Rect(0, 0, 1, 1), new Color(255, 255, 255)));

        Assert.Throws<InvalidOperationException>(() => builder.Build(commands, 100, 100, false));
        Assert.Empty(builder.Vertices.ToArray());
        Assert.Empty(builder.Batches.ToArray());
    }

    [Fact]
    public void ZeroFramebufferProducesAnEmptyResult()
    {
        var builder = new DrawBuilder();
        var commands = CommandList(Fill(new Rect(1, 2, 3, 4), new Color(1, 2, 3)));

        builder.Build(commands, 0, 100, false);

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
                Fill(new Rect(-2, 4, 12, 20), new Color(255, 0, 0)),
                Pop),
            12,
            20,
            false);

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
                Fill(new Rect(1, 1, 1, 1), new Color(255, 255, 255)),
                Pop,
                Pop),
            200,
            200,
            false);

        Assert.Equal(new Vertex(18, 10, 1, 1, 1, 1), builder.Vertices[0]);
        Assert.Equal(new Vertex(24, 16, 1, 1, 1, 1), builder.Vertices[2]);
    }

    [Fact]
    public void ReusedBuilderUsesEachStreamStateIndependently()
    {
        var command = Fill(new Rect(1, 2, 3, 4), new Color(255, 255, 255));
        var first = CommandList(Transform(Point.Zero, 2), command, Pop);
        var second = CommandList(Transform(Point.Zero, 0.5), command, Pop);
        var builder = new DrawBuilder();

        builder.Build(first, 100, 100, false);
        Assert.Equal(new Vertex(2, 4, 1, 1, 1, 1), builder.Vertices[0]);

        builder.Build(second, 100, 100, false);
        Assert.Equal(new Vertex(0.5f, 1, 1, 1, 1, 1), builder.Vertices[0]);
    }

    [Fact]
    public void CompletelyOutsideBoundsProduceNoGeometry()
    {
        var builder = new DrawBuilder();
        builder.Build(
            CommandList(Fill(new Rect(20, 20, 5, 5), new Color(255, 255, 255))),
            10,
            10,
            false);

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
                Fill(new Rect(0, 0, 1e6, 1), new Color(255, 255, 255)),
                Pop),
            64,
            48,
            false);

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
                Fill(new Rect(0, 0, 20, 20), new Color(255, 255, 255)),
                Pop,
                Pop),
            100,
            100,
            false);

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
                Fill(new Rect(0, 0, 20, 20), new Color(255, 255, 255)),
                Pop),
            10,
            10,
            false);

        Assert.Empty(builder.Vertices.ToArray());
        Assert.Empty(builder.Batches.ToArray());
    }

    [Fact]
    public void NullClipUsesFullFramebufferScissor()
    {
        var builder = new DrawBuilder();
        builder.Build(
            CommandList(Fill(new Rect(0, 0, 5, 5), new Color(255, 255, 255))),
            80,
            60,
            false);

        Assert.Equal(new Scissor(0, 0, 80, 60), Assert.Single(builder.Batches.ToArray()).Scissor);
    }

    [Fact]
    public void EmptyOrNonIntersectingScissorsProduceNoGeometry()
    {
        var builder = new DrawBuilder();
        builder.Build(
            CommandList(
                Clip(new Rect(20, 20, 5, 5)),
                Fill(new Rect(0, 0, 1, 1), new Color(255, 255, 255)),
                Pop,
                Clip(new Rect(1, 0, 1, 1)),
                Fill(new Rect(0, 0, 1, 1), new Color(255, 255, 255)),
                Pop),
            10,
            10,
            false);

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
                Fill(new Rect(0, 0, 20, 20), new Color(255, 255, 255)),
                Pop,
                Pop,
                Pop),
            100,
            100,
            false);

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
                Fill(new Rect(0, 0, 5, 5), new Color(255, 255, 255)),
                Pop,
                Pop,
                Pop),
            100,
            100,
            false);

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
                Fill(new Rect(0, 0, 5, 5), new Color(255, 255, 255)),
                Pop),
            10,
            10,
            false);

        Assert.Equal(new Scissor(0, 0, 10, 10), Assert.Single(builder.Batches.ToArray()).Scissor);
        Assert.Equal(2f, builder.Vertices[2].X);
        Assert.Equal(2f, builder.Vertices[2].Y);
    }

    [Fact]
    public void UnormColorRemainsNormalizedAndAlphaUsesDoubleIntermediate()
    {
        var builder = new DrawBuilder();
        builder.Build(
            CommandList(
                Opacity(0.25),
                Fill(new Rect(0, 0, 1, 1), new Color(128, 64, 32, 128)),
                Pop),
            10,
            10,
            false);

        var vertex = builder.Vertices[0];
        Assert.Equal(128 / 255f, vertex.R);
        Assert.Equal(64 / 255f, vertex.G);
        Assert.Equal(32 / 255f, vertex.B);
        Assert.Equal((float)(128 / 255.0 * 0.25), vertex.A);
    }

    [Fact]
    public void SrgbTargetConvertsRgbToLinearWithoutPremultiplying()
    {
        var builder = new DrawBuilder();
        builder.Build(
            CommandList(
                Opacity(0.5),
                Fill(new Rect(0, 0, 1, 1), new Color(128, 255, 10, 64)),
                Pop),
            10,
            10,
            true);

        var vertex = builder.Vertices[0];
        const float channel = 128 / 255f;
        var expectedRed = MathF.Pow((channel + 0.055f) / 1.055f, 2.4f);
        Assert.Equal(expectedRed, vertex.R);
        Assert.Equal(1, vertex.G);
        Assert.Equal(10 / 255f / 12.92f, vertex.B);
        Assert.Equal((float)(64 / 255.0 * 0.5), vertex.A);
    }

    [Fact]
    public void NestedOpacityScopesRestorePreviousAlphaAndKeepOneBatch()
    {
        var builder = new DrawBuilder();
        builder.Build(
            CommandList(
                Opacity(0.5),
                Fill(new Rect(0, 0, 1, 1), new Color(255, 255, 255)),
                Opacity(0.5),
                Fill(new Rect(1, 0, 1, 1), new Color(255, 255, 255)),
                Pop,
                Fill(new Rect(2, 0, 1, 1), new Color(255, 255, 255)),
                Pop,
                Fill(new Rect(3, 0, 1, 1), new Color(255, 255, 255))),
            10,
            10,
            false);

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
                Fill(new Rect(0, 0, 1, 1), new Color(1, 0, 0)),
                Transform(new Point(2, 0), 1),
                Fill(new Rect(0, 0, 1, 1), new Color(2, 0, 0)),
                Pop,
                Fill(new Rect(0, 0, 1, 1), new Color(3, 0, 0)),
                Pop),
            10,
            10,
            false);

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
                Fill(new Rect(0, 0, 2, 2), new Color(1, 0, 0)),
                Fill(new Rect(2, 0, 2, 2), new Color(2, 0, 0)),
                Pop,
                Clip(secondClip),
                Fill(new Rect(20, 0, 2, 2), new Color(3, 0, 0)),
                Pop,
                Clip(firstClip),
                Fill(new Rect(4, 0, 2, 2), new Color(4, 0, 0)),
                Pop),
            100,
            100,
            false);

        Assert.Equal(new[] { 1 / 255f, 2 / 255f, 3 / 255f, 4 / 255f }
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
                Fill(new Rect(0, 0, 2, 2), new Color(1, 0, 0)),
                Fill(new Rect(50, 50, 2, 2), new Color(2, 0, 0)),
                Fill(new Rect(2, 0, 2, 2), new Color(3, 0, 0)),
                Pop),
            20,
            20,
            false);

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
                Fill(new Rect(2.05, 0, 0.05, 1), new Color(255, 255, 255)),
                Image(new Rect(2.05, 0, 0.05, 1), image, image.FullSourceRect, ImageSamplingMode.Linear),
                Pop),
            100, 100, false,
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
                Fill(new Rect(0, 0, 20, 20), new Color(255, 0, 0)),
                Pop, Pop, Pop,
                Fill(new Rect(0, 0, 20, 20), new Color(0, 255, 0)),
                Pop,
                Fill(new Rect(0, 0, 20, 20), new Color(0, 0, 255))),
            100, 100, false);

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
            Fill(new Rect(0, 0, 2, 2), new Color(255, 255, 255)),
            Image(new Rect(0, 0, 2, 2), image, image.FullSourceRect, ImageSamplingMode.Linear),
            Pop);

        Assert.Same(expected, Assert.Throws<InvalidOperationException>(() =>
            builder.Build(commands, 100, 100, false, resources.Images)));
        Assert.Empty(builder.Vertices.ToArray());
        Assert.Empty(builder.Indices.ToArray());
        Assert.Empty(builder.Batches.ToArray());

        builder.Build(CommandList(Fill(new Rect(1, 2, 3, 4), new Color(255, 255, 255))), 100, 100, false);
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
            false,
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
            false,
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
            8, 8, false, resources.Images);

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
            8, 8, false, resources.Images);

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
            false,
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
                Fill(new Rect(0, 0, 1, 1), new Color(1, 0, 0)),
                Image(new Rect(1, 0, 1, 1), image, image.FullSourceRect, ImageSamplingMode.Linear),
                Fill(new Rect(2, 0, 1, 1), new Color(0, 1, 0))),
            10,
            10,
            false,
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
            false,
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