using PanguEngine.Network.Serialization;
using PanguEngine.World.Blocks;
using PanguEngine.World.Chunking;

namespace PanguEngine.Network.Packets.Clientbound;

internal sealed record WorldUpdatePacket(
    long Tick,
    IReadOnlyList<PlayerState> Players,
    IReadOnlyList<WorldUpdatePacket.BlockChange> Changes) : ClientboundPacket
{
    public override ClientboundPacketType Type => BuiltinPackets.WorldUpdate;

    internal override void Write(ref Writer writer)
    {
        writer.WriteInt64(Tick);
        PacketData.WritePlayers(ref writer, Players);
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
        var players = PacketData.ReadPlayers(ref reader);
        var changes = new BlockChange[reader.ReadCount(reader.RemainingLength / 13)];
        for (var i = 0; i < changes.Length; i++)
            changes[i] = new BlockChange(PacketData.ReadPosition(ref reader), PacketData.ReadBlock(ref reader));
        if (tick < 0)
            throw new InvalidDataException("Invalid simulation tick.");
        return new WorldUpdatePacket(tick, players, changes);
    }

    internal readonly record struct BlockChange(BlockPos Position, BlockState State);
}