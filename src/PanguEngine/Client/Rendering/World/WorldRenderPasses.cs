using PanguEngine.Client.Game;
using PanguEngine.Graphics;

namespace PanguEngine.Client.Rendering.World;

/// <summary>
/// Declares the world stages and supplies them with the renderer prepared for the current frame.
/// </summary>
internal sealed class WorldRenderPasses
{
    internal const TextureFormat DepthFormat = TextureFormat.Depth32Float;

    private WorldRenderer? _renderer;
    private WorldRenderState _state;

    internal WorldRenderPasses(RenderGraph graph, RenderGraphColorAttachment color)
    {
        var shadowMaps = AddShadowPasses(graph);
        var depth = graph.CreateTexture(new RenderGraphTextureDescription
        {
            Format = DepthFormat,
            Usage = TextureUsage.DepthStencilAttachment | TextureUsage.Sampled
        });
        ReadOnlyDepth = new RenderGraphDepthStencilAttachment(depth)
        {
            DepthLoadOperation = LoadOperation.Load,
            ReadOnly = true
        };
        var normals = CreateSampledColor(graph, GtaoRenderer.NormalFormat);
        var raw = CreateSampledColor(graph, GtaoRenderer.VisibilityFormat);
        var filtered = CreateSampledColor(graph, GtaoRenderer.VisibilityFormat);
        graph.AddPass(new RenderGraphPassDescription
        {
            Name = "DepthNormals",
            ColorAttachments = [new RenderGraphColorAttachment(normals)],
            DepthStencilAttachment = new RenderGraphDepthStencilAttachment(depth)
        }, context => _renderer?.DrawDepthNormals(context, _state.View));
        graph.AddPass(new RenderGraphPassDescription
        {
            Name = "GTAO",
            SampledTextures = [depth, normals],
            ColorAttachments = [new RenderGraphColorAttachment(raw)]
        }, context => _renderer?.Gtao.Compute(context, context.GetTexture(depth), context.GetTexture(normals),
            _state.GetScreenProjection(context.Width, context.Height)));
        graph.AddPass(new RenderGraphPassDescription
        {
            Name = "GTAODenoise",
            SampledTextures = [depth, normals, raw],
            ColorAttachments = [new RenderGraphColorAttachment(filtered)]
        }, context => _renderer?.Gtao.Denoise(context, context.GetTexture(raw),
            _state.GetScreenProjection(context.Width, context.Height)));
        graph.AddPass(new RenderGraphPassDescription
        {
            Name = "World",
            SampledTextures = [.. shadowMaps, filtered],
            ColorAttachments = [color],
            DepthStencilAttachment = ReadOnlyDepth
        }, context => _renderer?.Draw(context, _state, context.GetTexture(filtered)),
            context => _renderer?.Shadows.PrepareSampling(context, shadowMaps));
        AddTransparencyPasses(graph, color.Texture, shadowMaps);
    }

    internal RenderGraphDepthStencilAttachment ReadOnlyDepth { get; }

    internal void SetFrame(WorldRenderer? renderer, in WorldRenderState state)
    {
        _renderer = renderer;
        _state = state;
    }

    private static RenderGraphTexture CreateSampledColor(RenderGraph graph, TextureFormat format) =>
        graph.CreateTexture(new RenderGraphTextureDescription
        {
            Format = format,
            Usage = TextureUsage.ColorAttachment | TextureUsage.Sampled
        });

    private RenderGraphTexture[] AddShadowPasses(RenderGraph graph)
    {
        var maps = new RenderGraphTexture[ShadowCascade.Count];
        for (var index = 0; index < maps.Length; index++)
        {
            var cascade = index;
            var resolution = ShadowCascade.Resolution(cascade);
            maps[cascade] = graph.CreateTexture(new RenderGraphTextureDescription
            {
                Format = TextureFormat.Depth32Float,
                Usage = TextureUsage.DepthStencilAttachment | TextureUsage.Sampled,
                Size = new RenderGraphTextureSize(resolution, resolution)
            });
            graph.AddPass(new RenderGraphPassDescription
            {
                Name = $"ShadowCascade{cascade}",
                DepthStencilAttachment = new RenderGraphDepthStencilAttachment(maps[cascade])
            }, context => _renderer?.DrawShadow(context, cascade));
        }

        return maps;
    }

    private void AddTransparencyPasses(
        RenderGraph graph,
        RenderGraphTexture windowOutput,
        RenderGraphTexture[] shadowMaps)
    {
        var accumulation = CreateSampledColor(graph, OitRenderer.AccumulationFormat);
        var revealage = CreateSampledColor(graph, OitRenderer.RevealageFormat);
        graph.AddPass(new RenderGraphPassDescription
        {
            Name = "TranslucentAccumulate",
            SampledTextures = shadowMaps,
            ColorAttachments =
            [
                new RenderGraphColorAttachment(accumulation) { ClearColor = Color.FromLinear(0, 0, 0, 0) },
                new RenderGraphColorAttachment(revealage) { ClearColor = Color.FromLinear(1, 1, 1, 1) }
            ],
            DepthStencilAttachment = ReadOnlyDepth
        }, context => _renderer?.DrawTranslucent(context));
        graph.AddPass(new RenderGraphPassDescription
        {
            Name = "TranslucentResolve",
            SampledTextures = [accumulation, revealage],
            ColorAttachments = [new RenderGraphColorAttachment(windowOutput) { LoadOperation = LoadOperation.Load }]
        }, context => _renderer?.Transparency.Resolve(context),
            context => _renderer?.Transparency.PrepareResolve(context.Frame.FrameSlot,
                context.GetTexture(accumulation), context.GetTexture(revealage)));
    }
}
