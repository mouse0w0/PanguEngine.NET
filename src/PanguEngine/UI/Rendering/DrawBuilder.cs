using System.Runtime.InteropServices;
using PanguEngine.Graphics;
using PanguEngine.Graphics.Text;
using PanguEngine.UI.Drawing;
using PanguEngine.UI.Drawing.Geometry;

namespace PanguEngine.UI.Rendering;

[StructLayout(LayoutKind.Sequential)]
internal readonly struct Vertex
{
    private const int TextureIndexShift = 2;
    private const int DrawDataIndexShift = 10;
    private const uint MaterialKindMask = (1u << TextureIndexShift) - 1;
    private const uint TextureIndexMask = (1u << (DrawDataIndexShift - TextureIndexShift)) - 1;

    internal const uint SizeInBytes = 52;
    internal const uint MaxDrawDataIndex = uint.MaxValue >> DrawDataIndexShift;

    internal static readonly VertexInputDescription VertexInput = new(
        [new VertexBufferLayoutDescription(0, SizeInBytes)],
        [
            new VertexAttributeDescription(0, 0, VertexAttributeFormat.Float32x2, 0),
            new VertexAttributeDescription(1, 0, VertexAttributeFormat.Float32x4, 8),
            new VertexAttributeDescription(2, 0, VertexAttributeFormat.Float32x2, 24),
            new VertexAttributeDescription(3, 0, VertexAttributeFormat.Float32x4, 32),
            new VertexAttributeDescription(4, 0, VertexAttributeFormat.UInt32, 48)
        ]);

    internal Vertex(
        float x,
        float y,
        float r,
        float g,
        float b,
        float a,
        float u = 0,
        float v = 0,
        float clampMinU = 0,
        float clampMinV = 0,
        float clampMaxU = 0,
        float clampMaxV = 0,
        MaterialKind materialKind = MaterialKind.Solid,
        uint textureIndex = 0,
        uint drawDataIndex = 0)
    {
        X = x;
        Y = y;
        R = r;
        G = g;
        B = b;
        A = a;
        U = u;
        V = v;
        ClampMinU = clampMinU;
        ClampMinV = clampMinV;
        ClampMaxU = clampMaxU;
        ClampMaxV = clampMaxV;
        DrawMetadata = (drawDataIndex << DrawDataIndexShift) |
                       (textureIndex << TextureIndexShift) | (uint)materialKind;
    }

    internal readonly float X;
    internal readonly float Y;
    internal readonly float R;
    internal readonly float G;
    internal readonly float B;
    internal readonly float A;
    internal readonly float U;
    internal readonly float V;
    internal readonly float ClampMinU;
    internal readonly float ClampMinV;
    internal readonly float ClampMaxU;
    internal readonly float ClampMaxV;
    internal readonly uint DrawMetadata;
    internal MaterialKind MaterialKind => (MaterialKind)(DrawMetadata & MaterialKindMask);
    internal uint TextureIndex => (DrawMetadata >> TextureIndexShift) & TextureIndexMask;
    internal uint DrawDataIndex => DrawMetadata >> DrawDataIndexShift;
}

internal readonly record struct Scissor(int X, int Y, uint Width, uint Height);

internal enum MaterialKind : uint
{
    Solid,
    ImageNearest,
    ImageLinear,
    TextMask
}

internal readonly record struct Batch
{
    internal Batch(
        Scissor scissor,
        uint firstIndex,
        uint indexCount)
    {
        Scissor = scissor;
        FirstIndex = firstIndex;
        IndexCount = indexCount;
    }

    internal Scissor Scissor { get; }
    internal uint FirstIndex { get; }
    internal uint IndexCount { get; }
}

internal sealed partial class DrawBuilder
{
    private readonly List<Vertex> _vertices = [];
    private readonly List<uint> _indices = [];
    private readonly List<Batch> _batches = [];
    private readonly List<DrawingState> _states = [];
    private readonly GeometryRasterizer _geometryRasterizer = new();
    private int _legacyQuadCount;

    internal ReadOnlySpan<Vertex> Vertices => CollectionsMarshal.AsSpan(_vertices);
    internal ReadOnlySpan<uint> Indices => CollectionsMarshal.AsSpan(_indices);
    internal ReadOnlySpan<Batch> Batches => CollectionsMarshal.AsSpan(_batches);
    internal int RectangleCount => _legacyQuadCount;
    internal int VertexCount => _vertices.Count;
    internal int IndexCount => _indices.Count;
    internal long CellCoverageEvaluations => _geometryRasterizer.CellCoverageEvaluations;

    internal void Build(
        DrawCommandList commands,
        uint framebufferWidth,
        uint framebufferHeight,
        bool convertSrgbToLinear,
        ImageRenderResources? images = null,
        GlyphRenderResources? glyphs = null)
    {
        ArgumentNullException.ThrowIfNull(commands);
        _vertices.Clear();
        _indices.Clear();
        _batches.Clear();
        ResetGpuData();
        _legacyQuadCount = 0;
        if (framebufferWidth == 0 || framebufferHeight == 0)
            return;

        var state = new DrawingState(0, 0, 1, null, 1);
        try
        {
            foreach (var command in commands)
            {
                switch (command)
                {
                    case PushTransformCommand transform:
                        _states.Add(state);
                        var scale = Finite(state.Scale * transform.Scale);
                        if (scale <= 0)
                            throw new InvalidOperationException("UI drawing produced a non-positive scale.");
                        state = state with
                        {
                            X = Finite(state.X + state.Scale * transform.Translation.X),
                            Y = Finite(state.Y + state.Scale * transform.Translation.Y),
                            Scale = scale
                        };
                        continue;
                    case SetTransformCommand absoluteTransform:
                        _states.Add(state);
                        state = state with
                        {
                            X = absoluteTransform.Translation.X,
                            Y = absoluteTransform.Translation.Y,
                            Scale = absoluteTransform.Scale
                        };
                        continue;
                    case SetTranslateCommand absoluteTranslation:
                        _states.Add(state);
                        state = state with
                        {
                            X = absoluteTranslation.Translation.X,
                            Y = absoluteTranslation.Translation.Y
                        };
                        continue;
                    case SetScaleCommand absoluteScale:
                        _states.Add(state);
                        state = state with { Scale = absoluteScale.Scale };
                        continue;
                    case PushClipCommand clip:
                        _states.Add(state);
                        state = PushClip(state, new RoundedClipGeometry(
                            new RoundedRectangle(clip.Clip, CornerRadius.Zero)));
                        continue;
                    case PushRoundedClipCommand roundedClip:
                        _states.Add(state);
                        state = PushClip(state, roundedClip.Geometry, roundedClip.SnapImageBounds);
                        continue;
                    case PushOpacityCommand opacity:
                        _states.Add(state);
                        state = state with { Opacity = state.Opacity * opacity.Opacity };
                        continue;
                    case PopCommand:
                        state = _states[^1];
                        _states.RemoveAt(_states.Count - 1);
                        continue;
                }

                if (state.Opacity == 0 ||
                    !TryGetScissor(state.Clip, framebufferWidth, framebufferHeight, out var scissor))
                {
                    continue;
                }

                _activeClip = state.ClipGeometry;
                _imagePartitionBounds = state.ImagePartitionBounds;
                switch (command)
                {
                    case FillRoundedRectangleCommand roundedFill:
                        AppendRoundedFill(roundedFill, state, scissor, convertSrgbToLinear);
                        break;
                    case DrawRoundedShapeCommand roundedShape:
                        AppendRoundedShape(roundedShape, state, scissor, convertSrgbToLinear);
                        break;
                    case DrawRoundedDecorationCommand decoration:
                        AppendRoundedDecoration(decoration, state, scissor, convertSrgbToLinear);
                        break;
                    case FillRectangleCommand rectangle:
                        AppendRectangle(
                            rectangle,
                            framebufferWidth,
                            framebufferHeight,
                            state,
                            scissor,
                            convertSrgbToLinear);
                        break;
                    case DrawGeometryCommand geometry:
                        AppendGeometryCommand(
                            geometry,
                            state,
                            scissor,
                            convertSrgbToLinear);
                        break;
                    case DrawImageCommand image:
                        if (!TryGetImageBounds(image.Bounds, state, scissor, out var imageBounds))
                        {
                            break;
                        }

                        if (images is null)
                            throw new NotSupportedException("Image drawing requires image rendering resources.");
                        if (images.Resolve(image.Image) is { } binding)
                        {
                            AppendTexture(
                                image.SourceRect,
                                image.SamplingMode,
                                binding,
                                imageBounds,
                                scissor,
                                state.Opacity);
                        }

                        break;
                    case DrawTextureCommand texture:
                        if (!TryGetImageBounds(texture.Bounds, state, scissor, out var textureBounds))
                            break;
                        if (state.ClipGeometry is { } textureClip && !textureClip.Intersects(Expand(
                                IntersectBounds(textureBounds,
                                    new Rect(scissor.X, scissor.Y, scissor.Width, scissor.Height)), 1)))
                            break;
                        if (texture.Source.Resolve(texture.Bounds.Width * state.Scale,
                                texture.Bounds.Height * state.Scale) is { } textureBinding)
                        {
                            if (textureBinding.TextureIndex >= TextureTable.SlotCount)
                                throw new ArgumentOutOfRangeException(nameof(textureBinding.TextureIndex),
                                    "The texture index must be within the shared texture table.");
                            AppendTexture(new Rect(0, 0, textureBinding.Region.Width, textureBinding.Region.Height),
                                texture.SamplingMode, textureBinding, textureBounds, scissor, state.Opacity);
                        }

                        break;
                    case DrawTextCommand text:
                        if (glyphs is null)
                            throw new NotSupportedException("Text drawing requires glyph rendering resources.");
                        AppendText(text, glyphs, state, scissor, convertSrgbToLinear);
                        break;
                    default:
                        throw new NotSupportedException(
                            $"UI draw command '{command.GetType().Name}' is not supported.");
                }
            }

            if (_indices.Count > 0)
                _batches.Add(new Batch(new Scissor(0, 0, framebufferWidth, framebufferHeight),
                    0, checked((uint)_indices.Count)));
        }
        catch
        {
            _vertices.Clear();
            _indices.Clear();
            _batches.Clear();
            ResetGpuData();
            _legacyQuadCount = 0;
            throw;
        }
        finally
        {
            _states.Clear();
            _activeClip = null;
            _imagePartitionBounds = null;
        }
    }

    internal static int GrowCapacity(int currentCapacity, int requiredCapacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(currentCapacity);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(requiredCapacity);
        if (currentCapacity >= requiredCapacity)
            return currentCapacity;

        var capacity = Math.Max(currentCapacity, 1);
        while (capacity < requiredCapacity)
        {
            if (capacity > int.MaxValue / 2)
                return requiredCapacity;
            capacity = checked(capacity * 2);
        }

        return capacity;
    }

    private void AppendRectangle(
        FillRectangleCommand command,
        uint framebufferWidth,
        uint framebufferHeight,
        DrawingState state,
        Scissor scissor,
        bool convertSrgbToLinear)
    {
        if (!TryGetPhysicalBounds(command.Bounds, framebufferWidth, framebufferHeight, state, out var bounds) ||
            !Intersects(bounds, scissor))
        {
            return;
        }

        var color = command.Color;
        var r = ToColorChannel(color.R, convertSrgbToLinear);
        var g = ToColorChannel(color.G, convertSrgbToLinear);
        var b = ToColorChannel(color.B, convertSrgbToLinear);
        var a = (float)(color.A / 255.0 * state.Opacity);
        AppendGeometry(
            bounds,
            scissor,
            MaterialKind.Solid,
            0,
            r,
            g,
            b,
            a,
            0,
            0,
            0,
            0,
            0,
            0);
    }

    private void AppendTexture(
        Rect source,
        ImageSamplingMode samplingMode,
        TextureBinding binding,
        Rect bounds,
        Scissor scissor,
        double opacity)
    {
        var physicalBounds = new PhysicalBounds(bounds.X, bounds.Y,
            bounds.X + bounds.Width, bounds.Y + bounds.Height);
        if (_imagePartitionBounds is { } partition)
            physicalBounds = SnapImageBounds(physicalBounds, partition);
        var left = Math.Max(physicalBounds.Left, scissor.X);
        var top = Math.Max(physicalBounds.Top, scissor.Y);
        var right = Math.Min(physicalBounds.Right, (double)scissor.X + scissor.Width);
        var bottom = Math.Min(physicalBounds.Bottom, (double)scissor.Y + scissor.Height);
        var textureWidth = (double)binding.TextureWidth;
        var textureHeight = (double)binding.TextureHeight;
        var sourceX = binding.Region.X + source.X;
        var sourceY = binding.Region.Y + source.Y;
        var u0 = (sourceX + (left - bounds.X) / bounds.Width * source.Width) / textureWidth;
        var v0 = (sourceY + (top - bounds.Y) / bounds.Height * source.Height) / textureHeight;
        var u1 = (sourceX + (right - bounds.X) / bounds.Width * source.Width) / textureWidth;
        var v1 = (sourceY + (bottom - bounds.Y) / bounds.Height * source.Height) / textureHeight;
        var (clampMinU, clampMaxU) = GetNormalizedClamp(sourceX, source.Width, textureWidth);
        var (clampMinV, clampMaxV) = GetNormalizedClamp(sourceY, source.Height, textureHeight);
        var materialKind = samplingMode == ImageSamplingMode.Nearest
            ? MaterialKind.ImageNearest
            : MaterialKind.ImageLinear;
        AppendGeometry(
            new PhysicalBounds(left, top, right, bottom),
            scissor,
            materialKind,
            binding.TextureIndex,
            1,
            1,
            1,
            (float)opacity,
            (float)u0,
            (float)v0,
            clampMinU,
            clampMinV,
            clampMaxU,
            clampMaxV,
            (float)u1,
            (float)v1);
    }

    private void AppendText(
        DrawTextCommand command,
        GlyphRenderResources glyphs,
        DrawingState state,
        Scissor scissor,
        bool convertSrgbToLinear)
    {
        var pixelSize = GlyphRasterization.GetPixelSize(command.FontSize, state.Scale);
        var color = command.Color;
        var r = ToColorChannel(color.R, convertSrgbToLinear);
        var g = ToColorChannel(color.G, convertSrgbToLinear);
        var b = ToColorChannel(color.B, convertSrgbToLinear);
        var a = (float)(color.A / 255.0 * state.Opacity);
        foreach (var line in command.Layout.Lines)
        {
            foreach (var run in line.GlyphRuns)
            {
                foreach (var glyph in run.Glyphs)
                {
                    if (glyphs.Resolve(run.FontFace, glyph.GlyphId, pixelSize) is not { } binding)
                        continue;

                    var penX = Finite(state.X + (command.Origin.X + glyph.X + glyph.XOffset) * state.Scale);
                    var baselineY = Finite(state.Y + (command.Origin.Y + glyph.Y + glyph.YOffset) * state.Scale);
                    var bounds = new PhysicalBounds(
                        Finite(penX + binding.Left),
                        Finite(baselineY - binding.Top),
                        Finite(penX + binding.Left + binding.Region.Width),
                        Finite(baselineY - binding.Top + binding.Region.Height));
                    if (!Intersects(bounds, scissor))
                        continue;

                    var pageWidth = (double)binding.PageWidth;
                    var pageHeight = (double)binding.PageHeight;
                    var region = binding.Region;
                    var u0 = region.X / pageWidth;
                    var v0 = region.Y / pageHeight;
                    var u1 = (region.X + region.Width) / pageWidth;
                    var v1 = (region.Y + region.Height) / pageHeight;
                    var (clampMinU, clampMaxU) = GetNormalizedClamp(
                        region.X,
                        region.Width,
                        pageWidth);
                    var (clampMinV, clampMaxV) = GetNormalizedClamp(
                        region.Y,
                        region.Height,
                        pageHeight);
                    AppendGeometry(
                        bounds,
                        scissor,
                        MaterialKind.TextMask,
                        binding.TextureIndex,
                        r,
                        g,
                        b,
                        a,
                        (float)u0,
                        (float)v0,
                        clampMinU,
                        clampMinV,
                        clampMaxU,
                        clampMaxV,
                        (float)u1,
                        (float)v1);
                }
            }
        }
    }

    private void AppendGeometryCommand(
        DrawGeometryCommand command,
        DrawingState state,
        Scissor scissor,
        bool convertSrgbToLinear)
    {
        var color = command.Color;
        var baseAlpha = color.A / 255.0 * state.Opacity;
        if (baseAlpha <= 0)
            return;

        var meshBounds = Transform(command.Mesh.Bounds, state);
        if (!Intersects(new PhysicalBounds(meshBounds.X, meshBounds.Y,
                meshBounds.X + meshBounds.Width, meshBounds.Y + meshBounds.Height), scissor))
            return;
        var geometryClip = state.ClipGeometry is { } clip && !clip.Contains(Expand(meshBounds, 1))
            ? clip.GetCpuClip()
            : null;
        var quads = _geometryRasterizer.Rasterize(
            command.Mesh,
            state.Scale,
            state.X,
            state.Y,
            scissor,
            geometryClip);
        if (quads.Count == 0)
            return;

        var r = ToColorChannel(color.R, convertSrgbToLinear);
        var g = ToColorChannel(color.G, convertSrgbToLinear);
        var b = ToColorChannel(color.B, convertSrgbToLinear);
        foreach (var quad in quads)
        {
            AppendQuadRaw(
                new PhysicalBounds(
                    quad.X,
                    quad.Y,
                    quad.X + (double)quad.Width,
                    quad.Y + (double)quad.Height),
                scissor,
                MaterialKind.Solid,
                0,
                r,
                g,
                b,
                (float)(baseAlpha * quad.Coverage),
                0,
                0,
                0,
                0,
                0,
                0);
        }
    }

    private void AppendGeometry(
        PhysicalBounds bounds,
        Scissor scissor,
        MaterialKind materialKind,
        uint textureIndex,
        float r,
        float g,
        float b,
        float a,
        float u0,
        float v0,
        float clampMinU,
        float clampMinV,
        float clampMaxU,
        float clampMaxV,
        float u1 = 0,
        float v1 = 0)
    {
        _legacyQuadCount++;
        AppendQuad(
            bounds,
            scissor,
            materialKind,
            textureIndex,
            r,
            g,
            b,
            a,
            u0,
            v0,
            clampMinU,
            clampMinV,
            clampMaxU,
            clampMaxV,
            u1,
            v1);
    }

    private void AppendQuadRaw(
        PhysicalBounds bounds,
        Scissor scissor,
        MaterialKind materialKind,
        uint textureIndex,
        float r,
        float g,
        float b,
        float a,
        float u0,
        float v0,
        float clampMinU,
        float clampMinV,
        float clampMaxU,
        float clampMaxV,
        float u1 = 0,
        float v1 = 0,
        uint drawDataIndex = 0)
    {
        if (_activeClip is not null)
        {
            var left = Math.Max(bounds.Left, scissor.X);
            var top = Math.Max(bounds.Top, scissor.Y);
            var right = Math.Min(bounds.Right, (double)scissor.X + scissor.Width);
            var bottom = Math.Min(bounds.Bottom, (double)scissor.Y + scissor.Height);
            if (right <= left || bottom <= top)
                return;
            if (left != bounds.Left || top != bounds.Top || right != bounds.Right || bottom != bounds.Bottom)
            {
                var clippedU0 = Map(left, bounds.Left, bounds.Right, u0, u1);
                var clippedU1 = Map(right, bounds.Left, bounds.Right, u0, u1);
                var clippedV0 = Map(top, bounds.Top, bounds.Bottom, v0, v1);
                var clippedV1 = Map(bottom, bounds.Top, bounds.Bottom, v0, v1);
                bounds = new PhysicalBounds(left, top, right, bottom);
                u0 = clippedU0;
                u1 = clippedU1;
                v0 = clippedV0;
                v1 = clippedV1;
            }
        }

        var vertexBase = checked((uint)_vertices.Count);
        _vertices.Add(new Vertex(
            (float)bounds.Left,
            (float)bounds.Top,
            r,
            g,
            b,
            a,
            u0,
            v0,
            clampMinU,
            clampMinV,
            clampMaxU,
            clampMaxV,
            materialKind,
            textureIndex,
            drawDataIndex));
        _vertices.Add(new Vertex(
            (float)bounds.Right,
            (float)bounds.Top,
            r,
            g,
            b,
            a,
            u1,
            v0,
            clampMinU,
            clampMinV,
            clampMaxU,
            clampMaxV,
            materialKind,
            textureIndex,
            drawDataIndex));
        _vertices.Add(new Vertex(
            (float)bounds.Right,
            (float)bounds.Bottom,
            r,
            g,
            b,
            a,
            u1,
            v1,
            clampMinU,
            clampMinV,
            clampMaxU,
            clampMaxV,
            materialKind,
            textureIndex,
            drawDataIndex));
        _vertices.Add(new Vertex(
            (float)bounds.Left,
            (float)bounds.Bottom,
            r,
            g,
            b,
            a,
            u0,
            v1,
            clampMinU,
            clampMinV,
            clampMaxU,
            clampMaxV,
            materialKind,
            textureIndex,
            drawDataIndex));

        _indices.Add(vertexBase);
        _indices.Add(checked(vertexBase + 1));
        _indices.Add(checked(vertexBase + 2));
        _indices.Add(checked(vertexBase + 2));
        _indices.Add(checked(vertexBase + 3));
        _indices.Add(vertexBase);
    }

    private static (float Min, float Max) GetNormalizedClamp(
        double origin,
        double length,
        double textureLength)
    {
        var min = length >= 1 ? origin + 0.5 : origin + length / 2;
        var max = length >= 1 ? origin + length - 0.5 : min;
        return ((float)(min / textureLength), (float)(max / textureLength));
    }

    private static bool TryGetPhysicalBounds(
        Rect bounds,
        uint framebufferWidth,
        uint framebufferHeight,
        DrawingState state,
        out PhysicalBounds physicalBounds)
    {
        var transformed = Transform(bounds, state);
        if (state.Clip is { } clip &&
            (transformed.X + transformed.Width <= clip.X ||
             transformed.Y + transformed.Height <= clip.Y ||
             transformed.X >= clip.X + clip.Width ||
             transformed.Y >= clip.Y + clip.Height))
        {
            physicalBounds = default;
            return false;
        }

        var left = Math.Clamp(transformed.X, 0, framebufferWidth);
        var top = Math.Clamp(transformed.Y, 0, framebufferHeight);
        var right = Math.Clamp(transformed.X + transformed.Width, 0, framebufferWidth);
        var bottom = Math.Clamp(transformed.Y + transformed.Height, 0, framebufferHeight);
        physicalBounds = new PhysicalBounds(left, top, right, bottom);
        return right > left && bottom > top;
    }

    private static bool TryGetScissor(
        Rect? clip,
        uint framebufferWidth,
        uint framebufferHeight,
        out Scissor scissor)
    {
        if (clip is null)
        {
            scissor = new Scissor(0, 0, framebufferWidth, framebufferHeight);
            return true;
        }

        var value = clip.Value;
        if (value.Width == 0 || value.Height == 0)
        {
            scissor = default;
            return false;
        }

        var left = Math.Floor(Math.Clamp(value.X, 0, framebufferWidth));
        var top = Math.Floor(Math.Clamp(value.Y, 0, framebufferHeight));
        var right = Math.Ceiling(Math.Clamp(value.X + value.Width, 0, framebufferWidth));
        var bottom = Math.Ceiling(Math.Clamp(value.Y + value.Height, 0, framebufferHeight));
        if (right <= left || bottom <= top)
        {
            scissor = default;
            return false;
        }

        scissor = new Scissor(
            checked((int)left),
            checked((int)top),
            checked((uint)(right - left)),
            checked((uint)(bottom - top)));
        return true;
    }

    private static bool Intersects(PhysicalBounds bounds, Scissor scissor)
    {
        var scissorRight = (double)scissor.X + scissor.Width;
        var scissorBottom = (double)scissor.Y + scissor.Height;
        return bounds.Right > scissor.X &&
               bounds.Bottom > scissor.Y &&
               bounds.Left < scissorRight &&
               bounds.Top < scissorBottom;
    }

    private static Rect Transform(Rect bounds, DrawingState state)
    {
        var x = Finite(state.X + bounds.X * state.Scale);
        var y = Finite(state.Y + bounds.Y * state.Scale);
        var width = Finite(bounds.Width * state.Scale);
        var height = Finite(bounds.Height * state.Scale);
        Finite(x + width);
        Finite(y + height);
        return new Rect(x, y, width, height);
    }

    private static double Finite(double value)
    {
        if (!double.IsFinite(value))
            throw new InvalidOperationException("UI drawing produced a non-finite coordinate or scale.");
        return value;
    }

    private static float ToColorChannel(byte value, bool convertSrgbToLinear)
    {
        var channel = value / 255f;
        if (!convertSrgbToLinear)
            return channel;
        return channel <= 0.04045f
            ? channel / 12.92f
            : MathF.Pow((channel + 0.055f) / 1.055f, 2.4f);
    }

    private readonly record struct PhysicalBounds(
        double Left,
        double Top,
        double Right,
        double Bottom);

    private readonly record struct DrawingState(
        double X,
        double Y,
        double Scale,
        Rect? Clip,
        double Opacity,
        ClipState? ClipGeometry = null,
        Rect? ImagePartitionBounds = null);
}