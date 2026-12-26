using PanguEngine.Network.Serialization;
using PanguEngine.World.Blocks;
using PanguEngine.World.Chunking;

namespace PanguEngine.Network.Packets.Clientbound;

internal sealed record WorldUpdatePacket(
    long Tick,
    IReadOnlyList<uint> Removed,
    IReadOnlyList<EntitySpawn> Spawned,
    IReadOnlyList<EntityDelta> Deltas,
    IReadOnlyList<WorldUpdatePacket.BlockChange> Changes) : ClientboundPacket
{
    public override ClientboundPacketType Type => BuiltinPackets.WorldUpdate;

    internal override void Write(ref Writer writer)
    {
        writer.WriteInt64(Tick);
        writer.WriteCount(Removed.Count);
        foreach (var id in Removed)
            writer.WriteVarUInt32(id);
        PacketData.WriteSpawns(ref writer, Spawned);
        writer.WriteCount(Deltas.Count);
        foreach (var delta in Deltas)
        {
            writer.WriteVarUInt32(delta.NetworkId);
            writer.WriteVarUInt32(delta.Header);
            writer.WriteRawBytes(delta.Fields.Span);
        }

        writer.WriteCount(Changes.Count);
        foreach (var change in Changes)
        {
            PacketData.WritePosition(ref writer, change.Position);
            PacketData.WriteBlock(ref writer, change.State);
        }
    }

    internal static WorldUpdatePacket Read(ref Reader reader)
    {
        var tick = reader.ReadInt64();
        if (tick < 0)
            throw new InvalidDataException("Invalid simulation tick.");
        var ids = new HashSet<uint>();
        var removed = new uint[reader.ReadCount(reader.RemainingLength)];
        for (var i = 0; i < removed.Length; i++)
            removed[i] = PacketData.ReadEntityId(ref reader, ids);
        var spawned = PacketData.ReadSpawns(ref reader, ids);
        var deltas =
            new EntityDelta[reader.ReadCount(reader.RemainingLength / (PacketData.MinimumDeltaHeaderBytes + 1))];
        for (var i = 0; i < deltas.Length; i++)
        {
            var id = PacketData.ReadEntityId(ref reader, ids);
            var header = reader.ReadVarUInt32();
            var size = (int)(header >> 1);
            if (size == 0)
                throw new InvalidDataException("Empty entity delta.");
            deltas[i] = new EntityDelta(id, (header & 1) != 0, reader.ReadRawMemory(size));
        }

        var changes = new BlockChange[reader.ReadCount(reader.RemainingLength / PacketData.MinimumBlockChangeBytes)];
        for (var i = 0; i < changes.Length; i++)
            changes[i] = new BlockChange(PacketData.ReadPosition(ref reader), PacketData.ReadBlock(ref reader));
        return new WorldUpdatePacket(tick, removed, spawned, deltas, changes);
    }

    internal readonly record struct BlockChange(BlockPos Position, BlockState State);
}