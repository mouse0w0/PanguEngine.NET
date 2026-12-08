using System.Runtime.InteropServices;
using PanguEngine.Client.Rendering.World;
using PanguEngine.Client.Resources.Items;
using PanguEngine.Client.Resources.Models;
using PanguEngine.Graphics;
using PanguEngine.World.Items;
using GraphicsBuffer = PanguEngine.Graphics.Buffer;

namespace PanguEngine.Client.Rendering.Items;

internal sealed class ItemRenderer
{
    private const TextureFormat ColorFormat = TextureFormat.R8G8B8A8Srgb;
    private const TextureFormat DepthFormat = TextureFormat.Depth24UnormStencil8;
    private readonly GraphicsDevice _device;
    private readonly BlockModelManager _models;
    private readonly ItemIconCache _iconCache;
    private readonly ItemIconAtlas _iconAtlas;
    private readonly TextureTable _textureTable;
    private readonly TextureSlot _atlasSlot;
    private readonly Texture _atlasTexture;
    private readonly TextureView _atlasView;
    private readonly Sampler _sampler;
    private readonly UploadHandle _atlasUpload;
    private readonly DescriptorSetLayout _layout;
    private readonly DescriptorSet _atlasSet;
    private readonly GraphicsPipeline _pipeline;
    private readonly Dictionary<int, (Texture Texture, TextureView View)> _depthTargets = [];
    private readonly List<ItemIconCache.Entry> _requests = [];
    private readonly List<PreparedIcon> _prepared = [];

    internal ItemRenderer(GraphicsDevice device, BlockModelManager models, ItemIconCache iconCache,
        TextureTable textureTable)
    {
        _device = device;
        _models = models;
        _iconCache = iconCache;
        _textureTable = textureTable;
        _iconAtlas = new ItemIconAtlas(device, textureTable);
        _iconCache.IconRetired += _iconAtlas.Retire;
        _layout = device.CreateDescriptorSetLayout(new DescriptorSetLayoutDescription(
            [new DescriptorSetLayoutBinding(0, DescriptorType.CombinedImageSampler, ShaderStageFlags.Fragment)]));
        _sampler = device.CreateSampler(new SamplerDescription(
            FilterMode.Nearest, FilterMode.Nearest, MipmapMode.Nearest,
            WrapMode.ClampToEdge, WrapMode.ClampToEdge, WrapMode.ClampToEdge, 1, 0, 0, 0));
        var atlas = models.Atlas;
        _atlasTexture = device.CreateTexture(new TextureDescription
        {
            Dimension = TextureDimension.Type2D,
            Format = ColorFormat,
            Width = (uint)atlas.Width,
            Height = (uint)atlas.Height,
            Depth = 1,
            MipLevels = 1,
            ArrayLayers = 1,
            Usage = TextureUsage.Sampled | TextureUsage.TransferDestination
        });
        _atlasView = device.CreateTextureView(_atlasTexture,
            new TextureViewDescription(TextureViewDimension.Type2D, 0, 1, 0, 1));
        if (!textureTable.TryRegister(_atlasView, out _atlasSlot))
            throw new InvalidOperationException("The texture table has no free slot for the item source atlas.");
        _atlasUpload = device.UploadTexture(_atlasTexture, atlas.GetMipPixels(0).Span);
        _atlasSet = device.CreateDescriptorSet(new DescriptorSetDescription(_layout,
            [DescriptorSetBinding.CombinedImageSampler(0, _atlasView, _sampler)]));
        var vertex = CreateShader(ShaderStage.Vertex, "item.vert");
        var fragment = CreateShader(ShaderStage.Fragment, "item.frag");
        _pipeline = device.CreateGraphicsPipeline(new GraphicsPipelineDescription
        {
            Shaders = [vertex, fragment],
            VertexInput = ChunkVertex.VertexInput,
            DescriptorSetLayouts = [_layout],
            ColorAttachmentFormats = [ColorFormat],
            DepthStencilAttachmentFormat = DepthFormat,
            Rasterizer = new RasterizerDescription { CullMode = CullMode.None },
            DepthStencil =
                new DepthStencilDescription(true, true, CompareOperation.LessOrEqual, false, default, default)
        });
        fragment.Destroy();
        vertex.Destroy();
    }

    internal void PrepareFrame(uint frameSlot) => _iconAtlas.AdvanceFrame(frameSlot);

    internal bool PrepareDraw()
    {
        if (_atlasUpload.IsFaulted)
            _atlasUpload.ThrowIfNotReady();
        if (!_atlasUpload.IsReady)
            return false;
        _textureTable.Publish(_atlasSlot);
        _iconCache.CollectRequests(_requests);
        foreach (var entry in _requests)
        {
            if (entry.Item is not BlockItem blockItem)
                throw new NotSupportedException($"Item type '{entry.Item.GetType()}' has no icon renderer.");
            var size = entry.RequestedResolution;
            var mesh = ItemMesh.Create(_models.Get(blockItem.Block.DefaultState, default));
            var target = _iconAtlas.Allocate(size);
            var icon = new PreparedIcon(target, GetDepthTarget(checked((int)target.Page.Texture.Width)),
                (uint)mesh.Indices.Count);
            _prepared.Add(icon);
            if (mesh.Indices.Count > 0)
            {
                icon.Vertices = _device.CreateBuffer(new BufferDescription(
                    (ulong)mesh.Vertices.Count * ChunkVertex.SizeInBytes, BufferUsage.Vertex, MemoryUsage.CpuToGpu));
                icon.Indices = _device.CreateBuffer(new BufferDescription(
                    (ulong)mesh.Indices.Count * sizeof(uint), BufferUsage.Index, MemoryUsage.CpuToGpu));
                icon.Vertices.Write((ReadOnlySpan<ChunkVertex>)CollectionsMarshal.AsSpan(mesh.Vertices));
                icon.Indices.Write((ReadOnlySpan<uint>)CollectionsMarshal.AsSpan(mesh.Indices));
            }

            _iconCache.Publish(entry, target);
        }

        return _requests.Count > 0;
    }

    internal void Draw(CommandList commands)
    {
        foreach (var icon in _prepared)
        {
            icon.Draw(commands, _pipeline, _atlasSet);
            icon.Destroy();
        }

        _prepared.Clear();
    }

    internal void Destroy()
    {
        _iconCache.Clear();
        _iconCache.IconRetired -= _iconAtlas.Retire;
        foreach (var icon in _prepared)
            icon.Destroy();
        _prepared.Clear();
        _pipeline.Destroy();
        _atlasSet.Destroy();
        _layout.Destroy();
        _sampler.Destroy();
        _textureTable.Retire(_atlasSlot, DestroyAtlasResources);
        _iconAtlas.Destroy();
        foreach (var target in _depthTargets.Values)
        {
            target.View.Destroy();
            target.Texture.Destroy();
        }
    }

    private TextureView GetDepthTarget(int size)
    {
        if (_depthTargets.TryGetValue(size, out var target))
            return target.View;
        var texture = CreateTarget(size, DepthFormat, TextureUsage.DepthStencilAttachment);
        var view = _device.CreateTextureView(texture,
            new TextureViewDescription(TextureViewDimension.Type2D, 0, 1, 0, 1));
        _depthTargets.Add(size, (texture, view));
        return view;
    }

    private void DestroyAtlasResources()
    {
        _atlasView.Destroy();
        _atlasTexture.Destroy();
    }

    private Texture CreateTarget(int size, TextureFormat format, TextureUsage usage) =>
        _device.CreateTexture(new TextureDescription
        {
            Dimension = TextureDimension.Type2D,
            Format = format,
            Width = (uint)size,
            Height = (uint)size,
            Depth = 1,
            MipLevels = 1,
            ArrayLayers = 1,
            Usage = usage
        });

    private Shader CreateShader(ShaderStage stage, string name)
    {
        var source = Engine.ResourceManager.ReadAllText($"pangu/shaders/{name}");
        var bytecode = ShaderCompiler.CompileGlsl(stage, source, name: name);
        return _device.CreateShader(new ShaderDescription(stage, bytecode, name));
    }

    /// <summary>Owns temporary geometry for drawing one item into an allocated atlas region.</summary>
    internal sealed class PreparedIcon(ItemIconAtlas.Entry target, TextureView depth, uint indexCount)
    {
        internal GraphicsBuffer? Vertices { get; set; }
        internal GraphicsBuffer? Indices { get; set; }

        /// <summary>Draws the icon while preserving the other regions of its atlas page.</summary>
        internal void Draw(CommandList commands, GraphicsPipeline pipeline, DescriptorSet atlasSet)
        {
            var page = target.Page;
            var region = target.Region;
            var x = checked((int)region.X);
            var y = checked((int)region.Y);
            commands.BeginRendering(new RenderingDescription
            {
                Width = page.Texture.Width,
                Height = page.Texture.Height,
                ColorAttachments =
                [
                    new ColorAttachmentDescription(page.TextureView, Color.Transparent)
                    {
                        LoadOperation = page.IsInitialized ? LoadOperation.Load : LoadOperation.Clear
                    }
                ],
                DepthStencilAttachment = new DepthStencilAttachmentDescription(depth)
                {
                    DepthLoadOperation = LoadOperation.DontCare,
                    StencilLoadOperation = LoadOperation.DontCare
                }
            });
            commands.ClearColorAttachment(0, Color.Transparent, x, y, region.Width, region.Height);
            commands.ClearDepthStencilAttachment(1, 0, x, y, region.Width, region.Height);
            commands.SetViewport(x, y, region.Width, region.Height);
            commands.SetScissor(x, y, region.Width, region.Height);
            if (indexCount > 0)
            {
                commands.SetGraphicsPipeline(pipeline);
                commands.SetDescriptorSet(0, atlasSet);
                commands.SetVertexBuffer(0, Vertices!);
                commands.SetIndexBuffer(Indices!, IndexFormat.UInt32);
                commands.DrawIndexed(indexCount);
            }

            commands.EndRendering();
            page.IsInitialized = true;
            commands.PrepareForSampling(page.TextureView);
        }

        /// <summary>Releases temporary geometry retained by this icon.</summary>
        internal void Destroy()
        {
            Indices?.Destroy();
            Indices = null;
            Vertices?.Destroy();
            Vertices = null;
        }
    }
}