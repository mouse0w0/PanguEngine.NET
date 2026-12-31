using PanguEngine.Network.Serialization;
using PanguEngine.Server;

namespace PanguEngine.Network.Packets.Clientbound;

/// <summary>Introduces all online players on login and only new players thereafter.</summary>
internal sealed record PlayerListAddPacket(IReadOnlyList<PlayerInfo> Players) : ClientboundPacket
{
    public override ClientboundPacketType Type => BuiltinPackets.PlayerListAdd;

    internal override void Write(ref Writer writer)
    {
        writer.WriteCount(Players.Count);
        foreach (var player in Players)
        {
            writer.WriteVarUInt32(player.NetworkId);
            writer.WriteString(player.Username);
            PacketData.WritePing(ref writer, player.Ping);
        }
    }

    internal static PlayerListAddPacket Read(ref Reader reader)
    {
        var players = new PlayerInfo[PacketData.ReadPlayerCount(ref reader)];
        var ids = new HashSet<uint>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < players.Length; i++)
        {
            var id = PacketData.ReadPlayerId(ref reader, ids);
            var username = reader.ReadString(PlayerNames.MaxLength);
            PlayerNames.Validate(username);
            if (!names.Add(username))
                throw new InvalidDataException("Duplicate online player name.");
            players[i] = new PlayerInfo(id, username, PacketData.ReadPing(ref reader));
        }

        return new PlayerListAddPacket(players);
    }
}