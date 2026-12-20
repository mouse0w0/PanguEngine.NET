using PanguEngine.Network.Serialization;
using Silk.NET.Maths;

namespace PanguEngine.Network.Packets.Clientbound;

internal sealed record EntityTeleportPacket(uint NetworkId, Vector3D<double> Position) : ClientboundPacket
{
    public override ClientboundPacketType Type => BuiltinPackets.EntityTeleport;

    internal override void Write(ref Writer writer)
    {
        writer.WriteVarUInt32(NetworkId);
        writer.WriteDouble(Position.X);
        writer.WriteDouble(Position.Y);
        writer.WriteDouble(Position.Z);
    }

    internal static EntityTeleportPacket Read(ref Reader reader)
    {
        var networkId = reader.ReadVarUInt32();
        var position = new Vector3D<double>(reader.ReadDouble(), reader.ReadDouble(), reader.ReadDouble());
        if (!double.IsFinite(position.X) || !double.IsFinite(position.Y) || !double.IsFinite(position.Z))
            throw new InvalidDataException("Invalid teleport position.");
        return new(networkId, position);
    }
}
