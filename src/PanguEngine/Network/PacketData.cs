using PanguEngine.Network.Packets;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.Network.Serialization;
using PanguEngine.Registries;
using PanguEngine.World.Blocks;
using PanguEngine.World.Chunking;
using PanguEngine.World.Entities;

namespace PanguEngine.Network;

using static Writer;

internal static class PacketData
{
    internal const int MinimumSpawnHeaderBytes = 3;
    internal const int MinimumDeltaHeaderBytes = 2;
    private const int MinimumSpawnBytes = MinimumSpawnHeaderBytes + 3 * sizeof(double) + 1;
    private const int BlockPositionBytes = 3 * sizeof(int);
    internal const int MinimumBlockChangeBytes = BlockPositionBytes + 1;

    internal static long GetWorldFrameSize(ClientboundPacket packet)
    {
        long size = VarUIntBytes((uint)BuiltinIdTables.ClientboundPacket.GetId(packet.Type)) + sizeof(long);
        if (packet is InitialWorldStatePacket initial)
            return size + sizeof(int) + sizeof(double) + sizeof(int) + sizeof(long) + sizeof(byte) +
                   VarUIntBytes(initial.TeleportId) + SpawnBytes(initial.Player);

        var update = (WorldUpdatePacket)packet;
        size += VarUIntBytes((uint)update.Removed.Count);
        foreach (var removed in update.Removed)
            size += VarUIntBytes(removed);

        size += SpawnBytes(update.Spawned) + VarUIntBytes((uint)update.Deltas.Count);
        foreach (var delta in update.Deltas)
        {
            size += VarUIntBytes(delta.NetworkId) + VarUIntBytes(delta.Header);
            size += delta.Fields.Length;
        }

        size += VarUIntBytes((uint)update.Changes.Count);
        foreach (var change in update.Changes)
            size += BlockPositionBytes + VarUIntBytes((uint)BlockStateIds.GetId(change.State));

        return size;
    }

    private static long SpawnBytes(IReadOnlyList<EntitySpawn> spawns)
    {
        long size = VarUIntBytes((uint)spawns.Count);
        foreach (var spawn in spawns)
            size += SpawnBytes(spawn);

        return size;
    }

    private static long SpawnBytes(EntitySpawn spawn) =>
        (long)VarUIntBytes(spawn.NetworkId) + VarUIntBytes((uint)BuiltinIdTables.EntityType.GetId(spawn.Type)) +
        VarUIntBytes((uint)spawn.Fields.Length) + spawn.Fields.Length;

    internal static string ReadString(ref Reader reader) => reader.ReadString(reader.RemainingLength);

    internal static TimeOnly ReadTimeOfDay(ref Reader reader)
    {
        var ticks = reader.ReadInt64();
        if (ticks is < 0 or >= TimeSpan.TicksPerDay)
            throw new InvalidDataException("Invalid time of day.");
        return new TimeOnly(ticks);
    }

    internal static ResourceKey ReadKey(ref Reader reader)
    {
        var text = ReadString(ref reader);
        return ResourceKey.TryParse(text, out var key) ? key : throw new InvalidDataException("Invalid resource key.");
    }

    internal static int ReadPlayerCount(ref Reader reader)
    {
        var count = reader.ReadCount(NetworkLimits.MaxConnections);
        if (count == 0)
            throw new InvalidDataException("Empty player list update.");
        return count;
    }

    internal static uint ReadPlayerId(ref Reader reader, HashSet<uint> ids)
    {
        var id = reader.ReadVarUInt32();
        if (!ids.Add(id))
            throw new InvalidDataException("Duplicate player network identifier.");
        return id;
    }

    internal static void WritePing(ref Writer writer, TimeSpan? ping) =>
        writer.WriteUInt16(ping is { } measured ? (ushort)measured.TotalMilliseconds : ushort.MaxValue);

    internal static TimeSpan? ReadPing(ref Reader reader)
    {
        var milliseconds = reader.ReadUInt16();
        if (milliseconds == ushort.MaxValue)
            return null;
        if (milliseconds >= NetworkLimits.FrameTimeout.TotalMilliseconds)
            throw new InvalidDataException("Invalid player round-trip time.");
        return TimeSpan.FromMilliseconds(milliseconds);
    }

    internal static void WriteSpawns(ref Writer writer, IReadOnlyList<EntitySpawn> spawns)
    {
        writer.WriteCount(spawns.Count);
        foreach (var spawn in spawns)
            WriteSpawn(ref writer, spawn);
    }

    internal static void WriteSpawn(ref Writer writer, EntitySpawn spawn)
    {
        writer.WriteVarUInt32(spawn.NetworkId);
        EntityType.NetworkCodec.Encode(ref writer, spawn.Type);
        writer.WriteBytes(spawn.Fields.Span);
    }

    internal static uint ReadEntityId(ref Reader reader, HashSet<uint> ids)
    {
        var id = reader.ReadVarUInt32();
        if (!ids.Add(id))
            throw new InvalidDataException("Duplicate entity network identifier.");
        return id;
    }

    internal static EntitySpawn[] ReadSpawns(ref Reader reader, HashSet<uint> ids)
    {
        var spawns = new EntitySpawn[reader.ReadCount(reader.RemainingLength / MinimumSpawnBytes)];
        for (var i = 0; i < spawns.Length; i++)
            spawns[i] = ReadSpawn(ref reader, ids);

        return spawns;
    }

    internal static EntitySpawn ReadSpawn(ref Reader reader, HashSet<uint>? ids = null)
    {
        var id = ids is null ? reader.ReadVarUInt32() : ReadEntityId(ref reader, ids);
        var type = EntityType.NetworkCodec.Decode(ref reader);
        var size = reader.ReadCount(reader.RemainingLength);
        return new EntitySpawn(id, type, reader.ReadRawMemory(size));
    }

    internal static void WritePosition(ref Writer writer, BlockPos position)
    {
        writer.WriteInt32(position.X);
        writer.WriteInt32(position.Y);
        writer.WriteInt32(position.Z);
    }

    internal static BlockPos ReadPosition(ref Reader reader) =>
        new(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32());

    internal static void WriteBlock(ref Writer writer, BlockState state) =>
        writer.WriteCount(BlockStateIds.GetId(state));

    internal static BlockState ReadBlock(ref Reader reader) => BlockStateIds.Get(reader.ReadCount(int.MaxValue));
}