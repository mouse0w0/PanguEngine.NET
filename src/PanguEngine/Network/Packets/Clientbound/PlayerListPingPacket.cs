using PanguEngine.Network.Serialization;

namespace PanguEngine.Network.Packets.Clientbound;

internal readonly record struct PlayerPing(uint NetworkId, TimeSpan? Ping);

/// <summary>Reports the current round-trip times of all online players.</summary>
internal sealed record PlayerListPingPacket(IReadOnlyList<PlayerPing> Pings) : ClientboundPacket
{
    public override ClientboundPacketType Type => BuiltinPackets.PlayerListPing;

    internal override void Write(ref Writer writer)
    {
        writer.WriteCount(Pings.Count);
        foreach (var ping in Pings)
        {
            writer.WriteVarUInt32(ping.NetworkId);
            PacketData.WritePing(ref writer, ping.Ping);
        }
    }

    internal static PlayerListPingPacket Read(ref Reader reader)
    {
        var pings = new PlayerPing[PacketData.ReadPlayerCount(ref reader)];
        var ids = new HashSet<uint>();
        for (var i = 0; i < pings.Length; i++)
        {
            var id = PacketData.ReadPlayerId(ref reader, ids);
            pings[i] = new PlayerPing(id, PacketData.ReadPing(ref reader));
        }

        return new PlayerListPingPacket(pings);
    }
}