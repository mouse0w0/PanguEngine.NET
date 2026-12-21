using System.Runtime.InteropServices;
using PanguEngine.Graphics;
using PanguEngine.Graphics.Text;
using PanguEngine.UI.Drawing;
using GraphicsBuffer = PanguEngine.Graphics.Buffer;

namespace PanguEngine.UI.Rendering;

internal sealed class UiRenderer
{
    private readonly GraphicsDevice _device;
    private readonly DrawBuilder _builder = new();
    private readonly FrameResources[] _frameResources;
    private readonly TextureTable _textureTable;
    private readonly ImageRenderResources _images;
    private readonly GlyphRenderResources? _glyphs;
    private readonly GraphicsPipeline _pipeline;
    private readonly ShadowRenderer _shadows;
    private readonly DescriptorSetLayout _drawDataLayout;
    private bool _destroyed;

    internal UiRenderer(
        GraphicsDevice device,
        TextureFormat colorFormat,
        TextureFormat depthStencilFormat,
        uint frameSlotCount,
        TextureTable textureTable,
        ImageRenderResources images,
        GlyphRenderResources? glyphs = null)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentOutOfRangeException.ThrowIfZero(frameSlotCount);

        _device = device;
        _frameResources = new FrameResources[checked((int)frameSlotCount)];
        for (var index = 0; index < _frameResources.Length; index++)
            _frameResources[index] = new FrameResources();

        _textureTable = textureTable;
        _images = images;
        _glyphs = glyphs;
        _drawDataLayout = device.CreateDescriptorSetLayout(new DescriptorSetLayoutDescription(
        [
            new DescriptorSetLayoutBinding(0, DescriptorType.StorageBuffer, ShaderStageFlags.Fragment),
            new DescriptorSetLayoutBinding(1, DescriptorType.StorageBuffer, ShaderStageFlags.Fragment)
        ]));
        Shader? vertex = null;
        Shader? fragment = null;
        try
        {
            vertex = CreateShader(device, ShaderStage.Vertex, "ui.vert");
            fragment = CreateShader(device, ShaderStage.Fragment, "ui.frag");
            var description = new GraphicsPipelineDescription
            {
                Shaders = [vertex, fragment],
                VertexInput = Vertex.VertexInput,
                ColorAttachmentFormats = [colorFormat],
                DescriptorSetLayouts = [textureTable.DescriptorSetLayout, _drawDataLayout],
                PushConstantRanges =
                    [new PushConstantRangeDescription(ShaderStageFlags.Vertex, 0, Projection.SizeInBytes)],
                Rasterizer = new RasterizerDescription { CullMode = CullMode.None },
                ColorAttachmentBlends = [ColorBlendDescription.Alpha],
                DepthStencil = new DepthStencilDescription(false, false, CompareOperation.Always, false, default, default),
                DepthStencilAttachmentFormat = depthStencilFormat
            };
            _pipeline = device.CreateGraphicsPipeline(description);
            _shadows = new ShadowRenderer(device, textureTable, description);
        }
        catch
        {
            _pipeline?.Destroy();
            _drawDataLayout.Destroy();
            throw;
        }
        finally
        {
            fragment?.Destroy();
            vertex?.Destroy();
        }
    }

    internal void PrepareDraw(Frame frame, DrawCommandList commands)
    {
        ObjectDisposedException.ThrowIf(_destroyed, this);
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(commands);
        if (frame.FrameSlot >= (uint)_frameResources.Length)
            throw new ArgumentOutOfRangeException(nameof(frame),
                "Frame slot exceeds the renderer frame resource count.");

        _builder.Build(
            commands,
            frame.Width,
            frame.Height,
            _images,
            _glyphs,
            _shadows.Atlas[frame.FrameSlot]);
        if (_builder.IndexCount == 0)
            return;

        var resources = _frameResources[checked((int)frame.FrameSlot)];
        EnsureCapacity(resources, _builder.VertexCount, _builder.IndexCount);
        EnsureDrawDataCapacity(resources, _builder.DrawData.Length, _builder.ClipData.Length);
        var vertexBuffer = resources.VertexBuffer!;
        var indexBuffer = resources.IndexBuffer!;
        vertexBuffer.Write(_builder.Vertices);
        indexBuffer.Write(_builder.Indices);
        resources.DrawDataBuffer!.Write(_builder.DrawData);
        resources.ClipDataBuffer!.Write(_builder.ClipData);
    }

    internal void DrawShadows(Frame frame)
    {
        ObjectDisposedException.ThrowIf(_destroyed, this);
        _shadows.Draw(frame, _frameResources[frame.FrameSlot], _builder.MaskIndexOffset);
    }

    internal void Draw(Frame frame)
    {
        ObjectDisposedException.ThrowIf(_destroyed, this);
        if (_builder.IndexCount == 0)
            return;

        var commandList = frame.CommandList;
        _frameResources[frame.FrameSlot].Bind(commandList, _pipeline, _textureTable.GetDescriptorSet(frame.FrameSlot),
            frame.Width, frame.Height);
        foreach (var batch in _builder.Batches)
        {
            commandList.SetScissor(
                batch.Scissor.X,
                batch.Scissor.Y,
                batch.Scissor.Width,
                batch.Scissor.Height);
            commandList.DrawIndexed(batch.IndexCount, firstIndex: batch.FirstIndex);
        }
    }

    internal void Destroy()
    {
        if (_destroyed)
            return;
        _destroyed = true;

        foreach (var frame in _frameResources)
        {
            frame.DrawDataDescriptorSet?.Destroy();
            frame.ClipDataBuffer?.Destroy();
            frame.DrawDataBuffer?.Destroy();
            frame.IndexBuffer?.Destroy();
            frame.VertexBuffer?.Destroy();
        }

        _shadows.Destroy();
        _pipeline.Destroy();
        _drawDataLayout.Destroy();
    }

    internal static Shader CreateShader(GraphicsDevice device, ShaderStage stage, string name)
    {
        var source = Engine.ResourceManager.ReadAllText($"pangu/shaders/{name}");
        var bytecode = ShaderCompiler.CompileGlsl(stage, source, name: name);
        return device.CreateShader(new ShaderDescription(stage, bytecode, name));
    }

    private void EnsureCapacity(FrameResources frame, int requiredVertexCount, int requiredIndexCount)
    {
        if (frame.VertexCapacity < requiredVertexCount)
        {
            var capacity = DrawBuilder.GrowCapacity(frame.VertexCapacity, requiredVertexCount);
            var vertexBuffer = _device.CreateBuffer(new BufferDescription(
                checked((ulong)capacity * Vertex.SizeInBytes),
                BufferUsage.Vertex,
                MemoryUsage.CpuToGpu));
            var previous = frame.VertexBuffer;
            frame.VertexBuffer = vertexBuffer;
            frame.VertexCapacity = capacity;
            previous?.Destroy();
        }

        if (frame.IndexCapacity < requiredIndexCount)
        {
            var capacity = DrawBuilder.GrowCapacity(frame.IndexCapacity, requiredIndexCount);
            var indexBuffer = _device.CreateBuffer(new BufferDescription(
                checked((ulong)capacity * sizeof(uint)),
                BufferUsage.Index,
                MemoryUsage.CpuToGpu));
            var previous = frame.IndexBuffer;
            frame.IndexBuffer = indexBuffer;
            frame.IndexCapacity = capacity;
            previous?.Destroy();
        }
    }

    private void EnsureDrawDataCapacity(FrameResources frame, int drawCount, int clipCount)
    {
        var growDrawData = frame.DrawDataCapacity < drawCount;
        var growClipData = frame.ClipDataCapacity < clipCount;
        if (!growDrawData && !growClipData)
            return;

        var previousDrawBuffer = frame.DrawDataBuffer;
        var previousClipBuffer = frame.ClipDataBuffer;
        var previousDescriptorSet = frame.DrawDataDescriptorSet;
        if (growDrawData)
        {
            frame.DrawDataCapacity = DrawBuilder.GrowCapacity(frame.DrawDataCapacity, drawCount);
            frame.DrawDataBuffer = _device.CreateBuffer(new BufferDescription(
                checked((ulong)frame.DrawDataCapacity * GpuDrawData.SizeInBytes),
                BufferUsage.Storage, MemoryUsage.CpuToGpu));
        }

        if (growClipData)
        {
            frame.ClipDataCapacity = DrawBuilder.GrowCapacity(frame.ClipDataCapacity, clipCount);
            frame.ClipDataBuffer = _device.CreateBuffer(new BufferDescription(
                checked((ulong)frame.ClipDataCapacity * GpuClipData.SizeInBytes),
                BufferUsage.Storage, MemoryUsage.CpuToGpu));
        }

        var drawBuffer = frame.DrawDataBuffer!;
        var clipBuffer = frame.ClipDataBuffer!;
        frame.DrawDataDescriptorSet = _device.CreateDescriptorSet(new DescriptorSetDescription(
            _drawDataLayout,
            [
                DescriptorSetBinding.StorageBuffer(0, drawBuffer, 0, drawBuffer.Size),
                DescriptorSetBinding.StorageBuffer(1, clipBuffer, 0, clipBuffer.Size)
            ]));
        previousDescriptorSet?.Destroy();
        if (growClipData)
            previousClipBuffer?.Destroy();
        if (growDrawData)
            previousDrawBuffer?.Destroy();
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct Projection(float clipScaleX, float clipScaleY)
    {
        internal const uint SizeInBytes = 8;
        private readonly float _clipScaleX = clipScaleX;
        private readonly float _clipScaleY = clipScaleY;
    }

    internal sealed class FrameResources
    {
        internal GraphicsBuffer? VertexBuffer { get; set; }
        internal GraphicsBuffer? IndexBuffer { get; set; }
        internal int VertexCapacity { get; set; }
        internal int IndexCapacity { get; set; }
        internal GraphicsBuffer? DrawDataBuffer { get; set; }
        internal GraphicsBuffer? ClipDataBuffer { get; set; }
        internal DescriptorSet? DrawDataDescriptorSet { get; set; }
        internal int DrawDataCapacity { get; set; }
        internal int ClipDataCapacity { get; set; }

        internal void Bind(CommandList commands, GraphicsPipeline pipeline, DescriptorSet textures, uint width, uint height)
        {
            commands.SetGraphicsPipeline(pipeline);
            commands.SetDescriptorSet(0, textures);
            commands.SetDescriptorSet(1, DrawDataDescriptorSet!);
            commands.SetViewport(0, 0, width, height);
            commands.SetVertexBuffer(0, VertexBuffer!);
            commands.SetIndexBuffer(IndexBuffer!, IndexFormat.UInt32);
            commands.SetPushConstants(ShaderStageFlags.Vertex, 0, new Projection(2f / width, 2f / height));
        }
    }
}
