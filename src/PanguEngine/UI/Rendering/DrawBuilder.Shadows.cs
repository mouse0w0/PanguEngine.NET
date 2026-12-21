using PanguEngine.Graphics;
using PanguEngine.Graphics.Text;
using PanguEngine.UI.Drawing;
using PanguEngine.UI.Drawing.Geometry;

namespace PanguEngine.UI.Rendering;

internal sealed partial class DrawBuilder
{
    private readonly List<(PhysicalBounds Bounds, GlyphRenderBinding Binding)> _textGlyphs = [];

    private void AppendTextLayers(DrawTextCommand command, DrawingState state, Scissor scissor,
        ShadowAtlas.FramePages? shadows)
    {
        for (var i = command.Shadows.Count - 1; i >= 0; i--)
        {
            var layer = command.Shadows[i];
            var color = layer.Color ?? command.ShadowColor;
            if (color.A == 0)
                continue;
            var x = Finite(layer.OffsetX * state.Scale);
            var y = Finite(layer.OffsetY * state.Scale);
            var sigma = (float)(layer.BlurRadius * state.Scale / 2);
            if (sigma == 0)
            {
                foreach (var glyph in _textGlyphs)
                    AppendGlyph(Translate(glyph.Bounds, x, y), glyph.Binding, scissor, color, state.Opacity);
                continue;
            }

            var padding = checked((int)Math.Ceiling(3d * sigma));
            var left = double.PositiveInfinity;
            var top = double.PositiveInfinity;
            var right = double.NegativeInfinity;
            var bottom = double.NegativeInfinity;
            foreach (var glyph in _textGlyphs)
            {
                var ink = Translate(glyph.Bounds, x, y);
                var bounds = new PhysicalBounds(ink.Left - padding, ink.Top - padding,
                    ink.Right + padding, ink.Bottom + padding);
                if (!Intersects(bounds, scissor))
                    continue;
                left = Math.Min(left, bounds.Left);
                top = Math.Min(top, bounds.Top);
                right = Math.Max(right, bounds.Right);
                bottom = Math.Max(bottom, bounds.Bottom);
            }
            if (right <= left || bottom <= top)
                continue;

            var output = VisiblePixels(new Rect(left, top, right - left, bottom - top), scissor);
            if (!HasVisiblePixels(output))
                continue;
            var mask = AllocateMask(shadows, output, sigma, padding);
            foreach (var glyph in _textGlyphs)
                AppendGlyph(Translate(glyph.Bounds, x + mask.X, y + mask.Y), glyph.Binding,
                    mask.Scissor, Color.White, 1, mask: true);
            CompositeMask(mask, scissor, GetClipIndex(state.ClipGeometry, output), color, state.Opacity);
        }

        if (command.Color.A != 0)
        {
            foreach (var glyph in _textGlyphs)
                AppendGlyph(glyph.Bounds, glyph.Binding, scissor, command.Color, state.Opacity);
        }
    }

    private void AppendBoxShadow(DrawBoxShadowCommand command, DrawingState state, Scissor scissor,
        ShadowAtlas.FramePages? shadows)
    {
        var layer = command.Shadow;
        var outer = TransformShape(command.Outer, state.Scale, state.X, state.Y);
        var edge = layer.Inset ? TransformShape(command.Inner, state.Scale, state.X, state.Y) : outer;
        var spread = Finite((layer.Inset ? -layer.SpreadRadius : layer.SpreadRadius) * state.Scale);
        var bounds = edge.Bounds;
        var width = Finite(bounds.Width + 2 * spread);
        var height = Finite(bounds.Height + 2 * spread);
        var empty = width <= 0 || height <= 0;
        if (empty && !layer.Inset)
            return;

        var shifted = new Rect(bounds.X + layer.OffsetX * state.Scale - spread,
            bounds.Y + layer.OffsetY * state.Scale - spread, Math.Max(0, width), Math.Max(0, height));
        var source = new RoundedRectangle(shifted, Spread(edge.TopLeft, spread), Spread(edge.TopRight, spread),
            Spread(edge.BottomRight, spread), Spread(edge.BottomLeft, spread));
        var sigma = empty ? 0 : (float)(layer.BlurRadius * state.Scale / 2);
        if (sigma == 0 && source == edge)
            return;
        var padding = checked((int)Math.Ceiling(3d * sigma));
        var output = VisiblePixels(Expand(layer.Inset ? bounds : shifted, layer.Inset ? 1 : padding + 1d), scissor);
        if (!HasVisiblePixels(output))
            return;
        if (layer.Inset ? Contains(source, Expand(output, padding + 1d)) : Contains(edge, output))
            return;

        var clip = GetClipIndex(state.ClipGeometry, output);
        if (layer.Inset && outer != edge)
            clip = AddClip(outer, clip);
        if (sigma == 0)
        {
            var fill = layer.Inset ? edge : source;
            var hole = layer.Inset ? source : edge;
            var data = AddDrawData(new GpuDrawData(clip, AddClip(fill), empty ? 0 : AddClip(hole),
                border: ConvertColor(command.Color, state.Opacity), decoration: 1));
            if (!empty && TryGetSafeHole(hole, output, out var safeHole))
                AppendAnalyticRing(output, safeHole, scissor, data);
            else
                AppendAnalyticQuad(output, scissor, data);
            return;
        }

        var mask = AllocateMask(shadows, output, sigma, padding);
        var local = TransformShape(source, 1, mask.X, mask.Y);
        var region = mask.Region;
        var quad = new PhysicalBounds(region.X, region.Y, region.X + region.Width, region.Y + region.Height);
        AppendQuadRaw(quad, mask.Scissor, MaterialKind.Solid, 0, 1, 1, 1, 1, 0, 0, 0, 0, 0, 0,
            drawDataIndex: GetDrawDataIndex(AddClip(local, exclude: layer.Inset)), mask: true);
        CompositeMask(mask, scissor, AddClip(edge, clip, exclude: !layer.Inset), command.Color, state.Opacity);
    }

    private static Point Spread(Point radius, double distance) =>
        new(SpreadRadius(radius.X, distance), SpreadRadius(radius.Y, distance));

    private static double SpreadRadius(double radius, double distance)
    {
        if (radius >= distance)
            return Math.Max(0, radius + distance);
        var ratio = 1 - radius / distance;
        return radius + distance * (1 - ratio * ratio * ratio);
    }

    private static PhysicalBounds Translate(PhysicalBounds bounds, double x, double y) =>
        new(bounds.Left + x, bounds.Top + y, bounds.Right + x, bounds.Bottom + y);

    private static Rect VisiblePixels(Rect bounds, Scissor scissor)
    {
        var left = Math.Max(Math.Floor(bounds.X), scissor.X);
        var top = Math.Max(Math.Floor(bounds.Y), scissor.Y);
        var right = Math.Min(Math.Ceiling(bounds.X + bounds.Width), (double)scissor.X + scissor.Width);
        var bottom = Math.Min(Math.Ceiling(bounds.Y + bounds.Height), (double)scissor.Y + scissor.Height);
        return new Rect(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
    }

    private bool HasVisiblePixels(Rect output) => output.Width > 0 && output.Height > 0 &&
        (_activeClip is null || _activeClip.Intersects(Expand(output, 1)));

    private ShadowMask AllocateMask(ShadowAtlas.FramePages? shadows, Rect output, float sigma, int padding)
    {
        if (shadows is null)
            throw new NotSupportedException("Blurred shadows require shadow rendering resources.");
        var (page, region) = shadows.Allocate(checked((uint)(output.Width + 2d * padding)),
            checked((uint)(output.Height + 2d * padding)));
        return new ShadowMask(page, region, output, padding, sigma, (uint)_maskIndices.Count);
    }

    private void CompositeMask(ShadowMask mask, Scissor scissor, uint clip, Color color, double opacity)
    {
        var count = (uint)_maskIndices.Count - mask.FirstIndex;
        if (count == 0)
            return;
        mask.Page.Jobs.Add(new ShadowAtlas.Job(mask.Region, mask.Padding, mask.Sigma, mask.FirstIndex, count));
        var output = mask.Output;
        var bounds = new PhysicalBounds(output.X, output.Y, output.X + output.Width, output.Y + output.Height);
        var x = (double)mask.Region.X + mask.Padding;
        var y = (double)mask.Region.Y + mask.Padding;
        var width = mask.Page.Result.Width;
        var height = mask.Page.Result.Height;
        var (minU, maxU) = GetNormalizedClamp(x, output.Width, width);
        var (minV, maxV) = GetNormalizedClamp(y, output.Height, height);
        _legacyQuadCount++;
        AppendQuadRaw(bounds, scissor, MaterialKind.TextMask, mask.Page.TextureIndex,
            color.R, color.G, color.B, (float)(color.A * opacity), (float)(x / width), (float)(y / height),
            minU, minV, maxU, maxV, (float)((x + output.Width) / width), (float)((y + output.Height) / height),
            GetDrawDataIndex(clip));
    }

    private readonly record struct ShadowMask(ShadowAtlas.Page Page, AtlasRegion Region, Rect Output,
        int Padding, float Sigma, uint FirstIndex)
    {
        internal double X => Region.X + Padding - Output.X;
        internal double Y => Region.Y + Padding - Output.Y;
        internal Scissor Scissor => new((int)Region.X, (int)Region.Y, Region.Width, Region.Height);
    }
}
