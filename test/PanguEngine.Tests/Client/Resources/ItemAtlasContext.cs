using PanguEngine.Client.Resources.Items;
using PanguEngine.Graphics;
using PanguEngine.Tests.UI;

namespace PanguEngine.Tests.Client.Resources;

internal sealed class ItemAtlasContext : IDisposable
{
    internal ItemAtlasContext(uint frameSlotCount = 2)
    {
        Table = new TextureTable(Device, frameSlotCount);
        Atlas = new ItemIconAtlas(Device, Table);
    }

    internal GraphicsTestDevice Device { get; } = new();
    internal TextureTable Table { get; }
    internal ItemIconAtlas Atlas { get; }

    public void Dispose()
    {
        Atlas.Destroy();
        Table.Destroy();
    }
}