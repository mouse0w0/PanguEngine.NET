using System.Reflection;
using PanguEngine.Client.World;
using PanguEngine.Network.Serialization;
using PanguEngine.Network.Synchronization;
using PanguEngine.Server.World;
using PanguEngine.World.Entities;
using Silk.NET.Maths;

namespace PanguEngine.Tests.World.Entities;

public sealed partial class EntityManagerTests
{
    internal static readonly EntityType<ProbeEntity> ProbeType = new(static type => new ProbeEntity(type));

    [Fact]
    public void MembershipIncludesCallbacksAndEndsPermanentlyAfterDestruction()
    {
        var world = new ServerWorld([]);
        var other = new ServerWorld([]);
        var entity = ProbeType.Create();
        var position = new Vector3D<double>(2, 4, 8);
        entity.Position = position;
        Assert.False(entity.IsInWorld);
        Assert.Throws<InvalidOperationException>(() => entity.World);
        Assert.Throws<InvalidOperationException>(entity.Destroy);

        var spawned = false;
        var destroyed = false;
        entity.Spawning = () =>
        {
            Assert.Same(world, entity.World);
            Assert.Equal(position, entity.PreviousPosition);
            Assert.True(world.Entities.TryGetEntity(entity.NetworkId, out var indexed));
            Assert.Same(entity, indexed);
            spawned = true;
        };
        entity.Destroying = () =>
        {
            Assert.True(entity.IsInWorld);
            Assert.Same(world, entity.World);
            Assert.Same(entity, Assert.Single(world.Entities));
            Assert.Throws<InvalidOperationException>(entity.Destroy);
            destroyed = true;
        };

        world.Entities.Spawn(entity);
        Assert.True(spawned);
        var id = entity.NetworkId;
        Assert.Throws<InvalidOperationException>(() => other.Entities.Spawn(entity));
        entity.Destroy();
        Assert.True(destroyed);
        Assert.False(entity.IsInWorld);
        Assert.False(world.Entities.TryGetEntity(id, out _));
        Assert.Throws<InvalidOperationException>(() => entity.World);
        Assert.Throws<InvalidOperationException>(entity.Destroy);
        Assert.Throws<InvalidOperationException>(() => world.Entities.Spawn(entity));
        Assert.Equal(position, entity.Position);
        entity.Position = default;
        Assert.Equal(Vector3D<double>.Zero, entity.Position);
    }

    [Fact]
    public void BodyRotationNormalizesFiniteValuesAndRejectsInvalidAssignments()
    {
        var world = new ServerWorld([]);
        var entity = world.Entities.Spawn(ProbeType.Create());
        entity.Rotation = new(0, 0, double.MaxValue, double.MaxValue);
        Assert.Equal(1d, entity.Rotation.LengthSquared(), 14);
        Assert.Equal(entity.Rotation.W, entity.Rotation.Z);
        entity.ClearSyncChanges();
        entity.Rotation = new(0, 0, -double.Epsilon, -double.Epsilon);
        entity.ClearSyncChanges();
        Assert.Throws<ArgumentOutOfRangeException>(() => entity.Rotation = default);
        Assert.Throws<ArgumentOutOfRangeException>(() => entity.Rotation = new(0, double.NaN, 0, 1));
        Assert.False(entity.HasFieldChanges);
        world.Destroy();
    }

    [Fact]
    public void SpawnCallbackCanImmediatelyRemoveTheNewMember()
    {
        var world = new ServerWorld([]);
        var entity = ProbeType.Create();
        entity.Spawning = entity.Destroy;

        world.Entities.Spawn(entity);

        Assert.False(entity.IsInWorld);
        Assert.Empty(world.Entities);
    }

    [Fact]
    public void FailedSpawnCallbackLeavesTheAcceptedEntityInItsWorld()
    {
        var world = new ServerWorld([]);
        var entity = ProbeType.Create();
        var failure = new InvalidOperationException();
        entity.Spawning = () => throw failure;

        Assert.Same(failure, Assert.Throws<InvalidOperationException>(() => world.Entities.Spawn(entity)));
        Assert.Same(entity, Assert.Single(world.Entities));
        Assert.True(entity.IsInWorld);
        world.Destroy();
        Assert.False(entity.IsInWorld);
    }

    [Fact]
    public void TickStopsAtTheFirstCallbackFailure()
    {
        var world = new ServerWorld([]);
        var first = world.Entities.Spawn(ProbeType.Create());
        var second = world.Entities.Spawn(ProbeType.Create());
        var failure = new InvalidOperationException();
        var calls = 0;
        first.ServerTick = second.ServerTick = () =>
        {
            calls++;
            throw failure;
        };

        Assert.Same(failure, Assert.Throws<InvalidOperationException>(world.Entities.TickServer));
        Assert.Equal(1, calls);
    }

    [Fact]
    public void WorldCloseStopsAtTheFirstDestructionFailure()
    {
        var world = new ServerWorld([]);
        var first = world.Entities.Spawn(ProbeType.Create());
        var second = world.Entities.Spawn(ProbeType.Create());
        var failure = new InvalidOperationException();
        var calls = 0;
        first.Destroying = second.Destroying = () =>
        {
            calls++;
            throw failure;
        };

        Assert.Same(failure, Assert.Throws<InvalidOperationException>(world.Destroy));
        Assert.Equal(1, calls);
    }

    [Fact]
    public void DestructionUsesTheNewIndexWhenItsCallbackRemovesAnotherEntity()
    {
        var world = new ServerWorld([]);
        var first = world.Entities.Spawn(ProbeType.Create());
        var survivor = world.Entities.Spawn(ProbeType.Create());
        var last = world.Entities.Spawn(ProbeType.Create());
        last.Destroying = first.Destroy;

        last.Destroy();

        Assert.Same(survivor, Assert.Single(world.Entities));
        world.Destroy();
        Assert.False(survivor.IsInWorld);
    }

    [Fact]
    public void TickSkipsDestroyedPeersAndDefersNewMembersWithoutHidingThem()
    {
        var world = new ServerWorld([]);
        var entities = world.Entities;
        var first = entities.Spawn(ProbeType.Create());
        var second = entities.Spawn(ProbeType.Create());
        var next = ProbeType.Create();
        var calls = 0;
        var nextCalls = 0;
        next.ServerTick = () => nextCalls++;
        first.ServerTick = second.ServerTick = () =>
        {
            calls++;
            Assert.Throws<InvalidOperationException>(entities.TickServer);
            var id = second.NetworkId;
            second.Destroy();
            entities.Spawn(next);
            Assert.Equal(2, entities.Count);
            Assert.False(entities.TryGetEntity(id, out _));
            first.Destroy();
            Assert.Same(next, Assert.Single(entities));
        };

        entities.TickServer();
        Assert.Equal(1, calls);
        Assert.Equal(0, nextCalls);
        entities.TickServer();
        Assert.Equal(1, nextCalls);
        next.Destroy();
        Assert.Empty(entities);
    }

    [Fact]
    public void ServerCapturesAllPreviousPositionsBeforeTheFirstCallback()
    {
        var world = new ServerWorld([]);
        var first = world.Entities.Spawn(ProbeType.Create());
        var second = world.Entities.Spawn(ProbeType.Create());
        first.Position = second.Position = new(1, 2, 3);
        first.ServerTick = second.ServerTick = () =>
        {
            first.Position += Vector3D<double>.UnitY;
            second.Position += Vector3D<double>.UnitY;
        };

        world.Entities.TickServer();

        Assert.Equal(new Vector3D<double>(1, 2, 3), first.PreviousPosition);
        Assert.Equal(first.PreviousPosition, second.PreviousPosition);
        Assert.Equal(new Vector3D<double>(1, 4, 3), second.Position);
    }

    [Fact]
    public void ClientOnlyTicksReplicasAndPreservesInterpolationHistory()
    {
        var world = new ClientWorld();
        var entity = ProbeType.Create();
        Assert.Throws<InvalidOperationException>(() => world.Entities.Spawn(entity));
        world.Entities.Spawn(entity, 0);
        Assert.Throws<InvalidOperationException>(() => world.Entities.Spawn(ProbeType.Create(), 0));
        Assert.Throws<InvalidOperationException>(entity.Destroy);
        entity.Position = Vector3D<double>.UnitZ;
        entity.ClientTick = () => entity.Position += Vector3D<double>.UnitY;
        entity.ServerTick = () => throw new InvalidOperationException();
        var destroyed = false;
        entity.Destroying = () => destroyed = true;

        world.Entities.TickClient();

        Assert.Equal(new Vector3D<double>(0, 1, 1), entity.Position);
        Assert.Equal(Vector3D<double>.Zero, entity.PreviousPosition);
        world.Destroy();
        Assert.True(destroyed);
        Assert.False(entity.IsInWorld);
        Assert.Throws<InvalidOperationException>(() => world.Entities.Spawn(ProbeType.Create(), 0));
    }

    [Fact]
    public void NetworkIdsWrapAndSkipOccupiedIds()
    {
        var world = new ServerWorld([]);
        var entities = world.Entities;
        var first = entities.Spawn(ProbeType.Create());
        Assert.Equal(0u, first.NetworkId);
        typeof(EntityManager).GetField("_nextNetworkId", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(entities, uint.MaxValue);

        Assert.Equal(uint.MaxValue, entities.Spawn(ProbeType.Create()).NetworkId);
        Assert.Equal(1u, entities.Spawn(ProbeType.Create()).NetworkId);
        Assert.True(entities.TryGetEntity(0, out var original));
        Assert.Same(first, original);
    }

    [Fact]
    public void AnotherThreadCannotAccessAnAttachedEntity()
    {
        var world = new ServerWorld([]);
        var entity = world.Entities.Spawn(ProbeType.Create());
        Exception? error = null, read = null, write = null;
        var thread = new Thread(() =>
        {
            error = Record.Exception(() => _ = entity.IsInWorld);
            read = Record.Exception(() => _ = entity.Number);
            write = Record.Exception(() => entity.Label = "changed");
        });
        thread.Start();
        thread.Join();

        Assert.IsType<InvalidOperationException>(error);
        Assert.IsType<InvalidOperationException>(read);
        Assert.IsType<InvalidOperationException>(write);
        Assert.Equal("initial", entity.Label);
        Assert.False(entity.HasFieldChanges);
    }

    internal abstract partial class ProbeBase(EntityType type) : Entity(type)
    {
        private sealed class NumberDelta : ISyncedDeltaCodec<int>
        {
            public int Snapshot(int value) => value;

            public bool CanEncode(int start, int value) => (long)value - start is >= int.MinValue and <= int.MaxValue;

            public void WriteDelta(int start, int value, ref Writer writer) =>
                writer.WriteVarInt32ZigZag(value - start);

            public int ReadDelta(int start, ref Reader reader)
            {
                var value = (long)start + reader.ReadVarInt32ZigZag();
                if (value is < int.MinValue or > int.MaxValue)
                    throw new InvalidDataException("Number delta is out of range.");
                return (int)value;
            }
        }

        private static readonly SyncedField<ProbeBase, int> NumberField = new(
            static entity => entity.Number, static (entity, value) => entity.Number = value,
            NetworkCodecs.VarInt32, delta: new NumberDelta());

        internal static readonly SyncedField<ProbeBase, int> ExtraField = new(
            static entity => entity.Extra, static (entity, value) => entity.Extra = value,
            NetworkCodecs.VarInt32, delta: new NumberDelta());

        [Synced(nameof(NumberField))] internal partial int Number { get; set; } = 42;

        internal int Extra
        {
            get;
            set => SetSynced(ExtraField, ref field, value);
        }
    }

    internal sealed partial class ProbeEntity(EntityType type) : ProbeBase(type)
    {
        internal double InterpolationDistance { get; set; } = 32;
        public override double MaxInterpolationDistance => InterpolationDistance;

        private static readonly NetworkCodec<string> LabelCodec = NetworkCodecs.String(1024 * 1024);

        [Synced(nameof(LabelCodec))] internal partial string Label { get; set; } = "initial";

        internal (int Number, string Label) AtSpawn { get; private set; }
        internal Action? Spawning { get; set; }
        internal Action? Destroying { get; set; }
        internal Action? ServerTick { get; set; }
        internal Action? ClientTick { get; set; }

        protected override void OnSpawn()
        {
            AtSpawn = (Number, Label);
            Spawning?.Invoke();
        }

        protected override void OnDestroy() => Destroying?.Invoke();
        protected internal override void OnServerTick() => ServerTick?.Invoke();
        protected internal override void OnClientTick() => ClientTick?.Invoke();
    }
}
