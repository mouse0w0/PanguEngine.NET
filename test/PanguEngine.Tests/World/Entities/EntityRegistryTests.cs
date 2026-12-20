using PanguEngine.Registries;
using PanguEngine.Server.World;
using PanguEngine.World.Entities;

namespace PanguEngine.Tests.World.Entities;

public sealed class EntityRegistryTests
{
    [Fact]
    public void TypeFromRegistryCreatesIndependentInstancesWithItsOwnDefaults()
    {
        var holder = TestRegistryBootstrap.Manager.CreateHolder<EntityType>(
            RegistryKeys.EntityType, ResourceKey.Parse("pangu:player"));
        var player = Assert.IsType<PlayerEntity>(holder.Value.Create());
        var variant = new EntityType<PlayerEntity>(type => new PlayerEntity(type) { Yaw = 30 });
        var other = variant.Create();
        other.Yaw = 90;

        Assert.Same(BuiltinEntityTypes.Player, player.Type);
        Assert.Same(variant, other.Type);
        Assert.Equal(30, variant.Create().Yaw);
        var world = new ServerWorld([]);
        Assert.Throws<InvalidOperationException>(() => world.Entities.Spawn(other));
        Assert.False(other.IsInWorld);
    }

    [Fact]
    public void EntityConstructionAllowsDerivedClassesButRejectsUnrelatedTypes()
    {
        var compatible = new EntityType<Entity>(static type => new EntityManagerTests.ProbeEntity(type));
        Assert.Same(compatible, compatible.Create().Type);
        Assert.Throws<ArgumentException>(() => new EntityManagerTests.ProbeEntity(BuiltinEntityTypes.Player));
    }

    [Fact]
    public void FactoryCannotReturnAnEntityOfAnotherRegisteredType()
    {
        var wrong = new EntityType<PlayerEntity>(_ => BuiltinEntityTypes.Player.Create());
        Assert.Throws<InvalidOperationException>(() => wrong.Create());
    }
}