using PanguEngine.Graphics;
using PanguEngine.Resources.Images;
using Silk.NET.Maths;

namespace PanguEngine.Client.Rendering.World;

internal sealed class GtaoRenderer
{
    internal const TextureFormat NormalFormat = TextureFormat.R8G8B8A8Unorm;
    internal const TextureFormat VisibilityFormat = TextureFormat.R8Unorm;
    private const int BlueNoiseSize = 64;

    private readonly GraphicsDevice _device;
    private readonly DescriptorSetLayout _geometryLayout;
    private readonly DescriptorSetLayout _rawVisibilityLayout;
    private readonly Sampler _sampler;
    private readonly Texture _blueNoiseTexture;
    private readonly TextureView _blueNoiseView;
    private readonly GraphicsPipeline _computePipeline;
    private readonly GraphicsPipeline _denoisePipeline;
    private readonly FrameResources[] _frames;

    internal GtaoRenderer(GraphicsDevice device, uint frameSlotCount)
    {
        _device = device;
        var blueNoise = LoadBlueNoise();
        _frames = new FrameResources[checked((int)frameSlotCount)];
        for (var index = 0; index < _frames.Length; index++)
            _frames[index] = new FrameResources();

        _geometryLayout = device.CreateDescriptorSetLayout(new DescriptorSetLayoutDescription(
        [
            new DescriptorSetLayoutBinding(0, DescriptorType.CombinedImageSampler, ShaderStageFlags.Fragment),
            new DescriptorSetLayoutBinding(1, DescriptorType.CombinedImageSampler, ShaderStageFlags.Fragment),
            new DescriptorSetLayoutBinding(2, DescriptorType.CombinedImageSampler, ShaderStageFlags.Fragment)
        ]));
        _rawVisibilityLayout = device.CreateDescriptorSetLayout(new DescriptorSetLayoutDescription(
            [new DescriptorSetLayoutBinding(0, DescriptorType.CombinedImageSampler, ShaderStageFlags.Fragment)]));
        VisibilityLayout = device.CreateDescriptorSetLayout(new DescriptorSetLayoutDescription(
        [
            new DescriptorSetLayoutBinding(0, DescriptorType.CombinedImageSampler, ShaderStageFlags.Fragment),
            new DescriptorSetLayoutBinding(1, DescriptorType.CombinedImageSampler, ShaderStageFlags.Fragment)
        ]));
        _sampler = device.CreateSampler(new SamplerDescription(
            FilterMode.Nearest, FilterMode.Nearest, MipmapMode.Nearest,
            WrapMode.ClampToEdge, WrapMode.ClampToEdge, WrapMode.ClampToEdge, 1, 0, 0, 0));

        var vertex = WorldRenderer.CreateShader(device, ShaderStage.Vertex, "fullscreen.vert");
        try
        {
            _computePipeline = CreatePipeline(vertex, "gtao.frag", [_geometryLayout]);
            _denoisePipeline = CreatePipeline(vertex, "gtao_denoise.frag", [_geometryLayout, _rawVisibilityLayout]);
        }
        finally
        {
            vertex.Destroy();
        }

        _blueNoiseTexture = device.CreateTexture(new TextureDescription
        {
            Dimension = TextureDimension.Type2D,
            Format = TextureFormat.R8G8Unorm,
            Width = BlueNoiseSize,
            Height = BlueNoiseSize,
            Depth = 1,
            MipLevels = 1,
            ArrayLayers = 1,
            Usage = TextureUsage.Sampled | TextureUsage.TransferDestination
        });
        _blueNoiseView = device.CreateTextureView(_blueNoiseTexture,
            new TextureViewDescription(TextureViewDimension.Type2D, 0, 1, 0, 1));
        BlueNoiseUpload = device.UploadTexture(_blueNoiseTexture, blueNoise);

        GraphicsPipeline CreatePipeline(Shader vertexShader, string name, DescriptorSetLayout[] layouts)
        {
            var fragment = WorldRenderer.CreateShader(device, ShaderStage.Fragment, name, "gtao_common.glsl");
            try
            {
                return device.CreateGraphicsPipeline(new GraphicsPipelineDescription
                {
                    Shaders = [vertexShader, fragment],
                    VertexInput = VertexInputDescription.Empty,
                    ColorAttachmentFormats = [VisibilityFormat],
                    DescriptorSetLayouts = layouts,
                    PushConstantRanges = [new PushConstantRangeDescription(ShaderStageFlags.Fragment, 0, 16)],
                    Rasterizer = new RasterizerDescription { CullMode = CullMode.None }
                });
            }
            finally
            {
                fragment.Destroy();
            }
        }
    }

    internal DescriptorSetLayout VisibilityLayout { get; }

    internal UploadHandle BlueNoiseUpload { get; }

    private static byte[] LoadBlueNoise()
    {
        using var stream = Engine.ResourceManager.Open("pangu/textures/blue_noise_rg.png");
        var image = ImageDecoder.Decode(stream);
        if (image.Width != BlueNoiseSize || image.Height != BlueNoiseSize)
            throw new InvalidDataException($"GTAO blue noise must be {BlueNoiseSize}x{BlueNoiseSize} pixels.");

        var rgba = image.Pixels.Span;
        var rg = new byte[BlueNoiseSize * BlueNoiseSize * 2];
        for (var i = 0; i < BlueNoiseSize * BlueNoiseSize; i++)
        {
            rg[2 * i] = rgba[4 * i];
            rg[2 * i + 1] = rgba[4 * i + 1];
        }
        return rg;
    }

    internal void Compute(RenderGraphContext context, TextureView depth, TextureView normals, Vector4D<float> projection)
    {
        var frame = _frames[context.Frame.FrameSlot];
        if (!ReferenceEquals(frame.Depth, depth) || !ReferenceEquals(frame.Normals, normals))
        {
            frame.Geometry?.Destroy();
            frame.Geometry = _device.CreateDescriptorSet(new DescriptorSetDescription(_geometryLayout,
            [
                DescriptorSetBinding.CombinedImageSampler(0, depth, _sampler),
                DescriptorSetBinding.CombinedImageSampler(1, normals, _sampler),
                DescriptorSetBinding.CombinedImageSampler(2, _blueNoiseView, _sampler)
            ]));
            frame.Depth = depth;
            frame.Normals = normals;
        }
        Draw(context, _computePipeline, projection, frame.Geometry!);
    }

    internal void Denoise(RenderGraphContext context, TextureView raw, Vector4D<float> projection)
    {
        var frame = _frames[context.Frame.FrameSlot];
        if (!ReferenceEquals(frame.Raw, raw))
        {
            frame.RawSet?.Destroy();
            frame.RawSet = _device.CreateDescriptorSet(new DescriptorSetDescription(_rawVisibilityLayout,
                [DescriptorSetBinding.CombinedImageSampler(0, raw, _sampler)]));
            frame.Raw = raw;
        }
        Draw(context, _denoisePipeline, projection, frame.Geometry!, frame.RawSet);
    }

    internal DescriptorSet GetVisibilitySet(uint frameSlot, TextureView filtered)
    {
        var frame = _frames[frameSlot];
        if (ReferenceEquals(frame.Filtered, filtered))
            return frame.FilteredSet!;

        frame.FilteredSet?.Destroy();
        frame.FilteredSet = _device.CreateDescriptorSet(new DescriptorSetDescription(VisibilityLayout,
        [
            DescriptorSetBinding.CombinedImageSampler(0, filtered, _sampler),
            DescriptorSetBinding.CombinedImageSampler(1, _blueNoiseView, _sampler)
        ]));
        frame.Filtered = filtered;
        return frame.FilteredSet;
    }

    private static void Draw(RenderGraphContext context, GraphicsPipeline pipeline, Vector4D<float> projection,
        DescriptorSet geometry, DescriptorSet? raw = null)
    {
        var commands = context.CommandList;
        commands.SetViewport(0, 0, context.Width, context.Height);
        commands.SetScissor(0, 0, context.Width, context.Height);
        commands.SetGraphicsPipeline(pipeline);
        commands.SetDescriptorSet(0, geometry);
        if (raw is not null)
            commands.SetDescriptorSet(1, raw);
        commands.SetPushConstants(ShaderStageFlags.Fragment, 0, projection);
        commands.Draw(3);
    }

    internal void Destroy()
    {
        foreach (var frame in _frames)
        {
            frame.FilteredSet?.Destroy();
            frame.RawSet?.Destroy();
            frame.Geometry?.Destroy();
        }
        _blueNoiseView.Destroy();
        _blueNoiseTexture.Destroy();
        _denoisePipeline.Destroy();
        _computePipeline.Destroy();
        _sampler.Destroy();
        VisibilityLayout.Destroy();
        _rawVisibilityLayout.Destroy();
        _geometryLayout.Destroy();
    }

    private sealed class FrameResources
    {
        internal TextureView? Depth { get; set; }
        internal TextureView? Normals { get; set; }
        internal DescriptorSet? Geometry { get; set; }
        internal TextureView? Raw { get; set; }
        internal DescriptorSet? RawSet { get; set; }
        internal TextureView? Filtered { get; set; }
        internal DescriptorSet? FilteredSet { get; set; }
    }
}
