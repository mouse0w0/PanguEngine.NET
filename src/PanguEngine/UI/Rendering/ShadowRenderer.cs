using System.Runtime.InteropServices;
using PanguEngine.Graphics;

namespace PanguEngine.UI.Rendering;

internal sealed class ShadowRenderer
{
    private readonly TextureTable _textures;
    private readonly GraphicsPipeline _maskPipeline;
    private readonly GraphicsPipeline _blurPipeline;

    internal ShadowRenderer(GraphicsDevice device, TextureTable textures, GraphicsPipelineDescription uiPipeline)
    {
        _textures = textures;
        Atlas = new ShadowAtlas(device, textures);
        Shader? vertex = null;
        Shader? fragment = null;
        try
        {
            _maskPipeline = device.CreateGraphicsPipeline(uiPipeline with
            {
                ColorAttachmentFormats = [TextureFormat.R8Unorm],
                DepthStencilAttachmentFormat = TextureFormat.Undefined
            });
            vertex = UiRenderer.CreateShader(device, ShaderStage.Vertex, "ui_blur.vert");
            fragment = UiRenderer.CreateShader(device, ShaderStage.Fragment, "ui_blur.frag");
            _blurPipeline = device.CreateGraphicsPipeline(new GraphicsPipelineDescription
            {
                Shaders = [vertex, fragment],
                VertexInput = VertexInputDescription.Empty,
                ColorAttachmentFormats = [TextureFormat.R8Unorm],
                DescriptorSetLayouts = [Atlas.BlurLayout],
                PushConstantRanges =
                    [new PushConstantRangeDescription(ShaderStageFlags.Fragment, 0, BlurParameters.SizeInBytes)],
                Rasterizer = new RasterizerDescription { CullMode = CullMode.None }
            });
        }
        catch
        {
            _maskPipeline?.Destroy();
            Atlas.Destroy();
            throw;
        }
        finally
        {
            fragment?.Destroy();
            vertex?.Destroy();
        }
    }

    internal ShadowAtlas Atlas { get; }

    internal void Draw(Frame frame, UiRenderer.FrameResources resources, uint maskIndexOffset)
    {
        var commands = frame.CommandList;
        Atlas.PrepareNewResults(commands);
        foreach (var page in Atlas[frame.FrameSlot].Pages)
        {
            if (page.Jobs.Count == 0)
                continue;

            BeginTarget(commands, page.Mask, LoadOperation.Clear);
            resources.Bind(commands, _maskPipeline, _textures.GetDescriptorSet(frame.FrameSlot),
                page.Mask.Width, page.Mask.Height);
            foreach (var job in page.Jobs)
            {
                var region = job.Region;
                commands.SetScissor((int)region.X, (int)region.Y, region.Width, region.Height);
                commands.DrawIndexed(job.IndexCount, firstIndex: maskIndexOffset + job.FirstIndex);
            }
            commands.EndRendering();
            commands.PrepareForSampling(page.Mask);
            Blur(commands, page, horizontal: true);
            Blur(commands, page, horizontal: false);
        }
    }

    private void Blur(CommandList commands, ShadowAtlas.Page page, bool horizontal)
    {
        var target = horizontal ? page.Horizontal : page.Result;
        BeginTarget(commands, target, LoadOperation.DontCare);
        commands.SetGraphicsPipeline(_blurPipeline);
        commands.SetDescriptorSet(0, horizontal ? page.MaskSet : page.HorizontalSet);
        commands.SetViewport(0, 0, target.Width, target.Height);
        foreach (var job in page.Jobs)
        {
            var region = job.Region;
            var xInset = job.Padding;
            var yInset = horizontal ? 0 : job.Padding;
            commands.SetScissor((int)region.X + xInset, (int)region.Y + yInset,
                region.Width - 2 * (uint)xInset, region.Height - 2 * (uint)yInset);
            commands.SetPushConstants(ShaderStageFlags.Fragment, 0,
                new BlurParameters(horizontal, job.Padding, job.Sigma));
            commands.Draw(3);
        }
        commands.EndRendering();
        commands.PrepareForSampling(target);
    }

    private static void BeginTarget(CommandList commands, TextureView target, LoadOperation load) =>
        commands.BeginRendering(new RenderingDescription
        {
            Width = target.Width,
            Height = target.Height,
            ColorAttachments = [new ColorAttachmentDescription(target, Color.Transparent) { LoadOperation = load }]
        });

    internal void Destroy()
    {
        _blurPipeline.Destroy();
        _maskPipeline.Destroy();
        Atlas.Destroy();
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct BlurParameters(bool horizontal, int radius, float sigma)
    {
        internal const uint SizeInBytes = 16;
        private readonly int _directionX = horizontal ? 1 : 0;
        private readonly int _directionY = horizontal ? 0 : 1;
        private readonly int _radius = radius;
        private readonly float _sigma = sigma;
    }
}
