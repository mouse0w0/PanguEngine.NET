using PanguEngine.Registries;
using PanguEngine.World.Blocks;
using PanguEngine.World.Items;

namespace PanguEngine.Tests.World.Items;

public sealed class ItemRegistryTests
{
    [Fact]
    public void DuplicateBlockAssociationIsRejectedWithoutRegisteringSecondItem()
    {
        var registry = new Registry<Item>(RegistryKeys.Item, Item.ValidateRegistration);
        var block = new Block();
        registry.Register(ResourceKey.Parse("test:first"), new BlockItem(block));

        Assert.Throws<InvalidOperationException>(() =>
            registry.Register(ResourceKey.Parse("test:second"), new BlockItem(block)));

        Assert.Equal(1, registry.Count);
    }
}