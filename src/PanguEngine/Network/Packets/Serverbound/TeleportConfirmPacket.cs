using PanguEngine.Network.Serialization;

namespace PanguEngine.Network.Packets.Serverbound;

internal sealed record TeleportConfirmPacket(uint TeleportId) : ServerboundPacket
{
    public override ServerboundPacketType Type => BuiltinPackets.TeleportConfirm;

    internal override void Write(ref Writer writer) => writer.WriteVarUInt32(TeleportId);

    internal static TeleportConfirmPacket Read(ref Reader reader) => new(reader.ReadVarUInt32());
}