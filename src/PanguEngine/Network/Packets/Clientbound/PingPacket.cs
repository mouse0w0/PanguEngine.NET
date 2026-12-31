using PanguEngine.Network.Serialization;

namespace PanguEngine.Network.Packets.Clientbound;

/// <summary>Requests an immediate echo of the server's probe identifier.</summary>
internal sealed record PingPacket(long Id) : ClientboundPacket
{
    public override ClientboundPacketType Type => BuiltinPackets.Ping;

    internal override void Write(ref Writer writer) => writer.WriteInt64(Id);

    internal static PingPacket Read(ref Reader reader) => new(reader.ReadInt64());
}