using PanguEngine.Maths;
using PanguEngine.Network.Serialization;
using Silk.NET.Maths;

namespace PanguEngine.Network.Packets.Clientbound;

internal sealed record EntityTeleportPacket(
    uint NetworkId,
    Vector3D<double> Position,
    PlayerLook? Look = null,
    uint TeleportId = 0) : ClientboundPacket
{
    public override ClientboundPacketType Type => BuiltinPackets.EntityTeleport;

    internal override void Write(ref Writer writer)
    {
        writer.WriteVarUInt32(NetworkId);
        NetworkCodecs.Vector3Double.Encode(ref writer, Position);
        writer.WriteBoolean(Look.HasValue);
        if (Look is { } look)
        {
            look.Write(ref writer);
            writer.WriteVarUInt32(TeleportId);
        }
    }

    internal static EntityTeleportPacket Read(ref Reader reader)
    {
        var networkId = reader.ReadVarUInt32();
        var position = NetworkCodecs.Vector3Double.Decode(ref reader);
        if (!VectorMath.IsFinite(position))
            throw new InvalidDataException("Invalid teleport position.");
        return reader.ReadBoolean()
            ? new(networkId, position, PlayerLook.Read(ref reader), reader.ReadVarUInt32())
            : new(networkId, position);
    }
}