using PanguEngine.Client.World;
using PanguEngine.Network;
using PanguEngine.Network.Packets;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.Network.Serialization;
using PanguEngine.Network.Synchronization;
using PanguEngine.Registries;
using PanguEngine.Server.World;
using PanguEngine.World.Entities;
using PanguEngine.World.Items;
using Silk.NET.Maths;

namespace PanguEngine.Tests;

internal static partial class TestEntities
{
    internal sealed class EmptyEntity(EntityType type) : Entity(type);

    internal static readonly EntityType<EmptyEntity> EmptyType = new(static type => new EmptyEntity(type));
    internal static readonly EntityType<WideEntity> WideType = new(static type => new WideEntity(type));

    internal sealed partial class WideEntity(EntityType type) : Entity(type)
    {
        private sealed class ChannelDelta : ISyncedDeltaCodec<byte>
        {
            public byte Snapshot(byte value) => value;

            public bool CanEncode(byte start, byte value) => value / 2 - start / 2 is >= -4 and <= 3;

            public bool NeedsCorrection(byte start, byte value) => value % 2 != 0;

            public void WriteDelta(byte start, byte value, ref Writer writer) =>
                writer.WriteVarInt32ZigZag(value / 2 - start / 2);

            public byte ReadDelta(byte start, ref Reader reader) =>
                checked((byte)((start / 2 + reader.ReadVarInt32ZigZag()) * 2));
        }

        private static readonly ChannelDelta Delta = new();

        private static readonly SyncedField<WideEntity, byte> First = Channel(static e => e.Field3,
            static (e, v) => e.Field3 = v);

        private static readonly SyncedField<WideEntity, byte> Lower = Channel(static e => e.Field63,
            static (e, v) => e.Field63 = v);

        private static readonly SyncedField<WideEntity, byte> Upper = Channel(static e => e.Field64,
            static (e, v) => e.Field64 = v);

        private static SyncedField<WideEntity, byte>
            Channel(Func<WideEntity, byte> get, Action<WideEntity, byte> set) =>
            new(get, set, NetworkCodecs.Byte, delta: Delta);

        [Synced] private partial byte Field2 { get; set; }
        [Synced(nameof(First))] internal partial byte Field3 { get; set; }
        [Synced] private partial byte Field4 { get; set; }
        [Synced] private partial byte Field5 { get; set; }
        [Synced] private partial byte Field6 { get; set; }
        [Synced] private partial byte Field7 { get; set; }
        [Synced] private partial byte Field8 { get; set; }
        [Synced] private partial byte Field9 { get; set; }
        [Synced] private partial byte Field10 { get; set; }
        [Synced] private partial byte Field11 { get; set; }
        [Synced] private partial byte Field12 { get; set; }
        [Synced] private partial byte Field13 { get; set; }
        [Synced] private partial byte Field14 { get; set; }
        [Synced] private partial byte Field15 { get; set; }
        [Synced] private partial byte Field16 { get; set; }
        [Synced] private partial byte Field17 { get; set; }
        [Synced] private partial byte Field18 { get; set; }
        [Synced] private partial byte Field19 { get; set; }
        [Synced] private partial byte Field20 { get; set; }
        [Synced] private partial byte Field21 { get; set; }
        [Synced] private partial byte Field22 { get; set; }
        [Synced] private partial byte Field23 { get; set; }
        [Synced] private partial byte Field24 { get; set; }
        [Synced] private partial byte Field25 { get; set; }
        [Synced] private partial byte Field26 { get; set; }
        [Synced] private partial byte Field27 { get; set; }
        [Synced] private partial byte Field28 { get; set; }
        [Synced] private partial byte Field29 { get; set; }
        [Synced] private partial byte Field30 { get; set; }
        [Synced] private partial byte Field31 { get; set; }
        [Synced] private partial byte Field32 { get; set; }
        [Synced] private partial byte Field33 { get; set; }
        [Synced] private partial byte Field34 { get; set; }
        [Synced] private partial byte Field35 { get; set; }
        [Synced] private partial byte Field36 { get; set; }
        [Synced] private partial byte Field37 { get; set; }
        [Synced] private partial byte Field38 { get; set; }
        [Synced] private partial byte Field39 { get; set; }
        [Synced] private partial byte Field40 { get; set; }
        [Synced] private partial byte Field41 { get; set; }
        [Synced] private partial byte Field42 { get; set; }
        [Synced] private partial byte Field43 { get; set; }
        [Synced] private partial byte Field44 { get; set; }
        [Synced] private partial byte Field45 { get; set; }
        [Synced] private partial byte Field46 { get; set; }
        [Synced] private partial byte Field47 { get; set; }
        [Synced] private partial byte Field48 { get; set; }
        [Synced] private partial byte Field49 { get; set; }
        [Synced] private partial byte Field50 { get; set; }
        [Synced] private partial byte Field51 { get; set; }
        [Synced] private partial byte Field52 { get; set; }
        [Synced] private partial byte Field53 { get; set; }
        [Synced] private partial byte Field54 { get; set; }
        [Synced] private partial byte Field55 { get; set; }
        [Synced] private partial byte Field56 { get; set; }
        [Synced] private partial byte Field57 { get; set; }
        [Synced] private partial byte Field58 { get; set; }
        [Synced] private partial byte Field59 { get; set; }
        [Synced] private partial byte Field60 { get; set; }
        [Synced] private partial byte Field61 { get; set; }
        [Synced] private partial byte Field62 { get; set; }
        [Synced(nameof(Lower))] internal partial byte Field63 { get; set; }
        [Synced(nameof(Upper))] internal partial byte Field64 { get; set; }
    }

    internal static ServerWorld CreateWorld(int id = 0) =>
        new(id, ResourceKey.Create("test", $"world_{id}"), 28_800, new TimeOnly(8, 0));

    internal static EntitySpawn Player(uint id, Vector3D<double> position = default, double yaw = 0,
        double pitch = 0, Item? heldItem = null)
    {
        var player = BuiltinEntityTypes.Player.Create();
        player.Position = position;
        player.Yaw = yaw;
        player.Pitch = pitch;
        if (heldItem is not null)
            player.HeldItem = heldItem;
        return EntitySpawn.Capture(player) with { NetworkId = id };
    }

    internal static EntityDelta ChangePlayer(uint id, Action<PlayerEntity> change, Vector3D<double> start = default)
    {
        var world = CreateWorld();
        var player = BuiltinEntityTypes.Player.Create();
        player.Position = start;
        world.Entities.Spawn(player);
        change(player);
        var delta = EntityFieldData.CaptureDelta(player);
        world.Destroy();
        return (delta ?? throw new InvalidOperationException("Expected a player change.")) with { NetworkId = id };
    }

    internal static InitialWorldStatePacket Initial(EntitySpawn player, int worldId = 0, long tick = 0,
        uint teleportId = 0) =>
        new(worldId, tick, 0.05, 28_800, new TimeOnly(8, 0), false, teleportId, player);

    internal static ClientWorld Open(InitialWorldStatePacket initial) =>
        new(initial, ClientWorld.DecodeInitialPlayer(initial), 0);
}