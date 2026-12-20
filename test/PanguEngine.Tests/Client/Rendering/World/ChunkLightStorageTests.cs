using PanguEngine.Client.Rendering.World;
using PanguEngine.World.Chunking;

namespace PanguEngine.Tests.Client.Rendering.World;

public sealed class ChunkLightStorageTests
{
    [Fact]
    public void PacksChannelsIntoTheDefinedNibbles()
    {
        var value = ChunkLightStorage.Pack(15, 12, 8, 3);

        Assert.Equal(15, ChunkLightStorage.Sky(value));
        Assert.Equal(12, ChunkLightStorage.Red(value));
        Assert.Equal(8, ChunkLightStorage.Green(value));
        Assert.Equal(3, ChunkLightStorage.Blue(value));
    }

    [Fact]
    public void ReplacingValuesAdvancesVersion()
    {
        var storage = new ChunkLightStorage();
        var values = new ushort[Chunk.Volume];

        Assert.Equal(0, storage.Version);
        storage.Replace(values, LightBoundaryFlags.West);

        Assert.Equal(1, storage.Version);
        Assert.Equal(LightBoundaryFlags.West, storage.IncompleteBoundaries);
    }
}