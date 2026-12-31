using PanguEngine.Network.Serialization;

namespace PanguEngine.Network.Packets.Clientbound;

/// <summary>Removes players who have left the server.</summary>
internal sealed record PlayerListRemovePacket(IReadOnlyList<uint> NetworkIds) : ClientboundPacket
{
    public override ClientboundPacketType Type => BuiltinPackets.PlayerListRemove;

    internal override void Write(ref Writer writer)
    {
        writer.WriteCount(NetworkIds.Count);
        foreach (var id in NetworkIds)
            writer.WriteVarUInt32(id);
    }

    internal static PlayerListRemovePacket Read(ref Reader reader)
    {
        var networkIds = new uint[PacketData.ReadPlayerCount(ref reader)];
        var ids = new HashSet<uint>();
        for (var i = 0; i < networkIds.Length; i++)
            networkIds[i] = PacketData.ReadPlayerId(ref reader, ids);

        return new PlayerListRemovePacket(networkIds);
    }
}