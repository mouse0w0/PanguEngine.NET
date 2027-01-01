using PanguEngine.Graphics;
using GraphicsBuffer = PanguEngine.Graphics.Buffer;

namespace PanguEngine.Tests.Graphics;

internal sealed class RenderGraphTestFrame(
    uint frameSlot,
    TextureView output,
    RenderGraphTestCommands commands,
    ulong frameNumber = 0) : Frame
{
    public override ulong FrameNumber => frameNumber;
    public override uint FrameSlot => frameSlot;
    public override CommandList CommandList => commands;
    public override uint Width => output.Width;
    public override uint Height => output.Height;
    public override TextureView ColorOutput => output;
}

internal sealed class RenderGraphTestCommands : CommandList
{
    internal List<string> Events { get; } = [];
    internal List<TextureView> SampledTextures { get; } = [];
    internal List<HashSet<TextureView>> PassInputs { get; } = [];
    internal List<RenderingDescription> Renderings { get; } = [];
    internal List<TextureView> PresentedTextures { get; } = [];
    internal List<(int X, int Y, uint Width, uint Height)> ColorClearRectangles { get; } = [];
    internal List<(int X, int Y, uint Width, uint Height)> DepthClearRectangles { get; } = [];
    internal List<(float X, float Y, float Width, float Height)> Viewports { get; } = [];
    internal List<(int X, int Y, uint Width, uint Height)> Scissors { get; } = [];

    private int _firstInput;

    public override void BeginRecording() => Events.Add("record");

    public override void BeginRendering(in RenderingDescription description)
    {
        Events.Add("begin");
        PassInputs.Add([.. SampledTextures.Skip(_firstInput)]);
        _firstInput = SampledTextures.Count;
        Renderings.Add(description);
    }

    public override void ClearColorAttachment(uint attachmentIndex, ColorClearValue color,
        int x, int y, uint width, uint height)
    {
        Events.Add("clear-color");
        ColorClearRectangles.Add((x, y, width, height));
    }

    public override void ClearDepthStencilAttachment(float depth, uint stencil,
        int x, int y, uint width, uint height)
    {
        Events.Add("clear-depth-stencil");
        DepthClearRectangles.Add((x, y, width, height));
    }

    public override void EndRendering() => Events.Add("end");

    public override void PrepareForSampling(TextureView textureView)
    {
        Events.Add("sample");
        SampledTextures.Add(textureView);
    }

    public override void PrepareForPresent(TextureView colorOutput)
    {
        Events.Add("present");
        PresentedTextures.Add(colorOutput);
    }

    public override void EndRecording() => Events.Add("finish");

    public override void SetViewport(float x, float y, float width, float height)
    {
        Viewports.Add((x, y, width, height));
    }

    public override void SetScissor(int x, int y, uint width, uint height)
    {
        Scissors.Add((x, y, width, height));
    }

    public override void SetGraphicsPipeline(GraphicsPipeline pipeline)
    {
    }

    public override void SetVertexBuffer(uint slot, GraphicsBuffer buffer, ulong offset = 0)
    {
    }

    public override void SetIndexBuffer(GraphicsBuffer buffer, IndexFormat format, ulong offset = 0)
    {
    }

    public override void SetDescriptorSet(uint slot, DescriptorSet descriptorSet)
    {
    }

    public override void SetPushConstants<T>(ShaderStageFlags stages, uint offset, in T value)
    {
    }

    public override void Draw(uint vertexCount, uint instanceCount = 1, uint firstVertex = 0, uint firstInstance = 0)
    {
    }

    public override void DrawIndexed(uint indexCount, uint instanceCount = 1, uint firstIndex = 0,
        int vertexOffset = 0, uint firstInstance = 0)
    {
    }

    public override void DrawIndexedIndirect(GraphicsBuffer indirectBuffer, uint drawCount, ulong offset = 0,
        uint stride = IndexedIndirectDrawArguments.SizeInBytes)
    {
    }
}
