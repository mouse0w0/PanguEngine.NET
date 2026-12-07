using Silk.NET.Vulkan;

namespace PanguEngine.Graphics.Vulkan;

/// <summary>
/// Vulkan implementation of <see cref="CommandList"/>.
/// </summary>
internal sealed unsafe class VulkanCommandList : CommandList
{
    private readonly CommandBuffer _commandBuffer;

    private readonly HashSet<VulkanResourceLifetime> _trackedResources =
        new(ReferenceEqualityComparer.Instance);

    private bool _valid;
    private bool _rendering;
    private VulkanGraphicsPipeline? _graphicsPipeline;
    private IVulkanTextureView[] _colorAttachmentViews = [];
    private TextureFormat[] _renderingColorFormats = [];
    private int _renderingColorFormatCount;
    private TextureFormat _renderingDepthStencilFormat;
    private uint _renderingWidth;
    private uint _renderingHeight;
    private bool _depthStencilReadOnly;

    /// <summary>Creates a command list bound to a command buffer.</summary>
    /// <param name="commandBuffer">The command buffer used for recording.</param>
    internal VulkanCommandList(CommandBuffer commandBuffer)
    {
        _commandBuffer = commandBuffer;
    }

    /// <summary>
    /// Gets whether command recording has ended.
    /// </summary>
    internal bool IsEnded { get; private set; }

    /// <summary>
    /// Gets whether command recording has begun.
    /// </summary>
    internal bool IsBegun { get; private set; }

    /// <summary>
    /// Resets this command list for command recording.
    /// </summary>
    internal void Reset()
    {
        if (_trackedResources.Count != 0)
            throw new InvalidOperationException("Cannot reset a command list while resources are still tracked.");

        IsBegun = false;
        IsEnded = false;
        _rendering = false;
        _valid = true;
        _graphicsPipeline = null;
        _renderingColorFormatCount = 0;
        _renderingDepthStencilFormat = TextureFormat.Undefined;
    }

    /// <inheritdoc/>
    public override void BeginRecording()
    {
        EnsureUsable();
        if (IsBegun)
            throw new InvalidOperationException("Command recording has already begun.");

        CommandBufferBeginInfo beginInfo = new()
        {
            SType = StructureType.CommandBufferBeginInfo
        };

        if (VulkanContext.Vk.BeginCommandBuffer(_commandBuffer, &beginInfo) != Result.Success)
            throw new InvalidOperationException("Failed to begin recording command buffer.");

        IsBegun = true;
    }

    /// <inheritdoc/>
    public override void BeginRendering(in RenderingDescription description)
    {
        EnsureRecording();
        if (_rendering)
            throw new InvalidOperationException("Rendering has already begun.");
        if (description.Width == 0)
            throw new ArgumentOutOfRangeException(nameof(description),
                "Rendering width must be greater than zero.");
        if (description.Height == 0)
            throw new ArgumentOutOfRangeException(nameof(description),
                "Rendering height must be greater than zero.");

        var colorDescriptions = description.ColorAttachments;
        var colorAttachmentCount = colorDescriptions.Length;
        if (colorAttachmentCount == 0 && !description.DepthStencilAttachment.HasValue)
            throw new InvalidOperationException(
                "Rendering must include at least one color or depth/stencil attachment.");
        EnsureColorAttachmentCapacity(colorAttachmentCount);

        try
        {
            var colorViews = _colorAttachmentViews.AsSpan(0, colorAttachmentCount);
            GetColorAttachments(colorDescriptions, description.Width, description.Height, colorViews);
            var renderingColorFormats = _renderingColorFormats.AsSpan(0, colorAttachmentCount);
            for (var i = 0; i < colorViews.Length; i++)
                renderingColorFormats[i] = colorViews[i].Format;

            var depthStencilDescription = description.DepthStencilAttachment;
            var depthStencilView = depthStencilDescription.HasValue
                ? GetDepthStencilAttachment(depthStencilDescription.Value.Attachment, description.Width,
                    description.Height)
                : null;
            var hasDepthAttachment = depthStencilView is not null &&
                                     VulkanMapping.HasDepthAspect(depthStencilView.Format);
            var hasStencilAttachment = depthStencilView is not null &&
                                       VulkanMapping.HasStencilAspect(depthStencilView.Format);
            var renderingDepthStencilFormat = depthStencilView?.Format ?? TextureFormat.Undefined;
            var colorAttachments = stackalloc RenderingAttachmentInfo[colorViews.Length];
            for (var i = 0; i < colorViews.Length; i++)
            {
                TransitionTextureLayout(colorViews[i], ImageLayout.ColorAttachmentOptimal,
                    PipelineStageFlags2.ColorAttachmentOutputBit,
                    AccessFlags2.ColorAttachmentReadBit | AccessFlags2.ColorAttachmentWriteBit);

                var clearColor = colorDescriptions[i].ClearColor;
                colorAttachments[i] = new RenderingAttachmentInfo
                {
                    SType = StructureType.RenderingAttachmentInfo,
                    ImageView = colorViews[i].ImageView,
                    ImageLayout = ImageLayout.ColorAttachmentOptimal,
                    LoadOp = VulkanMapping.ToVulkanLoadOperation(colorDescriptions[i].LoadOperation),
                    StoreOp = VulkanMapping.ToVulkanStoreOperation(colorDescriptions[i].StoreOperation),
                    ClearValue = new ClearValue
                    {
                        Color = new ClearColorValue
                        {
                            Float32_0 = clearColor.R,
                            Float32_1 = clearColor.G,
                            Float32_2 = clearColor.B,
                            Float32_3 = clearColor.A
                        }
                    }
                };
            }

            RenderingAttachmentInfo depthAttachment = default;
            RenderingAttachmentInfo stencilAttachment = default;

            if (depthStencilView is not null)
            {
                var depthStencil = depthStencilDescription!.Value;
                if (depthStencil.ReadOnly &&
                    ((hasDepthAttachment && depthStencil.DepthLoadOperation == LoadOperation.Clear) ||
                     (hasStencilAttachment && depthStencil.StencilLoadOperation == LoadOperation.Clear)))
                    throw new InvalidOperationException("Read-only depth/stencil attachments cannot be cleared.");
                var depthLayout = depthStencil.ReadOnly
                    ? ImageLayout.DepthStencilReadOnlyOptimal
                    : ImageLayout.DepthStencilAttachmentOptimal;
                TransitionTextureLayout(depthStencilView, depthLayout,
                    VulkanBarrier.GetStageForLayout(depthLayout), VulkanBarrier.GetAccessForLayout(depthLayout));

                ClearValue depthStencilClear = new()
                {
                    DepthStencil = new ClearDepthStencilValue
                    {
                        Depth = depthStencil.DepthClearValue,
                        Stencil = depthStencil.StencilClearValue
                    }
                };

                if (hasDepthAttachment)
                {
                    depthAttachment = new RenderingAttachmentInfo
                    {
                        SType = StructureType.RenderingAttachmentInfo,
                        ImageView = depthStencilView.ImageView,
                        ImageLayout = depthLayout,
                        LoadOp = VulkanMapping.ToVulkanLoadOperation(depthStencil.DepthLoadOperation),
                        StoreOp = VulkanMapping.ToVulkanStoreOperation(depthStencil.DepthStoreOperation),
                        ClearValue = depthStencilClear
                    };
                }

                if (hasStencilAttachment)
                {
                    stencilAttachment = new RenderingAttachmentInfo
                    {
                        SType = StructureType.RenderingAttachmentInfo,
                        ImageView = depthStencilView.ImageView,
                        ImageLayout = depthLayout,
                        LoadOp = VulkanMapping.ToVulkanLoadOperation(depthStencil.StencilLoadOperation),
                        StoreOp = VulkanMapping.ToVulkanStoreOperation(depthStencil.StencilStoreOperation),
                        ClearValue = depthStencilClear
                    };
                }
            }

            RenderingInfo renderingInfo = new()
            {
                SType = StructureType.RenderingInfo,
                RenderArea = new Rect2D
                {
                    Offset = new Offset2D(0, 0),
                    Extent = new Extent2D { Width = description.Width, Height = description.Height }
                },
                LayerCount = 1,
                ColorAttachmentCount = (uint)colorViews.Length,
                PColorAttachments = colorAttachments
            };

            if (hasDepthAttachment)
                renderingInfo.PDepthAttachment = &depthAttachment;
            if (hasStencilAttachment)
                renderingInfo.PStencilAttachment = &stencilAttachment;

            VulkanContext.Vk.CmdBeginRendering(_commandBuffer, &renderingInfo);
            _rendering = true;
            _graphicsPipeline = null;
            _renderingColorFormatCount = colorAttachmentCount;
            _renderingDepthStencilFormat = renderingDepthStencilFormat;
            _renderingWidth = description.Width;
            _renderingHeight = description.Height;
            _depthStencilReadOnly = depthStencilDescription?.ReadOnly == true;
        }
        finally
        {
            Array.Clear(_colorAttachmentViews, 0, colorAttachmentCount);
        }
    }

    /// <inheritdoc/>
    public override void ClearColorAttachment(uint attachmentIndex, ClearColor color,
        int x, int y, uint width, uint height)
    {
        var rectangle = GetClearRectangle(x, y, width, height);
        if (attachmentIndex >= _renderingColorFormatCount)
            throw new ArgumentOutOfRangeException(nameof(attachmentIndex));
        ClearAttachment attachment = new()
        {
            AspectMask = ImageAspectFlags.ColorBit,
            ColorAttachment = attachmentIndex,
            ClearValue = new ClearValue
            {
                Color = new ClearColorValue
                {
                    Float32_0 = color.R, Float32_1 = color.G,
                    Float32_2 = color.B, Float32_3 = color.A
                }
            }
        };
        VulkanContext.Vk.CmdClearAttachments(_commandBuffer, 1, &attachment, 1, &rectangle);
    }

    /// <inheritdoc/>
    public override void ClearDepthStencilAttachment(float depth, uint stencil,
        int x, int y, uint width, uint height)
    {
        var rectangle = GetClearRectangle(x, y, width, height);
        if (_renderingDepthStencilFormat == TextureFormat.Undefined || _depthStencilReadOnly)
            throw new InvalidOperationException("Clearing requires a writable depth/stencil attachment.");
        ValidateDepthClearValue(depth);
        var aspects = (VulkanMapping.HasDepthAspect(_renderingDepthStencilFormat) ? ImageAspectFlags.DepthBit : 0) |
                      (VulkanMapping.HasStencilAspect(_renderingDepthStencilFormat) ? ImageAspectFlags.StencilBit : 0);
        ClearAttachment attachment = new()
        {
            AspectMask = aspects,
            ClearValue = new ClearValue
                { DepthStencil = new ClearDepthStencilValue { Depth = depth, Stencil = stencil } }
        };
        VulkanContext.Vk.CmdClearAttachments(_commandBuffer, 1, &attachment, 1, &rectangle);
    }

    /// <summary>Validates a normalized depth clear value.</summary>
    internal static void ValidateDepthClearValue(float depth)
    {
        if (!(depth >= 0 && depth <= 1))
            throw new ArgumentOutOfRangeException(nameof(depth), "Depth clear values must be between zero and one.");
    }

    /// <summary>Gets a clear rectangle contained within the active rendering area.</summary>
    private ClearRect GetClearRectangle(int x, int y, uint width, uint height)
    {
        EnsureRecording();
        if (!_rendering)
            throw new InvalidOperationException("Attachment clearing requires an active rendering operation.");
        if (x < 0 || y < 0 || width == 0 || height == 0 ||
            (ulong)x + width > _renderingWidth || (ulong)y + height > _renderingHeight)
            throw new ArgumentOutOfRangeException(nameof(width),
                "The clear rectangle must fit the active rendering area.");
        return new ClearRect
        {
            Rect = new Rect2D { Offset = new Offset2D(x, y), Extent = new Extent2D(width, height) },
            BaseArrayLayer = 0,
            LayerCount = 1
        };
    }

    /// <inheritdoc/>
    public override void SetViewport(float x, float y, float width, float height)
    {
        EnsureRecording();

        Viewport viewport = new()
        {
            X = x,
            Y = y,
            Width = width,
            Height = height,
            MinDepth = 0,
            MaxDepth = 1
        };

        VulkanContext.Vk.CmdSetViewport(_commandBuffer, 0, 1, &viewport);
    }

    /// <inheritdoc/>
    public override void SetScissor(int x, int y, uint width, uint height)
    {
        EnsureRecording();

        Rect2D scissor = new()
        {
            Offset = new Offset2D(x, y),
            Extent = new Extent2D { Width = width, Height = height }
        };

        VulkanContext.Vk.CmdSetScissor(_commandBuffer, 0, 1, &scissor);
    }

    /// <inheritdoc/>
    public override void SetGraphicsPipeline(GraphicsPipeline pipeline)
    {
        EnsureRecording();
        if (!_rendering)
            throw new InvalidOperationException(
                "Graphics pipelines must be bound inside an active rendering operation.");
        ArgumentNullException.ThrowIfNull(pipeline);

        var vulkanPipeline = pipeline as VulkanGraphicsPipeline
                             ?? throw new InvalidOperationException(
                                 "Graphics pipeline was not created by the Vulkan backend.");

        vulkanPipeline.ThrowIfDestroyed();
        ValidateColorFormats(vulkanPipeline,
            _renderingColorFormats.AsSpan(0, _renderingColorFormatCount));
        ValidateDepthStencilFormat(vulkanPipeline, _renderingDepthStencilFormat);

        TrackResource(vulkanPipeline.Lifetime);
        VulkanContext.Vk.CmdBindPipeline(_commandBuffer, PipelineBindPoint.Graphics, vulkanPipeline.Pipeline);
        _graphicsPipeline = vulkanPipeline;
    }

    /// <inheritdoc/>
    public override void SetVertexBuffer(uint slot, Buffer buffer, ulong offset = 0)
    {
        EnsureRecording();
        ArgumentNullException.ThrowIfNull(buffer);

        var vulkanBuffer = buffer as VulkanBuffer
                           ?? throw new InvalidOperationException(
                               "Graphics buffer was not created by the Vulkan backend.");
        vulkanBuffer.ThrowIfDestroyed();
        if (!vulkanBuffer.Usage.HasFlag(BufferUsageFlags.VertexBufferBit))
            throw new InvalidOperationException("Buffer was not created with Vertex usage.");
        if (offset > vulkanBuffer.Size)
            throw new ArgumentOutOfRangeException(nameof(offset), "Vertex buffer offset exceeds the buffer bounds.");

        TrackResource(vulkanBuffer.Lifetime);
        var vkBuffer = vulkanBuffer.Buffer;
        var vkOffset = offset;
        VulkanContext.Vk.CmdBindVertexBuffers(_commandBuffer, slot, 1, &vkBuffer, &vkOffset);
    }

    /// <inheritdoc/>
    public override void SetIndexBuffer(Buffer buffer, IndexFormat format, ulong offset = 0)
    {
        EnsureRecording();
        ArgumentNullException.ThrowIfNull(buffer);

        var vulkanBuffer = buffer as VulkanBuffer
                           ?? throw new InvalidOperationException(
                               "Graphics buffer was not created by the Vulkan backend.");
        vulkanBuffer.ThrowIfDestroyed();
        if (!vulkanBuffer.Usage.HasFlag(BufferUsageFlags.IndexBufferBit))
            throw new InvalidOperationException("Buffer was not created with Index usage.");
        if (offset > vulkanBuffer.Size)
            throw new ArgumentOutOfRangeException(nameof(offset), "Index buffer offset exceeds the buffer bounds.");

        TrackResource(vulkanBuffer.Lifetime);
        VulkanContext.Vk.CmdBindIndexBuffer(_commandBuffer, vulkanBuffer.Buffer, offset,
            VulkanMapping.ToVulkanIndexType(format));
    }

    /// <inheritdoc/>
    public override void SetDescriptorSet(uint slot, DescriptorSet descriptorSet)
    {
        EnsureRecording();
        ArgumentNullException.ThrowIfNull(descriptorSet);

        var pipeline = _graphicsPipeline
                       ?? throw new InvalidOperationException(
                           "A graphics pipeline must be bound before binding a descriptor set.");
        var vulkanDescriptorSet = descriptorSet as VulkanDescriptorSet
                                  ?? throw new InvalidOperationException(
                                      "Descriptor set was not created by the Vulkan backend.");
        vulkanDescriptorSet.ThrowIfDestroyed();
        if (slot >= pipeline.DescriptorSetLayouts.Count)
            throw new ArgumentOutOfRangeException(nameof(slot),
                "Descriptor set slot exceeds the graphics pipeline layout count.");
        if (!ReferenceEquals(pipeline.DescriptorSetLayouts[(int)slot], vulkanDescriptorSet.Layout))
            throw new InvalidOperationException(
                "Descriptor set layout does not match the graphics pipeline layout slot.");

        TrackResource(vulkanDescriptorSet.Lifetime);
        foreach (var resource in vulkanDescriptorSet.ReferencedResources)
            TrackResource(resource);

        var vulkanDescriptorSetHandle = vulkanDescriptorSet.Handle;
        VulkanContext.Vk.CmdBindDescriptorSets(_commandBuffer, PipelineBindPoint.Graphics, pipeline.Layout, slot, 1,
            &vulkanDescriptorSetHandle, 0, null);
    }

    /// <inheritdoc/>
    public override void SetPushConstants<T>(ShaderStageFlags stages, uint offset, in T value)
    {
        EnsureRecording();
        var pipeline = _graphicsPipeline
                       ?? throw new InvalidOperationException(
                           "A graphics pipeline must be bound before setting push constants.");

        var copy = value;
        VulkanContext.Vk.CmdPushConstants(
            _commandBuffer,
            pipeline.Layout,
            VulkanMapping.ToVulkanShaderStageFlags(stages),
            offset,
            (uint)sizeof(T),
            &copy);
    }

    /// <inheritdoc/>
    public override void Draw(uint vertexCount, uint instanceCount = 1, uint firstVertex = 0, uint firstInstance = 0)
    {
        EnsureDrawing();

        VulkanContext.Vk.CmdDraw(_commandBuffer, vertexCount, instanceCount, firstVertex, firstInstance);
    }

    /// <inheritdoc/>
    public override void DrawIndexed(
        uint indexCount,
        uint instanceCount = 1,
        uint firstIndex = 0,
        int vertexOffset = 0,
        uint firstInstance = 0)
    {
        EnsureDrawing();

        VulkanContext.Vk.CmdDrawIndexed(
            _commandBuffer,
            indexCount,
            instanceCount,
            firstIndex,
            vertexOffset,
            firstInstance);
    }

    /// <inheritdoc/>
    public override void DrawIndexedIndirect(
        Buffer indirectBuffer,
        uint drawCount,
        ulong offset = 0,
        uint stride = IndexedIndirectDrawArguments.SizeInBytes)
    {
        EnsureDrawing();
        ArgumentNullException.ThrowIfNull(indirectBuffer);

        var vulkanBuffer = indirectBuffer as VulkanBuffer
                           ?? throw new InvalidOperationException(
                               "Graphics buffer was not created by the Vulkan backend.");
        vulkanBuffer.ThrowIfDestroyed();
        if (!vulkanBuffer.Usage.HasFlag(BufferUsageFlags.IndirectBufferBit))
            throw new InvalidOperationException("Buffer was not created with Indirect usage.");

        ValidateIndexedIndirectDraw(
            vulkanBuffer.Size,
            VulkanContext.MaxDrawIndirectCount,
            drawCount,
            offset,
            stride);

        TrackResource(vulkanBuffer.Lifetime);
        VulkanContext.Vk.CmdDrawIndexedIndirect(
            _commandBuffer,
            vulkanBuffer.Buffer,
            offset,
            drawCount,
            stride);
    }

    internal static void ValidateIndexedIndirectDraw(
        ulong bufferSize,
        uint maxDrawCount,
        uint drawCount,
        ulong offset,
        uint stride)
    {
        if (drawCount > maxDrawCount)
            throw new ArgumentOutOfRangeException(nameof(drawCount),
                "Draw count exceeds the device indirect draw limit.");
        if ((offset & 3) != 0)
            throw new ArgumentOutOfRangeException(nameof(offset),
                "Indirect draw offset must be a multiple of four bytes.");
        if (drawCount == 0)
            return;
        if (drawCount > 1 &&
            (stride < IndexedIndirectDrawArguments.SizeInBytes || (stride & 3) != 0))
            throw new ArgumentOutOfRangeException(nameof(stride),
                "Indirect draw stride must be at least 20 bytes and a multiple of four bytes.");

        ulong end;
        try
        {
            end = drawCount == 1
                ? checked(offset + IndexedIndirectDrawArguments.SizeInBytes)
                : checked(offset +
                          checked((ulong)(drawCount - 1) * stride) +
                          IndexedIndirectDrawArguments.SizeInBytes);
        }
        catch (OverflowException)
        {
            throw new ArgumentOutOfRangeException(nameof(offset),
                "Indirect draw command range exceeds the supported address range.");
        }

        if (end > bufferSize)
            throw new ArgumentOutOfRangeException(nameof(offset),
                "Indirect draw command range exceeds the buffer bounds.");
    }

    /// <inheritdoc/>
    public override void EndRendering()
    {
        EnsureRecording();
        if (!_rendering)
            throw new InvalidOperationException("Rendering has not begun.");

        VulkanContext.Vk.CmdEndRendering(_commandBuffer);
        _rendering = false;
        _renderingColorFormatCount = 0;
        _renderingDepthStencilFormat = TextureFormat.Undefined;
    }

    /// <inheritdoc/>
    public override void PrepareForSampling(TextureView textureView)
    {
        EnsureRecording();
        if (_rendering)
            throw new InvalidOperationException("Sampling preparation must occur outside rendering.");
        var view = textureView as IVulkanTextureView
                   ?? throw new InvalidOperationException("Texture view was not created by the Vulkan backend.");
        ObjectDisposedException.ThrowIf(view.IsDestroyed, textureView);
        ObjectDisposedException.ThrowIf(view.Texture.IsDestroyed, textureView.Texture);
        if ((view.Texture.Usage & TextureUsage.Sampled) == 0)
            throw new InvalidOperationException("Texture was not created with Sampled usage.");
        var layout = VulkanBarrier.GetSampledLayout(view.Format);
        TransitionTextureLayout(view, layout,
            VulkanBarrier.GetStageForLayout(layout), VulkanBarrier.GetAccessForLayout(layout));
    }

    /// <inheritdoc/>
    public override void PrepareForPresent(TextureView colorOutput)
    {
        EnsureRecording();
        ArgumentNullException.ThrowIfNull(colorOutput);

        var swapchainOutput = colorOutput as VulkanSwapchainTextureView
                              ?? throw new InvalidOperationException(
                                  "Presentation output was not created by the Vulkan backend.");
        swapchainOutput.ThrowIfDestroyed();

        TransitionTextureLayout(swapchainOutput, ImageLayout.PresentSrcKhr,
            PipelineStageFlags2.BottomOfPipeBit, AccessFlags2.None);
    }

    /// <inheritdoc/>
    public override void EndRecording()
    {
        EnsureRecording();
        if (_rendering)
            throw new InvalidOperationException("Rendering must end before command recording ends.");

        EndCommandBuffer();
    }

    /// <summary>
    /// Completes command recording for submission.
    /// </summary>
    internal void CompleteForSubmit()
    {
        EnsureUsable();

        if (!IsBegun)
            throw new InvalidOperationException("Command recording must begin before frame submission.");

        if (_rendering)
            throw new InvalidOperationException("Rendering must end before frame submission.");

        if (!IsEnded)
            EndCommandBuffer();
    }

    /// <summary>
    /// Invalidates the command list.
    /// </summary>
    internal void Invalidate()
    {
        _valid = false;
        _graphicsPipeline = null;
        _renderingColorFormatCount = 0;
        _renderingDepthStencilFormat = TextureFormat.Undefined;
        ReleaseTrackedResources(null);
    }

    internal void PublishSubmission(ulong submissionValue)
    {
        ReleaseTrackedResources(submissionValue);
    }

    private void ReleaseTrackedResources(ulong? submissionValue)
    {
        foreach (var lifetime in _trackedResources)
        {
            if (submissionValue.HasValue)
                lifetime.ReleaseHold(submissionValue.Value);
            else
                lifetime.ReleaseHold();
        }

        _trackedResources.Clear();
    }

    private void TrackResource(VulkanResourceLifetime lifetime)
    {
        if (_trackedResources.Contains(lifetime))
            return;

        ObjectDisposedException.ThrowIf(lifetime.Resource.IsDestroyed, lifetime.Resource);
        ObjectDisposedException.ThrowIf(!lifetime.TryAcquireHold(), lifetime.Resource);
        _trackedResources.Add(lifetime);
    }

    private void TrackTextureView(IVulkanTextureView view)
    {
        if (view is not VulkanTextureView textureView)
            return;

        TrackResource(textureView.Lifetime);
        TrackResource(textureView.VulkanTexture.Lifetime);
    }

    private static void ValidateDepthStencilFormat(VulkanGraphicsPipeline pipeline, TextureFormat renderingFormat)
    {
        if (pipeline.DepthStencilAttachmentFormat != renderingFormat)
            throw new InvalidOperationException(
                "Graphics pipeline depth/stencil attachment format does not match the active rendering operation.");
    }

    private static void ValidateColorFormats(VulkanGraphicsPipeline pipeline,
        ReadOnlySpan<TextureFormat> renderingFormats)
    {
        if (pipeline.ColorAttachmentFormats.Length != renderingFormats.Length)
            throw new InvalidOperationException(
                "Graphics pipeline color attachment count does not match the active rendering operation.");

        for (var i = 0; i < renderingFormats.Length; i++)
        {
            if (pipeline.ColorAttachmentFormats[i] != renderingFormats[i])
                throw new InvalidOperationException(
                    "Graphics pipeline color attachment format does not match the active rendering operation.");
        }
    }

    private void EnsureColorAttachmentCapacity(int count)
    {
        if (_colorAttachmentViews.Length < count)
            Array.Resize(ref _colorAttachmentViews, count);
        if (_renderingColorFormats.Length < count)
            Array.Resize(ref _renderingColorFormats, count);
    }

    private static void GetColorAttachments(
        ReadOnlySpan<ColorAttachmentDescription> attachments,
        uint width,
        uint height,
        Span<IVulkanTextureView> result)
    {
        for (var i = 0; i < attachments.Length; i++)
            result[i] = GetColorAttachment(attachments[i].Attachment, width, height);
    }

    private static IVulkanTextureView GetColorAttachment(TextureView attachment, uint width, uint height)
    {
        var view = attachment as IVulkanTextureView
                   ?? throw new InvalidOperationException(
                       "Color attachment view was not created by the Vulkan backend.");
        ObjectDisposedException.ThrowIf(view.IsDestroyed, attachment);
        var texture = view.Texture;
        if (view is VulkanSwapchainTextureView swapchainView)
        {
            if (swapchainView.VulkanTexture.GetLayout(0, 0) == ImageLayout.PresentSrcKhr)
                throw new InvalidOperationException(
                    "Rendering cannot begin after the frame target was transitioned for presentation.");
        }

        if (view.Dimension != TextureViewDimension.Type2D)
            throw new InvalidOperationException("Color attachment must be a 2D texture view.");
        if (view.MipLevels != 1)
            throw new InvalidOperationException("Color attachment view must have exactly one mip level.");
        if (view.ArrayLayers != 1)
            throw new InvalidOperationException("Color attachment view must have exactly one array layer.");
        if (view.Width != width || view.Height != height)
            throw new InvalidOperationException("Color attachment size must match the rendering size.");
        if (!texture.Usage.HasFlag(TextureUsage.ColorAttachment))
            throw new InvalidOperationException("Texture was not created with ColorAttachment usage.");
        if (view.Format == TextureFormat.Undefined || VulkanMapping.IsDepthStencilFormat(view.Format))
            throw new InvalidOperationException("Color attachment must use a color format.");
        return view;
    }

    private static IVulkanTextureView GetDepthStencilAttachment(TextureView attachment, uint width, uint height)
    {
        var view = attachment as IVulkanTextureView
                   ?? throw new InvalidOperationException(
                       "Depth/stencil attachment view was not created by the Vulkan backend.");
        ObjectDisposedException.ThrowIf(view.IsDestroyed, attachment);
        var texture = view.Texture;

        if (view.Dimension != TextureViewDimension.Type2D)
            throw new InvalidOperationException("Depth/stencil attachment must be a 2D texture view.");
        if (view.MipLevels != 1)
            throw new InvalidOperationException("Depth/stencil attachment view must have exactly one mip level.");
        if (view.ArrayLayers != 1)
            throw new InvalidOperationException("Depth/stencil attachment view must have exactly one array layer.");
        if (view.Width != width || view.Height != height)
            throw new InvalidOperationException("Depth/stencil attachment size must match the rendering size.");
        if (!texture.Usage.HasFlag(TextureUsage.DepthStencilAttachment))
            throw new InvalidOperationException("Texture was not created with DepthStencilAttachment usage.");
        if (!VulkanMapping.IsDepthStencilFormat(view.Format))
            throw new InvalidOperationException("Depth/stencil attachment must use a depth/stencil format.");

        return view;
    }

    /// <summary>
    /// Synchronizes a Vulkan texture view for the requested use.
    /// </summary>
    /// <param name="view">The texture view to transition.</param>
    /// <param name="newLayout">The requested image layout.</param>
    /// <param name="dstStageMask">The destination pipeline stage mask.</param>
    /// <param name="dstAccessMask">The destination access mask.</param>
    private void TransitionTextureLayout(
        IVulkanTextureView view,
        ImageLayout newLayout,
        PipelineStageFlags2 dstStageMask,
        AccessFlags2 dstAccessMask)
    {
        var texture = view.Texture;
        TrackTextureView(view);
        for (var mipLevel = view.BaseMipLevel; mipLevel < view.BaseMipLevel + view.MipLevels; mipLevel++)
        {
            for (var arrayLayer = view.BaseArrayLayer;
                 arrayLayer < view.BaseArrayLayer + view.ArrayLayers;
                 arrayLayer++)
            {
                var oldLayout = texture.GetLayout(mipLevel, arrayLayer);
                if (!VulkanBarrier.RequiresImageBarrier(oldLayout, newLayout))
                    continue;
                VulkanBarrier.RecordImageLayoutTransition(
                    _commandBuffer, texture.Image, mipLevel, 1, arrayLayer, 1,
                    VulkanMapping.ToVulkanImageAspect(view.Format), oldLayout, newLayout,
                    VulkanBarrier.GetStageForLayout(oldLayout), VulkanBarrier.GetAccessForLayout(oldLayout),
                    dstStageMask, dstAccessMask);
                texture.SetLayout(mipLevel, arrayLayer, newLayout);
            }
        }
    }

    private void EnsureDrawing()
    {
        EnsureRecording();
        if (!_rendering)
            throw new InvalidOperationException("Draw commands must be recorded inside an active rendering operation.");
        if (_graphicsPipeline is null)
            throw new InvalidOperationException(
                "A graphics pipeline must be bound in the current rendering operation before drawing.");
    }

    private void EnsureUsable()
    {
        VulkanContext.EnsureRenderThread();
        if (!_valid)
            throw new InvalidOperationException("Command list is no longer valid.");
    }

    private void EnsureRecording()
    {
        EnsureUsable();
        if (!IsBegun)
            throw new InvalidOperationException("Command recording has not begun.");
        if (IsEnded)
            throw new InvalidOperationException("Command recording has already ended.");
    }

    private void EndCommandBuffer()
    {
        if (IsEnded)
            throw new InvalidOperationException("Command recording has already ended.");

        if (VulkanContext.Vk.EndCommandBuffer(_commandBuffer) != Result.Success)
            throw new InvalidOperationException("Failed to record command buffer.");

        IsEnded = true;
    }
}