namespace PanguEngine.Graphics;

/// <summary>
/// Represents a backend-independent graphics command recording object.
/// </summary>
public abstract class CommandList
{
    /// <summary>
    /// Begins command recording.
    /// </summary>
    public abstract void BeginRecording();

    /// <summary>
    /// Begins rendering for the described attachments.
    /// </summary>
    /// <remarks>A graphics pipeline must be bound within each rendering operation before drawing.</remarks>
    /// <param name="description">The rendering description.</param>
    public abstract void BeginRendering(in RenderingDescription description);

    /// <summary>Clears a rectangle of a color attachment within the active rendering operation.</summary>
    /// <param name="attachmentIndex">The color attachment index.</param>
    /// <param name="color">The clear value matching the attachment's numeric type and integer channel ranges.</param>
    /// <param name="x">The rectangle x coordinate.</param>
    /// <param name="y">The rectangle y coordinate.</param>
    /// <param name="width">The rectangle width.</param>
    /// <param name="height">The rectangle height.</param>
    public abstract void ClearColorAttachment(uint attachmentIndex, ColorClearValue color,
        int x, int y, uint width, uint height);

    /// <summary>Clears a rectangle of the writable depth/stencil attachment within the active rendering operation.</summary>
    /// <param name="depth">The depth clear value between zero and one, inclusive.</param>
    /// <param name="stencil">The stencil clear value.</param>
    /// <param name="x">The rectangle x coordinate.</param>
    /// <param name="y">The rectangle y coordinate.</param>
    /// <param name="width">The rectangle width.</param>
    /// <param name="height">The rectangle height.</param>
    public abstract void ClearDepthStencilAttachment(float depth, uint stencil,
        int x, int y, uint width, uint height);

    /// <summary>
    /// Sets the active viewport.
    /// </summary>
    /// <param name="x">The viewport x coordinate.</param>
    /// <param name="y">The viewport y coordinate.</param>
    /// <param name="width">The viewport width.</param>
    /// <param name="height">The viewport height.</param>
    public abstract void SetViewport(float x, float y, float width, float height);

    /// <summary>
    /// Sets the active scissor rectangle.
    /// </summary>
    /// <param name="x">The scissor x coordinate.</param>
    /// <param name="y">The scissor y coordinate.</param>
    /// <param name="width">The scissor width.</param>
    /// <param name="height">The scissor height.</param>
    public abstract void SetScissor(int x, int y, uint width, uint height);

    /// <summary>
    /// Sets and validates the graphics pipeline within the active rendering operation.
    /// </summary>
    /// <param name="pipeline">The graphics pipeline.</param>
    public abstract void SetGraphicsPipeline(GraphicsPipeline pipeline);

    /// <summary>
    /// Binds a vertex buffer to the given input slot.
    /// </summary>
    /// <param name="slot">The vertex input slot.</param>
    /// <param name="buffer">The vertex buffer.</param>
    /// <param name="offset">The byte offset within the vertex buffer.</param>
    public abstract void SetVertexBuffer(uint slot, Buffer buffer, ulong offset = 0);

    /// <summary>
    /// Binds an index buffer for indexed drawing.
    /// </summary>
    /// <param name="buffer">The index buffer.</param>
    /// <param name="format">The index element format.</param>
    /// <param name="offset">The byte offset within the index buffer.</param>
    public abstract void SetIndexBuffer(Buffer buffer, IndexFormat format, ulong offset = 0);

    /// <summary>
    /// Binds a shader-visible descriptor set to the given slot.
    /// </summary>
    /// <param name="slot">The descriptor set slot.</param>
    /// <param name="descriptorSet">The descriptor set.</param>
    public abstract void SetDescriptorSet(uint slot, DescriptorSet descriptorSet);

    /// <summary>
    /// Sets push constant data for the bound graphics pipeline.
    /// </summary>
    /// <typeparam name="T">The unmanaged push constant payload type.</typeparam>
    /// <param name="stages">The shader stages that consume the data.</param>
    /// <param name="offset">The byte offset within the push constant block.</param>
    /// <param name="value">The push constant data.</param>
    public abstract void SetPushConstants<T>(ShaderStageFlags stages, uint offset, in T value)
        where T : unmanaged;

    /// <summary>
    /// Records a non-indexed draw command.
    /// </summary>
    /// <param name="vertexCount">The number of vertices to draw.</param>
    /// <param name="instanceCount">The number of instances to draw.</param>
    /// <param name="firstVertex">The first vertex index.</param>
    /// <param name="firstInstance">The first instance index.</param>
    public abstract void Draw(uint vertexCount, uint instanceCount = 1, uint firstVertex = 0, uint firstInstance = 0);

    /// <summary>
    /// Records an indexed draw command.
    /// </summary>
    /// <param name="indexCount">The number of indices to draw.</param>
    /// <param name="instanceCount">The number of instances to draw.</param>
    /// <param name="firstIndex">The first index to draw.</param>
    /// <param name="vertexOffset">The value added to the vertex index before vertex fetching.</param>
    /// <param name="firstInstance">The first instance index.</param>
    public abstract void DrawIndexed(
        uint indexCount,
        uint instanceCount = 1,
        uint firstIndex = 0,
        int vertexOffset = 0,
        uint firstInstance = 0);

    /// <summary>
    /// Records indexed draw commands whose parameters are read from a buffer.
    /// </summary>
    /// <param name="indirectBuffer">The buffer containing indexed draw parameters.</param>
    /// <param name="drawCount">The number of draws to execute.</param>
    /// <param name="offset">The byte offset of the first draw parameter.</param>
    /// <param name="stride">The byte stride between draw parameters.</param>
    public abstract void DrawIndexedIndirect(
        Buffer indirectBuffer,
        uint drawCount,
        ulong offset = 0,
        uint stride = IndexedIndirectDrawArguments.SizeInBytes);

    /// <summary>
    /// Ends the active rendering operation.
    /// </summary>
    public abstract void EndRendering();

    /// <summary>
    /// Prepares a texture view for shader sampling outside an active rendering operation.
    /// </summary>
    /// <param name="textureView">The sampled texture view.</param>
    public abstract void PrepareForSampling(TextureView textureView);

    /// <summary>
    /// Prepares a color output for presentation.
    /// </summary>
    /// <param name="colorOutput">The color output view to present.</param>
    public abstract void PrepareForPresent(TextureView colorOutput);

    /// <summary>
    /// Ends command recording.
    /// </summary>
    public abstract void EndRecording();
}