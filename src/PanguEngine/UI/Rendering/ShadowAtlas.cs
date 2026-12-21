using PanguEngine.Graphics;

namespace PanguEngine.UI.Rendering;

/// <summary>Owns frame-local mask targets and the sampled results of separable shadow blurs.</summary>
internal sealed class ShadowAtlas
{
    private readonly GraphicsDevice _device;
    private readonly TextureTable _textures;
    private readonly Sampler _sampler;
    private readonly FramePages[] _frames;
    private readonly List<TextureView> _newResults = [];

    internal ShadowAtlas(GraphicsDevice device, TextureTable textures)
    {
        _device = device;
        _textures = textures;
        BlurLayout = device.CreateDescriptorSetLayout(new DescriptorSetLayoutDescription(
            [new DescriptorSetLayoutBinding(0, DescriptorType.CombinedImageSampler, ShaderStageFlags.Fragment)]));
        try
        {
            _sampler = device.CreateSampler(new SamplerDescription(
                FilterMode.Nearest, FilterMode.Nearest, MipmapMode.Nearest,
                WrapMode.ClampToEdge, WrapMode.ClampToEdge, WrapMode.ClampToEdge, 1, 0, 0, 0));
        }
        catch
        {
            BlurLayout.Destroy();
            throw;
        }
        _frames = new FramePages[textures.FrameSlotCount];
        for (var i = 0; i < _frames.Length; i++)
            _frames[i] = new FramePages(this);
    }

    internal DescriptorSetLayout BlurLayout { get; }
    internal FramePages this[uint slot] => _frames[slot];

    internal void PrepareNewResults(CommandList commands)
    {
        foreach (var result in _newResults)
            commands.PrepareForSampling(result);
        _newResults.Clear();
    }

    internal void Destroy()
    {
        foreach (var frame in _frames)
        foreach (var page in frame.Pages)
            page.Destroy();
        _sampler.Destroy();
        BlurLayout.Destroy();
    }

    internal readonly record struct Job(AtlasRegion Region, int Padding, float Sigma, uint FirstIndex, uint IndexCount);

    internal sealed class FramePages(ShadowAtlas atlas)
    {
        internal List<Page> Pages { get; } = [];

        internal void Reset()
        {
            foreach (var page in Pages)
                page.Reset();
        }

        internal (Page Page, AtlasRegion Region) Allocate(uint width, uint height)
        {
            var limit = atlas._device.MaxTextureDimension2D;
            if (width > limit || height > limit)
                throw new InvalidOperationException("The visible shadow and its blur kernel exceed the device texture limit.");

            foreach (var page in Pages)
            {
                if (page.TryAllocate(width, height, out var tile))
                    return (page, tile);
            }

            var newPage = new Page(atlas, PageSize(width, limit), PageSize(height, limit));
            Pages.Add(newPage);
            newPage.TryAllocate(width, height, out var region);
            return (newPage, region);
        }

        private static uint PageSize(uint required, uint limit) =>
            Math.Min(limit, (uint)DrawBuilder.GrowCapacity(512, checked((int)required)));
    }

    internal sealed class Page
    {
        private readonly TextureTable _textures;
        private readonly TextureSlot _slot;
        private readonly GuillotineAtlasAllocator _allocator;

        internal Page(ShadowAtlas atlas, uint width, uint height)
        {
            _textures = atlas._textures;
            _allocator = new GuillotineAtlasAllocator(width, height);
            try
            {
                Mask = atlas.CreateTarget(width, height);
                Horizontal = atlas.CreateTarget(width, height);
                Result = atlas.CreateTarget(width, height);
                MaskSet = atlas.CreateInput(Mask);
                HorizontalSet = atlas.CreateInput(Horizontal);
                if (!_textures.TryRegister(Result, out _slot))
                    throw new InvalidOperationException("The texture table has no free slot for a UI shadow atlas page.");
            }
            catch
            {
                HorizontalSet?.Destroy();
                MaskSet?.Destroy();
                if (Result is not null)
                    Release(Result);
                if (Horizontal is not null)
                    Release(Horizontal);
                if (Mask is not null)
                    Release(Mask);
                throw;
            }
            _textures.Publish(_slot);
            atlas._newResults.Add(Result);
        }

        internal TextureView Mask { get; }
        internal TextureView Horizontal { get; }
        internal TextureView Result { get; }
        internal DescriptorSet MaskSet { get; }
        internal DescriptorSet HorizontalSet { get; }
        internal uint TextureIndex => _slot.Index;
        internal List<Job> Jobs { get; } = [];

        internal bool TryAllocate(uint width, uint height, out AtlasRegion tile) =>
            _allocator.TryAllocate(width, height, out tile);

        internal void Reset()
        {
            Jobs.Clear();
            _allocator.Reset();
        }

        internal void Destroy()
        {
            _textures.Retire(_slot, () => Release(Result));
            HorizontalSet.Destroy();
            MaskSet.Destroy();
            Release(Horizontal);
            Release(Mask);
        }

        private static void Release(TextureView view)
        {
            var texture = view.Texture;
            view.Destroy();
            texture.Destroy();
        }
    }

    private TextureView CreateTarget(uint width, uint height)
    {
        var texture = _device.CreateTexture(new TextureDescription
        {
            Dimension = TextureDimension.Type2D,
            Format = TextureFormat.R8Unorm,
            Width = width,
            Height = height,
            Depth = 1,
            MipLevels = 1,
            ArrayLayers = 1,
            Usage = TextureUsage.ColorAttachment | TextureUsage.Sampled
        });
        try
        {
            return _device.CreateTextureView(texture, new TextureViewDescription(TextureViewDimension.Type2D, 0, 1, 0, 1));
        }
        catch
        {
            texture.Destroy();
            throw;
        }
    }

    private DescriptorSet CreateInput(TextureView view) => _device.CreateDescriptorSet(new DescriptorSetDescription(
        BlurLayout, [DescriptorSetBinding.CombinedImageSampler(0, view, _sampler)]));
}
