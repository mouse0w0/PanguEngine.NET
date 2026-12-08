using PanguEngine.Graphics;
using PanguEngine.World.Items;

namespace PanguEngine.Client.Resources.Items;

/// <summary>Shares generated item icons while they are referenced by UI controls.</summary>
/// <remarks>Access this cache from its owning client UI and render thread.</remarks>
public sealed class ItemIconCache
{
    private readonly Dictionary<Item, Entry> _entries = [];
    internal event Action<ItemIconAtlas.Entry>? IconRetired;

    internal Entry Acquire(Item item)
    {
        if (!_entries.TryGetValue(item, out var entry))
        {
            entry = new Entry(this, item);
            _entries.Add(item, entry);
        }

        entry.References++;
        return entry;
    }

    internal void Release(Entry entry)
    {
        entry.References--;
        if (entry.References != 0)
            return;
        _entries.Remove(entry.Item);
        if (entry.Icon is { } icon)
        {
            entry.Icon = null;
            IconRetired?.Invoke(icon);
        }
    }

    internal TextureBinding? Resolve(Entry entry, double requestedPixels)
    {
        if (!_entries.TryGetValue(entry.Item, out var current) || !ReferenceEquals(current, entry))
            return null;
        var resolution = 32;
        while (resolution < requestedPixels)
            resolution = checked(resolution * 2);
        entry.RequestedResolution = Math.Max(entry.RequestedResolution, resolution);
        return entry.Icon?.Binding;
    }

    internal void CollectRequests(List<Entry> requests)
    {
        requests.Clear();
        foreach (var entry in _entries.Values)
        {
            if (entry.RequestedResolution > (entry.Icon?.Region.Width ?? 0))
                requests.Add(entry);
        }
    }

    internal void Publish(Entry entry, ItemIconAtlas.Entry icon)
    {
        if (entry.Icon is { } previous)
            IconRetired?.Invoke(previous);
        entry.Icon = icon;
    }

    internal void Clear()
    {
        foreach (var entry in _entries.Values)
        {
            if (entry.Icon is { } icon)
            {
                entry.Icon = null;
                IconRetired?.Invoke(icon);
            }
        }

        _entries.Clear();
    }

    internal sealed class Entry : ITextureSource
    {
        private readonly ItemIconCache _cache;

        internal Entry(ItemIconCache cache, Item item)
        {
            _cache = cache;
            Item = item;
        }

        internal Item Item { get; }
        internal ItemIconAtlas.Entry? Icon { get; set; }
        internal int References { get; set; }
        internal int RequestedResolution { get; set; }

        TextureBinding? ITextureSource.Resolve(double pixelWidth, double pixelHeight) =>
            _cache.Resolve(this, Math.Max(pixelWidth, pixelHeight));
    }
}