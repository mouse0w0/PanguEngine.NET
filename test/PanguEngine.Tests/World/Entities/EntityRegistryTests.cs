using PanguEngine.Network;
using PanguEngine.Network.Serialization;
using PanguEngine.Network.Synchronization;
using PanguEngine.Registries;
using PanguEngine.Server.World;
using PanguEngine.World.Entities;

namespace PanguEngine.Tests.World.Entities;

public sealed partial class EntityRegistryTests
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
        Assert.Same(player.GetSyncedFields(), other.GetSyncedFields());
        Assert.Equal(30, variant.Create().Yaw);
        var world = new ServerWorld([]);
        Assert.Throws<InvalidOperationException>(() => world.Entities.Spawn(other));
        Assert.False(other.IsInWorld);
    }

    [Fact]
    public void EntityConstructionRequiresTheExactRegisteredClass()
    {
        var mismatched = new EntityType<Entity>(static type => new EntityManagerTests.ProbeEntity(type));
        Assert.Throws<ArgumentException>(() => mismatched.Create());
        Assert.Throws<ArgumentException>(() => new EntityManagerTests.ProbeEntity(BuiltinEntityTypes.Player));
    }

    [Fact]
    public void GeneratedFieldsFollowTheFullParentLayoutAcrossAnEmptyClass()
    {
        var type = new EntityType<StatLeaf>(static t => new StatLeaf(t));
        var source = type.Create();
        var data = EntityFieldData.CaptureFull(source, null, new PacketBuffer(64));
        Assert.Equal(32, data.Length);
        Assert.Equal(new byte[] { 0x78, 0x56, 0x34, 0x12, 5, 0xac, 2 }, data.Span[25..].ToArray());

        var copy = type.Create();
        copy.Mode = 0;
        copy.Count = 0;
        SyncedData.ApplyFull(copy, data.Span);
        Assert.Equal(source.Mode, copy.Mode);
        Assert.Equal(300, copy.Count);
        SyncedData.ApplyDelta(copy, [4, 1, 0, 0, 0]);
        Assert.Equal(1, copy.Code);
        Assert.Equal(0x12345678, source.Code);
        Assert.Equal(source.Mode, copy.Mode);
    }

    private abstract partial class StatBase(EntityType type) : Entity(type)
    {
        [Synced] public partial int Code { get; private set; } = 0x12345678;
    }

    private abstract class EmptyMiddle(EntityType type) : StatBase(type);

    private sealed partial class StatLeaf(EntityType type) : EmptyMiddle(type)
    {
        private static readonly SyncedField<StatLeaf, int> CountField = new(
            static e => e.Count, static (e, value) => e.Count = value, NetworkCodecs.VarInt32);

        [Synced] public partial byte Mode { get; set; } = 5;

        [Synced(nameof(CountField))]
        public int Count
        {
            get;
            set => SetSynced(CountField, ref field, value);
        } = 300;
    }

    [Fact]
    public void ConflictingIndexDoesNotBindEarlierFieldsOrChangeTheOriginalLayout()
    {
        var world = new ServerWorld([]);
        var original = world.Entities.Spawn(EntityManagerTests.ProbeType.Create());
        var fields = original.GetSyncedFields();
        Assert.Throws<InvalidOperationException>(() => original.Extra = 1);

        var extra = EntityManagerTests.ProbeBase.ExtraField;
        var inherited = fields[..^1];
        Assert.Throws<InvalidOperationException>(() => SyncedField.BindIndices([.. inherited, extra, fields[^1]]));
        Assert.Equal(-1, extra.Index);
        Assert.Equal(inherited.Length, fields[^1].Index);

        SyncedField.BindIndices([.. inherited, extra]);
        Assert.Equal(inherited.Length, extra.Index);

        Assert.Throws<InvalidOperationException>(() => original.Extra = 5);
        Assert.Equal(0, original.Extra);
        Assert.False(original.HasFieldChanges);
        Assert.Null(original.Snapshots);
        original.Number = 43;
        Assert.Equal(43, original.Number);
    }

    [Fact]
    public void LayoutCannotRepeatAFieldDefinition()
    {
        var type = new EntityType<DuplicateProbe>(static type => new DuplicateProbe(type));
        var probe = type.Create();
        Assert.Throws<InvalidOperationException>(() => probe.GetSyncedFields());
    }

    private sealed partial class DuplicateProbe(EntityType type) : Entity(type)
    {
        private static readonly SyncedField<DuplicateProbe, int> FirstField = new(
            static e => e.First, static (e, v) => e.First = v, NetworkCodecs.Int32);

        private static readonly SyncedField<DuplicateProbe, int> Alias = FirstField;

        [Synced(nameof(FirstField))] internal partial int First { get; set; }
        [Synced(nameof(Alias))] internal partial int Second { get; set; }
    }

    [Fact]
    public void FactoryCannotReturnAnEntityOfAnotherRegisteredType()
    {
        var wrong = new EntityType<PlayerEntity>(_ => BuiltinEntityTypes.Player.Create());
        Assert.Throws<InvalidOperationException>(() => wrong.Create());
    }
}
