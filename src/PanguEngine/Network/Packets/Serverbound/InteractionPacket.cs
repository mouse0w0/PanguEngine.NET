using PanguEngine.Network.Serialization;
using PanguEngine.World.Interaction;

namespace PanguEngine.Network.Packets.Serverbound;

internal sealed record InteractionPacket(InteractionAction Action, double Yaw, double Pitch) : ServerboundPacket
{
    public override ServerboundPacketType Type => BuiltinPackets.Interaction;

    internal override void Write(ref Writer writer)
    {
        writer.WriteByte((byte)Action);
        writer.WriteDouble(Yaw);
        writer.WriteDouble(Pitch);
    }

    internal static InteractionPacket Read(ref Reader reader)
    {
        var packet =
            new InteractionPacket((InteractionAction)reader.ReadByte(), reader.ReadDouble(), reader.ReadDouble());
        if (packet.Action is not (InteractionAction.Attack or InteractionAction.Use or InteractionAction.Pick))
            throw new InvalidDataException("Invalid interaction action.");
        InputStatePacket.ValidateAngles(packet.Yaw, packet.Pitch);
        return packet;
    }
}