using PanguEngine.Network.Serialization;
using PanguEngine.World.Interaction;

namespace PanguEngine.Network.Packets.Clientbound;

/// <summary>Carries the authoritative outcome of one block interaction to its requester.</summary>
/// <param name="Result">The outcome of the requested operation.</param>
internal sealed record BlockInteractionResultPacket(InteractionResult Result) : ClientboundPacket
{
    public override ClientboundPacketType Type => BuiltinPackets.BlockInteractionResult;

    internal override void Write(ref Writer writer)
    {
        writer.WriteByte((byte)Result.Operation);
        writer.WriteByte((byte)Result.Status);
        PacketData.WritePosition(ref writer, Result.Position);
    }

    internal static BlockInteractionResultPacket Read(ref Reader reader)
    {
        var operation = (BlockOperation)reader.ReadByte();
        var status = (InteractionStatus)reader.ReadByte();
        if (operation is not (BlockOperation.Break or BlockOperation.Place) ||
            status is not (InteractionStatus.Success or InteractionStatus.NoHit or InteractionStatus.Occupied))
            throw new InvalidDataException("Invalid interaction result.");
        return new(new InteractionResult(operation, status, PacketData.ReadPosition(ref reader)));
    }
}