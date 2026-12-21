using PanguEngine.Graphics;
using PanguEngine.Graphics.Text;
using PanguEngine.UI;
using PanguEngine.UI.Drawing;
using PanguEngine.UI.Drawing.Geometry;
using PanguEngine.UI.Rendering;

namespace PanguEngine.Tests.UI;

public sealed class TextDrawingTests
{
    [Fact]
    public void TransparentTextOutsideClipStillCastsScaledShadowsInBackToFrontOrder()
    {
        using var fonts = new TextFontContext();
        using var resources = new RenderResourcesContext(fonts.FontManager);
        var commands = new List<DrawCommand>();
        var context = CreateDrawingContext(commands);
        using (context.PushScale(2))
        using (context.PushClip(new Rect(0, 0, 80, 80)))
        using (context.PushOpacity(.5))
            context.DrawText(new Point(-100, 10), fonts.CreateLayout("A"), 16, Color.Transparent,
                [new TextShadow(110, 1, color: Color.Red), new TextShadow(113, 2)], Color.Blue);

        var builder = new DrawBuilder();
        builder.Build(new DrawCommandList(commands), 160, 160, glyphs: resources.Glyphs);

        Assert.Equal(8, builder.VertexCount);
        var back = builder.Vertices[0];
        var front = builder.Vertices[4];
        Assert.Equal(1f, back.B);
        Assert.Equal(1f, front.R);
        Assert.Equal(.5f, front.A);
        Assert.Equal(6f, back.X - front.X);
        Assert.Equal(2f, back.Y - front.Y);
        Assert.Equal(back.TextureIndex, front.TextureIndex);
        Assert.Equal(back.U, front.U);
    }

    [Fact]
    public void BlurredTextCombinesGlyphsIntoOneMaskPerLayerAndCompositesBeforeText()
    {
        using var fonts = new TextFontContext();
        using var resources = new RenderResourcesContext(fonts.FontManager);
        var atlas = new ShadowAtlas(resources.Device, resources.Table);
        var builder = new DrawBuilder();
        var layout = fonts.CreateLayout("AB");
        var text = new DrawTextCommand(new Point(20, 20), layout, 16, Color.White,
            [new TextShadow(0, 0, 4, Color.Red), new TextShadow(1, 2, 6, Color.Blue)]);
        builder.Build(CommandList(text), 160, 100, glyphs: resources.Glyphs, shadows: atlas[0]);

        var page = Assert.Single(atlas[0].Pages);
        Assert.Equal(2, page.Jobs.Count);
        var first = page.Jobs[0];
        var second = page.Jobs[1];
        Assert.Equal(12u, first.IndexCount);
        Assert.Equal(3f, first.Sigma);
        Assert.Equal(2f, second.Sigma);
        Assert.True(first.Region.X + first.Region.Width <= second.Region.X ||
                    first.Region.Y + first.Region.Height <= second.Region.Y);
        var main = Assert.Single(builder.Batches.ToArray());
        Assert.Equal(24u, main.IndexCount);
        var behind = builder.Vertices[(int)builder.Indices[0]];
        var front = builder.Vertices[(int)builder.Indices[6]];
        var body = builder.Vertices[(int)builder.Indices[12]];
        Assert.Equal(1f, behind.B);
        Assert.Equal(1f, front.R);
        Assert.NotEqual(behind.TextureIndex, body.TextureIndex);
        atlas.Destroy();
    }

    [Fact]
    public void DrawTextRejectsNullLayout()
    {
        var context = CreateDrawingContext([]);

        Assert.Throws<ArgumentNullException>(() =>
            context.DrawText(Point.Zero, null!, 16, Color.White));
    }

    [Fact]
    public void DrawTextSkipsEmptyLayoutAndTransparentColor()
    {
        using var fonts = new TextFontContext();
        var commands = new List<DrawCommand>();
        var context = CreateDrawingContext(commands);

        context.DrawText(Point.Zero, new TextLayout(0, 0, TextBounds.Empty, []), 16,
            Color.White);
        context.DrawText(Point.Zero, fonts.CreateLayout("A"), 16,
            Color.FromSrgbBytes(255, 255, 255, 0));
        context.DrawText(Point.Zero, fonts.CreateLayout("A"), 16, Color.Transparent,
            [new TextShadow(0, 0, 3), new TextShadow(1, 2, color: Color.Transparent)]);
        context.DrawText(Point.Zero, fonts.CreateLayout("A"), 16, Color.Transparent,
            [new TextShadow(1, 2, color: Color.Transparent)], Color.White);

        Assert.Empty(commands);
    }

    [Fact]
    public void DrawTextRecordsLocalOriginAndLayoutWithoutApplyingPendingState()
    {
        using var fonts = new TextFontContext();
        var layout = fonts.CreateLayout("A");
        var commands = new List<DrawCommand>();
        var context = CreateDrawingContext(commands);

        using (context.PushClip(new Rect(0, 0, 1, 1)))
        using (context.PushOpacity(0.25))
        {
            context.DrawText(new Point(200, 300), layout, 18, Color.FromSrgbBytes(10, 20, 30, 128));
        }

        Assert.Collection(
            commands,
            command => Assert.Equal(
                new Rect(0, 0, 1, 1),
                Assert.IsType<PushClipCommand>(command).Clip),
            command => Assert.Equal(
                0.25,
                Assert.IsType<PushOpacityCommand>(command).Opacity),
            command =>
            {
                var text = Assert.IsType<DrawTextCommand>(command);
                Assert.Same(layout, text.Layout);
                Assert.Equal(new Point(200, 300), text.Origin);
                Assert.Equal(18, text.FontSize);
                Assert.Equal(Color.FromSrgbBytes(10, 20, 30, 128), text.Color);
            },
            command => Assert.IsType<PopCommand>(command),
            command => Assert.IsType<PopCommand>(command));
    }

    [Fact]
    public void BuilderUsesEffectiveScaleAndTranslationForText()
    {
        using var fonts = new TextFontContext();
        using var resources = new RenderResourcesContext(fonts.FontManager);
        var sourceRun = Assert.Single(Assert.Single(fonts.CreateLayout("A").Lines).GlyphRuns);
        var glyph = new PositionedGlyph(sourceRun.Glyphs[0].GlyphId, 0, 3, 5, 10, 0, 1, -2, false);
        var layout = new TextLayout(10, 20, TextBounds.Empty,
            [new TextLine(0, 1, 0, 0, 10, 20, 20, 5, [new TextGlyphRun(sourceRun.FontFace, 0, 1, [glyph])])]);
        var command = new DrawTextCommand(
            new Point(7, 11),
            layout,
            10,
            Color.FromSrgbBytes(128, 64, 32, 128));
        var builder = new DrawBuilder();

        builder.Build(
            CommandList(
                Transform(new Point(5, 7), 1.5),
                Transform(new Point(2, 4), 2),
                Opacity(0.5),
                command,
                Pop,
                Pop,
                Pop),
            400,
            300,
            glyphs: resources.Glyphs);

        var binding = Assert.IsType<GlyphRenderBinding>(
            resources.Glyphs!.Resolve(sourceRun.FontFace, glyph.GlyphId, 30));
        Assert.Single(resources.Device.Uploads.Where(upload => upload.Region is not null));
        var first = builder.Vertices[0];
        Assert.Equal(41f + binding.Left, first.X);
        Assert.Equal(55f - binding.Top, first.Y);
        Assert.Equal(first.X + binding.Region.Width, builder.Vertices[2].X);
        Assert.Equal(first.Y + binding.Region.Height, builder.Vertices[2].Y);
        Assert.Equal(binding.Region.X / (float)binding.PageWidth, first.U);
        Assert.Equal(binding.Region.Y / (float)binding.PageHeight, first.V);
        Assert.Equal((binding.Region.X + 0.5f) / binding.PageWidth, first.ClampMinU);
        Assert.Equal((binding.Region.Y + 0.5f) / binding.PageHeight, first.ClampMinV);
        Assert.Equal((binding.Region.X + binding.Region.Width - 0.5f) / binding.PageWidth, first.ClampMaxU);
        Assert.Equal((binding.Region.Y + binding.Region.Height - 0.5f) / binding.PageHeight, first.ClampMaxV);
        Assert.Equal(command.Color.R, first.R);
        Assert.Equal(command.Color.G, first.G);
        Assert.Equal(command.Color.B, first.B);
        Assert.Equal((float)(128 / 255f * 0.5), first.A);
        Assert.Equal(MaterialKind.TextMask, first.MaterialKind);
        Assert.Equal(binding.TextureIndex, first.TextureIndex);
        Assert.Single(builder.Batches.ToArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AbsoluteTransformsControlTextPositionAndRasterSizeUntilRestored(bool separateComponents)
    {
        using var fonts = new TextFontContext();
        using var resources = new RenderResourcesContext(fonts.FontManager);
        var sourceRun = Assert.Single(Assert.Single(fonts.CreateLayout("A").Lines).GlyphRuns);
        var glyph = new PositionedGlyph(sourceRun.Glyphs[0].GlyphId, 0, 3, 5, 10, 0, 1, -2, false);
        var layout = new TextLayout(10, 20, TextBounds.Empty,
            [new TextLine(0, 1, 0, 0, 10, 20, 20, 5, [new TextGlyphRun(sourceRun.FontFace, 0, 1, [glyph])])]);
        var commands = new List<DrawCommand>();
        var context = CreateDrawingContext(commands);
        using (context.PushTransform(new Point(10, 20), 2))
        {
            using (separateComponents
                       ? context.SetTranslate(new Point(30, 40))
                       : context.SetTransform(new Point(30, 40)))
            using (separateComponents ? context.SetScale(1) : default(DrawingScope))
                context.DrawText(new Point(2, 3), layout, 10, Color.White);
            context.DrawText(new Point(2, 3), layout, 10, Color.White);
        }

        context.Complete();
        var builder = new DrawBuilder();
        builder.Build(new DrawCommandList(commands), 100, 100, glyphs: resources.Glyphs);

        var small = Assert.IsType<GlyphRenderBinding>(resources.Glyphs!.Resolve(sourceRun.FontFace, glyph.GlyphId, 10));
        var large = Assert.IsType<GlyphRenderBinding>(resources.Glyphs!.Resolve(sourceRun.FontFace, glyph.GlyphId, 20));
        Assert.Equal(2, resources.Device.Uploads.Count(upload => upload.Region is not null));
        Assert.Equal(2, builder.RectangleCount);
        Assert.Equal(36f + small.Left, builder.Vertices[0].X);
        Assert.Equal(46f - small.Top, builder.Vertices[0].Y);
        Assert.Equal(36f + small.Left + small.Region.Width, builder.Vertices[2].X);
        Assert.Equal(46f - small.Top + small.Region.Height, builder.Vertices[2].Y);
        Assert.Equal(22f + large.Left, builder.Vertices[4].X);
        Assert.Equal(32f - large.Top, builder.Vertices[4].Y);
        Assert.Equal(22f + large.Left + large.Region.Width, builder.Vertices[6].X);
        Assert.Equal(32f - large.Top + large.Region.Height, builder.Vertices[6].Y);
    }

    [Fact]
    public void BuilderSkipsPendingGlyphsAndKeepsCachedGlyphsVisible()
    {
        using var fonts = new TextFontContext();
        using var resources = new RenderResourcesContext(fonts.FontManager);
        var layout = fonts.CreateLayout("CB");
        var run = Assert.Single(Assert.Single(layout.Lines).GlyphRuns);
        var cached =
            Assert.IsType<GlyphRenderBinding>(resources.Glyphs!.Resolve(run.FontFace, run.Glyphs[1].GlyphId, 16));
        var builder = new DrawBuilder();

        resources.Device.UploadHandle = new TestUploadHandle();
        builder.Build(
            CommandList(new DrawTextCommand(Point.Zero, layout, 16, Color.White)),
            100,
            100,
            glyphs: resources.Glyphs);

        Assert.Equal(6u, Assert.Single(builder.Batches.ToArray()).IndexCount);
        Assert.Equal(cached.Region.X / (float)cached.PageWidth, builder.Vertices[0].U);
        Assert.Equal(cached.Region.Y / (float)cached.PageHeight, builder.Vertices[0].V);
        Assert.Equal((cached.Region.X + cached.Region.Width) / (float)cached.PageWidth, builder.Vertices[2].U);
        Assert.Equal((cached.Region.Y + cached.Region.Height) / (float)cached.PageHeight, builder.Vertices[2].V);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InvisibleTextDoesNotResolveGlyphs(bool emptyClip)
    {
        using var fonts = new TextFontContext();
        using var resources = new RenderResourcesContext(fonts.FontManager);
        var layout = fonts.CreateLayout("A");
        var builder = new DrawBuilder();
        DrawCommand scope = emptyClip ? Clip(Rect.Zero) : Opacity(0);

        builder.Build(
            CommandList(
                scope,
                new DrawTextCommand(Point.Zero, layout, 16, Color.White),
                Pop),
            100,
            100,
            glyphs: resources.Glyphs);

        Assert.DoesNotContain(resources.Device.Uploads, upload => upload.Region is not null);
        Assert.Empty(builder.Vertices.ToArray());
    }

    [Fact]
    public void BuilderUsesClipParametersAndPreservesConservativeGlyphInkCulling()
    {
        using var fonts = new TextFontContext();
        using var resources = new RenderResourcesContext(fonts.FontManager);
        var sourceRun = Assert.Single(Assert.Single(fonts.CreateLayout("A").Lines).GlyphRuns);
        var glyph = new PositionedGlyph(sourceRun.Glyphs[0].GlyphId, 0, 0, 0, 1, 0, 0, 0, false);
        var layout = new TextLayout(1, 1, TextBounds.Empty,
            [new TextLine(0, 1, 0, 0, 1, 1, 1, 0, [new TextGlyphRun(sourceRun.FontFace, 0, 1, [glyph])])]);
        var binding =
            Assert.IsType<GlyphRenderBinding>(resources.Glyphs!.Resolve(sourceRun.FontFace, glyph.GlyphId, 16));
        var builder = new DrawBuilder();

        builder.Build(
            CommandList(
                Clip(new Rect(2.2, 0, 0.1, 10)),
                new DrawTextCommand(new Point(2.1 - binding.Region.Width - binding.Left, binding.Top),
                    layout, 16, Color.White),
                Pop),
            100, 100,
            glyphs: resources.Glyphs);

        Assert.Equal(1, builder.RectangleCount);
        Assert.Equal(2f, builder.Vertices[0].X);
        Assert.Equal(2.1f, builder.Vertices[2].X);
        Assert.Equal(new Scissor(0, 0, 100, 100), Assert.Single(builder.Batches.ToArray()).Scissor);
        var data = builder.DrawData[(int)builder.Vertices[0].DrawDataIndex];
        var clip = builder.ClipData[(int)data.ClipIndex];
        Assert.Equal(2.2f, clip.Bounds.X);
        Assert.Equal(2.3f, clip.Bounds.Z);
    }

    [Fact]
    public void BuilderPreservesMaterialOrderAcrossTextureSlotsInOneBatch()
    {
        using var fonts = new TextFontContext();
        using var resources = new RenderResourcesContext(fonts.FontManager);
        var layout = fonts.CreateLayout("AB");
        var run = Assert.Single(Assert.Single(layout.Lines).GlyphRuns);
        var glyphs = run.Glyphs;
        var image = Image.FromRgba(new byte[4], 1, 1);
        var imageBinding = Assert.IsType<TextureBinding>(resources.Images.Resolve(image));
        var text = new DrawTextCommand(
            Point.Zero,
            layout,
            16,
            Color.White);
        var builder = new DrawBuilder();

        builder.Build(
            CommandList(
                new FillRectangleCommand(new Rect(0, 0, 1, 1), Color.Red),
                text,
                new DrawImageCommand(new Rect(0, 0, 1, 1), image, image.FullSourceRect,
                    ImageSamplingMode.Linear)),
            100,
            100,
            resources.Images,
            resources.Glyphs);

        var first = Assert.IsType<GlyphRenderBinding>(resources.Glyphs!.Resolve(run.FontFace, glyphs[0].GlyphId, 16));
        var second = Assert.IsType<GlyphRenderBinding>(resources.Glyphs!.Resolve(run.FontFace, glyphs[1].GlyphId, 16));
        Assert.NotEqual(first.TextureIndex, imageBinding.TextureIndex);
        Assert.Equal(24u, Assert.Single(builder.Batches.ToArray()).IndexCount);
        Assert.Equal(
            [
                (MaterialKind.Solid, 0u),
                (MaterialKind.TextMask, first.TextureIndex),
                (MaterialKind.TextMask, second.TextureIndex),
                (MaterialKind.ImageLinear, imageBinding.TextureIndex)
            ],
            builder.Vertices.ToArray().Chunk(4)
                .Select(vertices => (vertices[0].MaterialKind, vertices[0].TextureIndex)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    public void ParameterizedClipKeepsOneGlyphQuadAndPreservesAtlasMapping(double radius)
    {
        using var fonts = new TextFontContext();
        using var resources = new RenderResourcesContext(fonts.FontManager);
        var source = Assert.Single(Assert.Single(fonts.CreateLayout("A").Lines).GlyphRuns);
        var glyph = new PositionedGlyph(source.Glyphs[0].GlyphId, 0, 0, 0, 8, 0, 0, 0, false);
        var layout = new TextLayout(8, 8, TextBounds.Empty,
            [new TextLine(0, 1, 0, 0, 8, 8, 8, 0, [new TextGlyphRun(source.FontFace, 0, 1, [glyph])])]);
        var binding = Assert.IsType<GlyphRenderBinding>(resources.Glyphs!.Resolve(source.FontFace, glyph.GlyphId, 16));
        var bounds = new Rect(2, 1, 4, 5);
        DrawCommand clip = radius == 0
            ? new PushClipCommand(bounds)
            : new PushRoundedClipCommand(new RoundedClipGeometry(
                new RoundedRectangle(bounds, new CornerRadius(radius))));
        var builder = new DrawBuilder();
        builder.Build(CommandList(clip,
                new DrawTextCommand(new Point(-binding.Left, binding.Top), layout, 16, Color.White), Pop),
            32, 32, glyphs: resources.Glyphs);
        for (var i = 0; i < builder.VertexCount; i++)
        {
            var vertex = builder.Vertices[i];
            Assert.Equal((binding.Region.X + vertex.X) / binding.PageWidth, vertex.U, 6);
            Assert.Equal((binding.Region.Y + vertex.Y) / binding.PageHeight, vertex.V, 6);
            Assert.Equal((binding.Region.X + 0.5f) / binding.PageWidth, vertex.ClampMinU);
            Assert.Equal((binding.Region.X + binding.Region.Width - 0.5f) / binding.PageWidth, vertex.ClampMaxU);
            Assert.Equal((binding.Region.Y + 0.5f) / binding.PageHeight, vertex.ClampMinV);
            Assert.Equal((binding.Region.Y + binding.Region.Height - 0.5f) / binding.PageHeight, vertex.ClampMaxV);
            Assert.Equal(1f, vertex.A);
            Assert.Equal(MaterialKind.TextMask, vertex.MaterialKind);
            Assert.Equal(binding.TextureIndex, vertex.TextureIndex);
        }

        Assert.Equal(4, builder.VertexCount);
        Assert.Equal(2f, builder.Vertices[0].X);
        Assert.Equal(1f, builder.Vertices[0].Y);
        Assert.Equal(6f, builder.Vertices[2].X);
        Assert.Equal(6f, builder.Vertices[2].Y);
        Assert.Equal(0, builder.CellCoverageEvaluations);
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

    private static DrawingContext CreateDrawingContext(List<DrawCommand> commands) =>
        new(commands);
}
