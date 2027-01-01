using System.Runtime.CompilerServices;
using PanguEngine.Client.Game;
using PanguEngine.Graphics;
using Silk.NET.Maths;
using GraphicsBuffer = PanguEngine.Graphics.Buffer;

namespace PanguEngine.Client.Rendering.World;

internal sealed class ShadowRenderer
{
    private static readonly ulong UniformSize = (ulong)(Unsafe.SizeOf<ShadowCascade>() * ShadowCascade.Count);

    private readonly GraphicsDevice _device;
    private readonly GraphicsPipeline _pipeline;
    private readonly GraphicsBuffer _uniformBuffer;
    private readonly ulong _uniformStride;
    private readonly Sampler _sampler;
    private readonly FrameResources[] _frames;
    private readonly Vector2D<double>[] _cascadeOffsets = new Vector2D<double>[ShadowCascade.Count];
    private Vector3D<double>? _previousCameraPosition;

    internal ShadowRenderer(GraphicsDevice device, DescriptorSetLayout chunkLayout, uint frameSlotCount)
    {
        _device = device;
        _frames = new FrameResources[checked((int)frameSlotCount)];
        for (var index = 0; index < _frames.Length; index++)
            _frames[index] = new FrameResources();
        _uniformStride = device.GetAlignedUniformSize(UniformSize);

        var source = Engine.ResourceManager.ReadAllText("pangu/shaders/world_shadow.vert");
        var vertexShader = device.CreateShader(new ShaderDescription(ShaderStage.Vertex,
            ShaderCompiler.CompileGlsl(ShaderStage.Vertex, source, name: "world_shadow.vert"), "world_shadow.vert"));
        try
        {
            _pipeline = device.CreateGraphicsPipeline(new GraphicsPipelineDescription
            {
                Shaders = [vertexShader],
                VertexInput = new VertexInputDescription(WorldVertex.VertexInput.Buffers,
                    [WorldVertex.VertexInput.Attributes[0]]),
                ColorAttachmentFormats = [],
                DescriptorSetLayouts = [chunkLayout],
                PushConstantRanges = [new PushConstantRangeDescription(ShaderStageFlags.Vertex, 0, 64)],
                Rasterizer = new RasterizerDescription
                {
                    CullMode = CullMode.Back,
                    FrontFace = FrontFace.CounterClockwise
                },
                DepthStencil = new DepthStencilDescription(true, true, CompareOperation.LessOrEqual,
                    false, default, default),
                DepthStencilAttachmentFormat = TextureFormat.Depth32Float
            });

            SamplingLayout = device.CreateDescriptorSetLayout(new DescriptorSetLayoutDescription(
            [
                new DescriptorSetLayoutBinding(0, DescriptorType.UniformBuffer, ShaderStageFlags.Fragment),
                new DescriptorSetLayoutBinding(1, DescriptorType.SampledImage, ShaderStageFlags.Fragment,
                    ShadowCascade.Count),
                new DescriptorSetLayoutBinding(2, DescriptorType.Sampler, ShaderStageFlags.Fragment)
            ]));
            _uniformBuffer = device.CreateBuffer(new BufferDescription(checked(_uniformStride * frameSlotCount),
                BufferUsage.Uniform, MemoryUsage.CpuToGpu));
            _sampler = device.CreateSampler(new SamplerDescription(
                FilterMode.Nearest, FilterMode.Nearest, MipmapMode.Nearest,
                WrapMode.ClampToEdge, WrapMode.ClampToEdge, WrapMode.ClampToEdge, 1, 0, 0, 0));
        }
        catch
        {
            _uniformBuffer?.Destroy();
            SamplingLayout?.Destroy();
            _pipeline?.Destroy();
            throw;
        }
        finally
        {
            vertexShader.Destroy();
        }
    }

    internal DescriptorSetLayout SamplingLayout { get; }

    internal void ResetHistory()
    {
        _previousCameraPosition = null;
        Array.Clear(_cascadeOffsets);
    }

    internal ReadOnlySpan<ShadowCascade> Prepare(uint frameSlot, Camera camera, Vector3D<double> lightDirection,
        double casterMax)
    {
        var cascades = _frames[frameSlot].Cascades;
        ShadowCascade.Calculate(camera, lightDirection, casterMax,
            ref _previousCameraPosition, _cascadeOffsets, cascades);
        _uniformBuffer.Write<ShadowCascade>(cascades, checked(frameSlot * _uniformStride));
        return cascades;
    }

    internal void BindDepth(CommandList commands, uint frameSlot, int cascade, DescriptorSet chunkData)
    {
        commands.SetGraphicsPipeline(_pipeline);
        commands.SetDescriptorSet(0, chunkData);
        commands.SetPushConstants(ShaderStageFlags.Vertex, 0, _frames[frameSlot].Cascades[cascade].ViewProjection);
    }

    internal void PrepareSampling(RenderGraphContext context, RenderGraphTexture[] maps)
    {
        var slot = context.Frame.FrameSlot;
        var frame = _frames[slot];
        TextureView[]? views = null;
        for (var index = 0; index < maps.Length; index++)
        {
            var view = context.GetTexture(maps[index]);
            if (ReferenceEquals(frame.Views[index], view))
                continue;
            views ??= [.. frame.Views];
            views[index] = view;
        }

        if (views is null)
            return;

        var bindings = new DescriptorSetBinding[ShadowCascade.Count + 2];
        bindings[0] =
            DescriptorSetBinding.UniformBuffer(0, _uniformBuffer, checked(slot * _uniformStride), UniformSize);
        for (var index = 0; index < views.Length; index++)
            bindings[index + 1] = DescriptorSetBinding.SampledImage(1, (uint)index, views[index]);
        bindings[^1] = DescriptorSetBinding.SamplerDescriptor(2, _sampler);
        var samplingSet = _device.CreateDescriptorSet(new DescriptorSetDescription(SamplingLayout, bindings));
        frame.SamplingSet?.Destroy();
        frame.SamplingSet = samplingSet;
        frame.Views = views;
    }

    internal DescriptorSet GetSamplingSet(uint frameSlot) => _frames[frameSlot].SamplingSet!;

    internal void Destroy()
    {
        foreach (var frame in _frames)
            frame.SamplingSet?.Destroy();
        _sampler.Destroy();
        _uniformBuffer.Destroy();
        SamplingLayout.Destroy();
        _pipeline.Destroy();
    }

    private sealed class FrameResources
    {
        internal ShadowCascade[] Cascades { get; } = new ShadowCascade[ShadowCascade.Count];
        internal TextureView[] Views { get; set; } = new TextureView[ShadowCascade.Count];
        internal DescriptorSet? SamplingSet { get; set; }
    }
}