namespace PanguEngine.Graphics;

/// <summary>
/// Retains an ordered raster pipeline and manages its intermediate textures and synchronization.
/// Graph operations run on the graphics device thread and execution must not modify graph declarations.
/// </summary>
public sealed class RenderGraph : GraphicsResource
{
    private readonly GraphicsDevice _device;
    private readonly uint _frameSlotCount;
    private readonly List<RenderGraphTexture> _textures = [];
    private readonly List<Pass> _passes = [];
    private readonly RenderGraphContext _context = new();
    private bool _compiled;

    /// <summary>
    /// Creates a graph for a presentation target's frame slots.
    /// </summary>
    /// <param name="device">The graphics device.</param>
    /// <param name="frameSlotCount">The number of reusable frame slots.</param>
    public RenderGraph(GraphicsDevice device, uint frameSlotCount)
    {
        ArgumentOutOfRangeException.ThrowIfZero(frameSlotCount);
        _device = device;
        _frameSlotCount = frameSlotCount;
    }

    /// <summary>
    /// Declares a graph-owned intermediate texture.
    /// </summary>
    /// <param name="description">The texture format, capabilities and size.</param>
    /// <returns>A stable reference to the texture.</returns>
    public RenderGraphTexture CreateTexture(in RenderGraphTextureDescription description)
    {
        ThrowIfDestroyed();
        var texture = new RenderGraphTexture(_textures.Count, description.Format, description, _frameSlotCount);
        _textures.Add(texture);
        _compiled = false;
        return texture;
    }

    /// <summary>
    /// Declares an externally owned texture view whose binding can change between executions.
    /// </summary>
    /// <param name="format">The format shared by all bindings of this import.</param>
    /// <returns>A stable reference to the import.</returns>
    public RenderGraphTexture ImportTexture(TextureFormat format)
    {
        ThrowIfDestroyed();
        var texture = new RenderGraphTexture(_textures.Count, format, null, _frameSlotCount);
        _textures.Add(texture);
        _compiled = false;
        return texture;
    }

    /// <summary>
    /// Adds a pass after all previously registered passes.
    /// </summary>
    /// <param name="description">The pass's declared texture uses.</param>
    /// <param name="draw">The drawing callback, which must obey those declarations.</param>
    /// <param name="prepare">An optional callback recorded before rendering begins for this pass.</param>
    public void AddPass(
        in RenderGraphPassDescription description,
        Action<RenderGraphContext> draw,
        Action<RenderGraphContext>? prepare = null)
    {
        ThrowIfDestroyed();
        _passes.Add(new Pass(description, draw, prepare));
        _compiled = false;
    }

    /// <summary>
    /// Specifies a texture's required use after the final pass without transferring ownership.
    /// </summary>
    /// <param name="texture">A texture declared by this graph.</param>
    /// <param name="usage">The required output use.</param>
    public void SetFinalUsage(RenderGraphTexture texture, RenderGraphOutputUsage usage)
    {
        ThrowIfDestroyed();
        texture.FinalUsage = usage;
        _compiled = false;
    }

    /// <summary>
    /// Checks texture contents and feedback rules for the declared pass order.
    /// </summary>
    public void Compile()
    {
        ThrowIfDestroyed();
        var contents = new Content[_textures.Count];
        foreach (var texture in _textures)
            if (texture.IsImported)
                contents[texture.Index] = GetContent(texture.Format);

        foreach (var pass in _passes)
        {
            var description = pass.Description;
            if (description.ColorAttachments.Count == 0 && !description.DepthStencilAttachment.HasValue)
                throw new InvalidOperationException($"Pass '{description.Name}' has no attachments.");

            foreach (var sampled in description.SampledTextures)
            {
                foreach (var color in description.ColorAttachments)
                    if (ReferenceEquals(sampled, color.Texture))
                        throw new InvalidOperationException(
                            $"Pass '{description.Name}' samples its writable attachment.");
                if (description.DepthStencilAttachment is { } depthAttachment &&
                    ReferenceEquals(sampled, depthAttachment.Texture))
                    throw new InvalidOperationException($"Pass '{description.Name}' samples its depth attachment.");
                RequireContent(contents[sampled.Index], GetContent(sampled.Format), description.Name);
            }

            for (var index = 0; index < description.ColorAttachments.Count; index++)
            {
                var color = description.ColorAttachments[index];
                for (var previous = 0; previous < index; previous++)
                    if (ReferenceEquals(color.Texture, description.ColorAttachments[previous].Texture))
                        throw new InvalidOperationException($"Pass '{description.Name}' repeats a color attachment.");
                contents[color.Texture.Index] = ApplyAttachment(contents[color.Texture.Index], Content.Color,
                    color.LoadOperation, color.StoreOperation, false, description.Name);
            }

            if (description.DepthStencilAttachment is { } depth)
            {
                var aspects = GetContent(depth.Texture.Format);
                ref var content = ref contents[depth.Texture.Index];
                if ((aspects & Content.Depth) != 0)
                    content = ApplyAttachment(content, Content.Depth, depth.DepthLoadOperation,
                        depth.DepthStoreOperation, depth.ReadOnly, description.Name);
                if ((aspects & Content.Stencil) != 0)
                    content = ApplyAttachment(content, Content.Stencil, depth.StencilLoadOperation,
                        depth.StencilStoreOperation, depth.ReadOnly, description.Name);
            }
        }

        foreach (var texture in _textures)
            if (texture.FinalUsage.HasValue)
                RequireContent(contents[texture.Index], GetContent(texture.Format), "Final output");
        _compiled = true;
    }

    /// <summary>
    /// Binds a borrowed view to an imported texture before execution.
    /// </summary>
    /// <param name="texture">An import declared by this graph.</param>
    /// <param name="view">The view to borrow without transferring ownership.</param>
    public void BindTexture(RenderGraphTexture texture, TextureView view)
    {
        ThrowIfDestroyed();
        if (view.Format != texture.Format)
            throw new InvalidOperationException("The imported view must match its declared format.");
        texture.ImportedView = view;
    }

    /// <summary>
    /// Executes the retained passes in an already recording command list.
    /// The caller supplies an available frame slot and a nonzero target size and owns submission and presentation.
    /// </summary>
    /// <param name="frame">The active frame and its execution target.</param>
    public void Execute(Frame frame)
    {
        ThrowIfDestroyed();
        if (!_compiled)
            Compile();
        PrepareTextures(frame);
        _context.Frame = frame;
        var commands = frame.CommandList;
        foreach (var pass in _passes)
        {
            foreach (var texture in pass.Description.SampledTextures)
                commands.PrepareForSampling(_context.GetTexture(texture));
            var rendering = ResolveRendering(pass, frame.FrameSlot);
            _context.Width = rendering.Width;
            _context.Height = rendering.Height;
            pass.Prepare?.Invoke(_context);
            commands.BeginRendering(rendering);
            pass.Draw(_context);
            commands.EndRendering();
        }

        foreach (var texture in _textures)
        {
            if (texture.FinalUsage == RenderGraphOutputUsage.Sampled)
                commands.PrepareForSampling(texture.GetView(frame.FrameSlot));
            else if (texture.FinalUsage == RenderGraphOutputUsage.Present)
                commands.PrepareForPresent(texture.GetView(frame.FrameSlot));
        }
    }

    /// <inheritdoc />
    public override void Destroy()
    {
        if (IsDestroyed)
            return;
        MarkDestroyed();
        foreach (var texture in _textures)
        {
            foreach (var view in texture.Views)
                view?.Destroy();
            foreach (var owned in texture.Textures)
                owned?.Destroy();
        }
    }

    private void PrepareTextures(Frame frame)
    {
        foreach (var resource in _textures)
        {
            if (resource.Description is not { } description)
                continue;
            var width = description.Size.MatchesTarget ? frame.Width : description.Size.Width;
            var height = description.Size.MatchesTarget ? frame.Height : description.Size.Height;
            var view = resource.Views[frame.FrameSlot];
            if (view is not null && view.Width == width && view.Height == height)
                continue;

            view?.Destroy();
            resource.Textures[frame.FrameSlot]?.Destroy();
            var texture = _device.CreateTexture(new TextureDescription
            {
                Dimension = TextureDimension.Type2D,
                Format = description.Format,
                Usage = description.Usage,
                Width = width,
                Height = height,
                Depth = 1,
                MipLevels = 1,
                ArrayLayers = 1
            });
            resource.Textures[frame.FrameSlot] = texture;
            resource.Views[frame.FrameSlot] = _device.CreateTextureView(texture,
                new TextureViewDescription(TextureViewDimension.Type2D, 0, 1, 0, 1));
        }
    }

    private static RenderingDescription ResolveRendering(Pass pass, uint frameSlot)
    {
        var description = pass.Description;
        for (var index = 0; index < description.ColorAttachments.Count; index++)
        {
            var color = description.ColorAttachments[index];
            pass.ColorAttachments[index] =
                new ColorAttachmentDescription(color.Texture.GetView(frameSlot), color.ClearColor)
                {
                    LoadOperation = color.LoadOperation,
                    StoreOperation = color.StoreOperation
                };
        }

        DepthStencilAttachmentDescription? depthStencil = null;
        if (description.DepthStencilAttachment is { } depth)
            depthStencil = new DepthStencilAttachmentDescription(depth.Texture.GetView(frameSlot))
            {
                DepthClearValue = depth.DepthClearValue,
                StencilClearValue = depth.StencilClearValue,
                DepthLoadOperation = depth.DepthLoadOperation,
                StencilLoadOperation = depth.StencilLoadOperation,
                DepthStoreOperation = depth.DepthStoreOperation,
                StencilStoreOperation = depth.StencilStoreOperation,
                ReadOnly = depth.ReadOnly
            };
        var sizeSource = pass.ColorAttachments.Length != 0
            ? pass.ColorAttachments[0].Attachment
            : depthStencil!.Value.Attachment;
        return new RenderingDescription
        {
            Width = sizeSource.Width,
            Height = sizeSource.Height,
            ColorAttachments = pass.ColorAttachments,
            DepthStencilAttachment = depthStencil
        };
    }

    private static Content ApplyAttachment(Content actual, Content aspect, LoadOperation load,
        StoreOperation store, bool readOnly, string passName)
    {
        if (readOnly && load != LoadOperation.Load)
            throw new InvalidOperationException($"Pass '{passName}' must load its read-only attachment.");
        if (load == LoadOperation.Load)
            RequireContent(actual, aspect, passName);
        return store == StoreOperation.Store ? actual | aspect : actual & ~aspect;
    }

    private static Content GetContent(TextureFormat format) => format switch
    {
        TextureFormat.Depth32Float => Content.Depth,
        TextureFormat.Depth24UnormStencil8 => Content.Depth | Content.Stencil,
        _ => Content.Color
    };

    private static void RequireContent(Content actual, Content required, string passName)
    {
        if ((actual & required) != required)
            throw new InvalidOperationException($"Pass '{passName}' reads undefined texture contents.");
    }

    [Flags]
    private enum Content : byte
    {
        None = 0,
        Color = 1,
        Depth = 2,
        Stencil = 4
    }

    private sealed class Pass(
        RenderGraphPassDescription description,
        Action<RenderGraphContext> draw,
        Action<RenderGraphContext>? prepare)
    {
        internal RenderGraphPassDescription Description { get; } = description;
        internal Action<RenderGraphContext>? Prepare { get; } = prepare;
        internal Action<RenderGraphContext> Draw { get; } = draw;

        internal ColorAttachmentDescription[] ColorAttachments { get; } =
            new ColorAttachmentDescription[description.ColorAttachments.Count];
    }
}