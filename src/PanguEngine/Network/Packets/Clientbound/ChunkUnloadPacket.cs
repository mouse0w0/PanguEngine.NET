using PanguEngine.Network.Serialization;
using PanguEngine.World.Chunking;

namespace PanguEngine.Network.Packets.Clientbound;

internal sealed record ChunkUnloadPacket(IReadOnlyList<ChunkPos> Positions) : ClientboundPacket
{
    public override ClientboundPacketType Type => BuiltinPackets.ChunkUnload;

    internal override void Write(ref Writer writer)
    {
        writer.WriteCount(Positions.Count);
        foreach (var position in Positions)
        {
            writer.WriteInt32(position.X);
            writer.WriteInt32(position.Y);
            writer.WriteInt32(position.Z);
        }
    }

    internal static ChunkUnloadPacket Read(ref Reader reader)
    {
        var positions = new ChunkPos[reader.ReadCount(reader.RemainingLength / 12)];
        for (var i = 0; i < positions.Length; i++)
            positions[i] = new ChunkPos(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32());
        return new ChunkUnloadPacket(positions);
    }
}