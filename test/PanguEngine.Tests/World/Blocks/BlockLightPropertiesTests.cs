using PanguEngine.World.Blocks;

namespace PanguEngine.Tests.World.Blocks;

public sealed class BlockLightPropertiesTests
{
    [Fact]
    public void DefaultBlockIsOpaqueAndDoesNotEmit()
    {
        var properties = new Block().DefaultState.GetLightProperties();

        Assert.Equal(BlockLightProperties.Opaque, properties);
    }

    [Fact]
    public void AirAndGlassAllowBothLightKinds()
    {
        Assert.Equal(BlockLightProperties.Transparent, BuiltinBlocks.Air.DefaultState.GetLightProperties());
        Assert.Equal(BlockLightProperties.Transparent, BuiltinBlocks.RedGlass.DefaultState.GetLightProperties());
    }
}