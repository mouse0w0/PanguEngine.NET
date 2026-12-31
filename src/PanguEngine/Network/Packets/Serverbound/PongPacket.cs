using PanguEngine.Network.Serialization;

namespace PanguEngine.Network.Packets.Serverbound;

/// <summary>Echoes a probe identifier on the same TCP connection.</summary>
internal sealed record PongPacket(long Id) : ServerboundPacket
{
    public override ServerboundPacketType Type => BuiltinPackets.Pong;

    internal override void Write(ref Writer writer) => writer.WriteInt64(Id);

    internal static PongPacket Read(ref Reader reader) => new(reader.ReadInt64());
}