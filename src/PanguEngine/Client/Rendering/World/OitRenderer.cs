using PanguEngine.Graphics;

namespace PanguEngine.Client.Rendering.World;

internal sealed class OitRenderer
{
    internal const TextureFormat AccumulationFormat = TextureFormat.R16G16B16A16Float;
    internal const TextureFormat RevealageFormat = TextureFormat.R16Float;

    private readonly GraphicsDevice _device;
    private readonly Shader _collectionShader;
    private readonly Shader _resolveVertexShader;
    private readonly Shader _resolveFragmentShader;
    private readonly DescriptorSetLayout _sampledLayout;
    private readonly Sampler _sampler;
    private readonly GraphicsPipeline _resolvePipeline;
    private readonly FrameResources[] _frames;

    internal OitRenderer(
        GraphicsDevice device,
        TextureFormat colorFormat,
        TextureFormat depthStencilFormat,
        Shader vertexShader,
        DescriptorSetLayout cameraLayout,
        DescriptorSetLayout atlasLayout,
        DescriptorSetLayout chunkLayout,
        uint frameSlotCount)
    {
        _device = device;
        _collectionShader = CreateShader("world_translucent.frag", ShaderStage.Fragment);
        _resolveVertexShader = CreateShader("oit_resolve.vert", ShaderStage.Vertex);
        _resolveFragmentShader = CreateShader("oit_resolve.frag", ShaderStage.Fragment);
        CollectionPipeline = device.CreateGraphicsPipeline(new GraphicsPipelineDescription
        {
            Shaders = [vertexShader, _collectionShader],
            VertexInput = ChunkVertex.VertexInput,
            ColorAttachmentFormats = [AccumulationFormat, RevealageFormat],
            ColorAttachmentBlends =
            [
                new ColorBlendDescription
                {
                    Enabled = true,
                    SourceColorFactor = ColorBlendFactor.One,
                    DestinationColorFactor = ColorBlendFactor.One,
                    SourceAlphaFactor = ColorBlendFactor.One,
                    DestinationAlphaFactor = ColorBlendFactor.One
                },
                new ColorBlendDescription
                {
                    Enabled = true,
                    SourceColorFactor = ColorBlendFactor.Zero,
                    DestinationColorFactor = ColorBlendFactor.OneMinusSourceColor,
                    SourceAlphaFactor = ColorBlendFactor.Zero,
                    DestinationAlphaFactor = ColorBlendFactor.OneMinusSourceAlpha
                }
            ],
            DescriptorSetLayouts = [cameraLayout, atlasLayout, chunkLayout],
            Rasterizer = new RasterizerDescription
            {
                CullMode = CullMode.Back,
                FrontFace = FrontFace.CounterClockwise
            },
            DepthStencil = new DepthStencilDescription(true, false, CompareOperation.LessOrEqual,
                false, default, default),
            DepthStencilAttachmentFormat = depthStencilFormat
        });
        _sampledLayout = device.CreateDescriptorSetLayout(new DescriptorSetLayoutDescription(
        [
            new DescriptorSetLayoutBinding(0, DescriptorType.CombinedImageSampler, ShaderStageFlags.Fragment),
            new DescriptorSetLayoutBinding(1, DescriptorType.CombinedImageSampler, ShaderStageFlags.Fragment)
        ]));
        _sampler = device.CreateSampler(new SamplerDescription(
            FilterMode.Nearest, FilterMode.Nearest, MipmapMode.Nearest,
            WrapMode.ClampToEdge, WrapMode.ClampToEdge, WrapMode.ClampToEdge,
            1, 0, 0, 0));
        _resolvePipeline = device.CreateGraphicsPipeline(new GraphicsPipelineDescription
        {
            Shaders = [_resolveVertexShader, _resolveFragmentShader],
            VertexInput = VertexInputDescription.Empty,
            ColorAttachmentFormats = [colorFormat],
            DescriptorSetLayouts = [_sampledLayout],
            Rasterizer = new RasterizerDescription { CullMode = CullMode.None },
            ColorAttachmentBlends = [ColorBlendDescription.Alpha]
        });
        _frames = new FrameResources[checked((int)frameSlotCount)];
        for (var index = 0; index < _frames.Length; index++)
            _frames[index] = new FrameResources();
    }

    internal GraphicsPipeline CollectionPipeline { get; }

    internal void PrepareResolve(uint frameSlot, TextureView accumulation, TextureView revealage)
    {
        var resources = _frames[frameSlot];
        if (ReferenceEquals(resources.Accumulation, accumulation) && ReferenceEquals(resources.Revealage, revealage))
            return;

        resources.DescriptorSet?.Destroy();
        resources.DescriptorSet = _device.CreateDescriptorSet(new DescriptorSetDescription(_sampledLayout,
        [
            DescriptorSetBinding.CombinedImageSampler(0, accumulation, _sampler),
            DescriptorSetBinding.CombinedImageSampler(1, revealage, _sampler)
        ]));
        resources.Accumulation = accumulation;
        resources.Revealage = revealage;
    }

    internal void Resolve(RenderGraphContext context)
    {
        var commands = context.CommandList;
        commands.SetViewport(0, 0, context.Width, context.Height);
        commands.SetScissor(0, 0, context.Width, context.Height);
        commands.SetGraphicsPipeline(_resolvePipeline);
        commands.SetDescriptorSet(0, _frames[context.Frame.FrameSlot].DescriptorSet!);
        commands.Draw(3);
    }

    internal void Destroy()
    {
        foreach (var resources in _frames)
            resources.DescriptorSet?.Destroy();
        _resolvePipeline.Destroy();
        CollectionPipeline.Destroy();
        _sampler.Destroy();
        _sampledLayout.Destroy();
        _resolveFragmentShader.Destroy();
        _resolveVertexShader.Destroy();
        _collectionShader.Destroy();
    }

    private Shader CreateShader(string name, ShaderStage stage)
    {
        var source = Engine.ResourceManager.ReadAllText($"pangu/shaders/{name}");
        var bytecode = ShaderCompiler.CompileGlsl(stage, source, name: name);
        return _device.CreateShader(new ShaderDescription(stage, bytecode, name));
    }

    private sealed class FrameResources
    {
        internal TextureView? Accumulation { get; set; }
        internal TextureView? Revealage { get; set; }
        internal DescriptorSet? DescriptorSet { get; set; }
    }
}