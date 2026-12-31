using PanguEngine.Graphics;
using PanguEngine.Graphics.Vulkan;
using PanguEngine.Windowing;
using Graph = PanguEngine.Graphics.RenderGraph;

namespace PanguEngine.Client.Tests.RenderGraph;

internal static class Program
{
    private static void Main() => ClientTestApp.Run(new RenderGraphScene(),
        VulkanValidationChecks.Core | VulkanValidationChecks.Synchronization);
}

internal sealed class RenderGraphScene : IClientTestScene
{
    private Presenter _presenter = null!;
    private Graph _graph = null!;
    private RenderGraphTexture _window = null!;
    private RenderGraphTexture _depth = null!;
    private RenderGraphTexture _color = null!;
    private RenderGraphTexture _objectIds = null!;
    private Sampler _sampler = null!;
    private Sampler _integerSampler = null!;
    private DescriptorSetLayout _depthLayout = null!;
    private DescriptorSetLayout _colorLayout = null!;
    private Shader _vertex = null!;
    private Shader _depthFragment = null!;
    private Shader _offscreenFragment = null!;
    private Shader _compositeFragment = null!;
    private GraphicsPipeline _depthPipeline = null!;
    private GraphicsPipeline _offscreenPipeline = null!;
    private GraphicsPipeline _compositePipeline = null!;
    private FrameBindings[] _bindings = [];

    public string Name => "RenderGraph";

    public void Initialize(PlatformWindow window)
    {
        _presenter = window.Presenter;
        var device = ClientTestApp.Current.Device;
        var nearest = new SamplerDescription(
            FilterMode.Nearest, FilterMode.Nearest, MipmapMode.Nearest,
            WrapMode.ClampToEdge, WrapMode.ClampToEdge, WrapMode.ClampToEdge, 1, 0, 0, 0);
        _sampler = device.CreateSampler(nearest);
        _integerSampler = device.CreateSampler(nearest with { ValueType = SamplerValueType.Integer });
        _depthLayout = device.CreateDescriptorSetLayout(new DescriptorSetLayoutDescription(
            [new DescriptorSetLayoutBinding(0, DescriptorType.CombinedImageSampler, ShaderStageFlags.Fragment)]));
        _colorLayout = device.CreateDescriptorSetLayout(new DescriptorSetLayoutDescription(
        [
            new DescriptorSetLayoutBinding(0, DescriptorType.CombinedImageSampler, ShaderStageFlags.Fragment),
            new DescriptorSetLayoutBinding(1, DescriptorType.CombinedImageSampler, ShaderStageFlags.Fragment)
        ]));
        _vertex = LoadShader("graph.vert", ShaderStage.Vertex);
        _depthFragment = LoadShader("depth.frag", ShaderStage.Fragment);
        _offscreenFragment = LoadShader("offscreen.frag", ShaderStage.Fragment);
        _compositeFragment = LoadShader("composite.frag", ShaderStage.Fragment);
        _depthPipeline = device.CreateGraphicsPipeline(new GraphicsPipelineDescription
        {
            Shaders = [_vertex, _depthFragment],
            VertexInput = VertexInputDescription.Empty,
            ColorAttachmentFormats = [],
            DescriptorSetLayouts = [],
            DepthStencilAttachmentFormat = TextureFormat.Depth32Float,
            DepthStencil = new DepthStencilDescription(true, true, CompareOperation.Always, false, default, default),
            Rasterizer = new RasterizerDescription { CullMode = CullMode.None }
        });
        _offscreenPipeline = device.CreateGraphicsPipeline(new GraphicsPipelineDescription
        {
            Shaders = [_vertex, _offscreenFragment],
            VertexInput = VertexInputDescription.Empty,
            ColorAttachmentFormats = [TextureFormat.R8G8B8A8Unorm, TextureFormat.R32UInt],
            DescriptorSetLayouts = [_depthLayout],
            Rasterizer = new RasterizerDescription { CullMode = CullMode.None },
            ColorAttachmentBlends = [ColorBlendDescription.Alpha, default]
        });
        _compositePipeline = device.CreateGraphicsPipeline(new GraphicsPipelineDescription
        {
            Shaders = [_vertex, _compositeFragment],
            VertexInput = VertexInputDescription.Empty,
            ColorAttachmentFormats = [_presenter.ColorFormat],
            DescriptorSetLayouts = [_colorLayout],
            Rasterizer = new RasterizerDescription { CullMode = CullMode.None }
        });
        _bindings = new FrameBindings[checked((int)_presenter.MaxFramesInFlight)];
        for (var index = 0; index < _bindings.Length; index++)
            _bindings[index] = new FrameBindings();

        _graph = new Graph(device, _presenter.MaxFramesInFlight);
        _window = _graph.ImportTexture(_presenter.ColorFormat);
        _depth = _graph.CreateTexture(new RenderGraphTextureDescription
        {
            Format = TextureFormat.Depth32Float,
            Usage = TextureUsage.DepthStencilAttachment | TextureUsage.Sampled,
            Size = new RenderGraphTextureSize(256, 256)
        });
        _color = _graph.CreateTexture(new RenderGraphTextureDescription
        {
            Format = TextureFormat.R8G8B8A8Unorm,
            Usage = TextureUsage.ColorAttachment | TextureUsage.Sampled
        });
        _objectIds = _graph.CreateTexture(new RenderGraphTextureDescription
        {
            Format = TextureFormat.R32UInt,
            Usage = TextureUsage.ColorAttachment | TextureUsage.Sampled
        });
        _graph.AddPass(new RenderGraphPassDescription
        {
            Name = "Fixed depth",
            DepthStencilAttachment = new RenderGraphDepthStencilAttachment(_depth) { DepthClearValue = 0.35f }
        }, DrawDepth);
        _graph.AddPass(new RenderGraphPassDescription
        {
            Name = "Offscreen color and object IDs",
            SampledTextures = [_depth],
            ColorAttachments =
            [
                new RenderGraphColorAttachment(_color),
                new RenderGraphColorAttachment(_objectIds) { ClearColor = ColorClearValue.FromUInt(uint.MaxValue) }
            ]
        }, DrawOffscreen);
        _graph.AddPass(new RenderGraphPassDescription
        {
            Name = "Composite",
            SampledTextures = [_color, _objectIds],
            ColorAttachments = [new RenderGraphColorAttachment(_window)]
        }, DrawComposite);
        _graph.AddPass(new RenderGraphPassDescription
        {
            Name = "Load and overlay",
            SampledTextures = [_color, _objectIds],
            ColorAttachments =
                [new RenderGraphColorAttachment(_window) { LoadOperation = LoadOperation.Load }]
        }, DrawOverlay);
        _graph.SetFinalUsage(_window, RenderGraphOutputUsage.Present);
        _graph.Compile();
        window.Render += (_, _) => DrawFrame();
    }

    private void DrawFrame()
    {
        if (!_presenter.TryBeginFrame(out var frame))
            return;
        try
        {
            var commands = frame.CommandList;
            commands.BeginRecording();
            if (frame.Width == 0 || frame.Height == 0)
                commands.PrepareForPresent(frame.ColorOutput);
            else
            {
                _graph.BindTexture(_window, frame.ColorOutput);
                _graph.Execute(frame);
            }

            commands.EndRecording();
        }
        finally
        {
            _presenter.EndFrame(frame);
        }
    }

    private void DrawDepth(RenderGraphContext context)
    {
        var commands = context.CommandList;
        commands.SetGraphicsPipeline(_depthPipeline);
        commands.SetViewport(context.Width / 4f, context.Height / 4f, context.Width / 2f, context.Height / 2f);
        commands.SetScissor(0, 0, context.Width, context.Height);
        commands.Draw(3);
    }

    private void DrawOffscreen(RenderGraphContext context)
    {
        var state = _bindings[context.Frame.FrameSlot];
        var depth = context.GetTexture(_depth);
        DescriptorSetBinding[] bindings = [DescriptorSetBinding.CombinedImageSampler(0, depth, _sampler)];
        if (state.Offscreen is null)
            state.Offscreen =
                ClientTestApp.Current.Device.CreateDescriptorSet(new DescriptorSetDescription(_depthLayout, bindings));
        else
            state.Offscreen.Update(bindings);
        var commands = context.CommandList;
        commands.SetGraphicsPipeline(_offscreenPipeline);
        commands.SetDescriptorSet(0, state.Offscreen!);
        commands.SetViewport(0, 0, context.Width, context.Height);
        var strip = context.Width / 16;
        commands.SetScissor((int)strip, 0, context.Width - strip, context.Height);
        commands.Draw(3);
        if (strip != 0)
            commands.ClearColorAttachment(1, ColorClearValue.FromUInt(uint.MaxValue - 1),
                (int)(context.Width - strip), 0, strip, context.Height);
    }

    private void DrawComposite(RenderGraphContext context)
    {
        var state = _bindings[context.Frame.FrameSlot];
        DescriptorSetBinding[] bindings =
        [
            DescriptorSetBinding.CombinedImageSampler(0, context.GetTexture(_color), _sampler),
            DescriptorSetBinding.CombinedImageSampler(1, context.GetTexture(_objectIds), _integerSampler)
        ];
        if (state.Composite is null)
            state.Composite =
                ClientTestApp.Current.Device.CreateDescriptorSet(new DescriptorSetDescription(_colorLayout, bindings));
        else
            state.Composite.Update(bindings);
        BindComposite(context);
        context.CommandList.SetViewport(0, 0, context.Width, context.Height);
        context.CommandList.SetScissor(0, 0, context.Width, context.Height);
        context.CommandList.Draw(3);
    }

    private void DrawOverlay(RenderGraphContext context)
    {
        BindComposite(context);
        var width = Math.Max(1u, context.Width / 3);
        var height = Math.Max(1u, context.Height / 3);
        context.CommandList.SetViewport(0, 0, width, height);
        context.CommandList.SetScissor(0, 0, width, height);
        context.CommandList.Draw(3);
    }

    private void BindComposite(RenderGraphContext context)
    {
        var state = _bindings[context.Frame.FrameSlot];
        context.CommandList.SetGraphicsPipeline(_compositePipeline);
        context.CommandList.SetDescriptorSet(0, state.Composite!);
    }

    private static Shader LoadShader(string name, ShaderStage stage)
    {
        var source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "shaders", name));
        var bytecode = ShaderCompiler.CompileGlsl(stage, source, name: name);
        return ClientTestApp.Current.Device.CreateShader(new ShaderDescription(stage, bytecode, name));
    }

    public void Destroy()
    {
        foreach (var state in _bindings)
        {
            state.Composite?.Destroy();
            state.Offscreen?.Destroy();
        }

        _graph.Destroy();
        _compositePipeline.Destroy();
        _offscreenPipeline.Destroy();
        _depthPipeline.Destroy();
        _colorLayout.Destroy();
        _depthLayout.Destroy();
        _integerSampler.Destroy();
        _sampler.Destroy();
        _compositeFragment.Destroy();
        _offscreenFragment.Destroy();
        _depthFragment.Destroy();
        _vertex.Destroy();
    }

    private sealed class FrameBindings
    {
        internal DescriptorSet? Offscreen;
        internal DescriptorSet? Composite;
    }
}