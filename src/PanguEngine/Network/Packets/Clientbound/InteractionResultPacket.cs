using PanguEngine.Network.Serialization;
using PanguEngine.World.Interaction;

namespace PanguEngine.Network.Packets.Clientbound;

/// <summary>Carries the authoritative outcome of one interaction to its requester.</summary>
/// <param name="Action">The requested action.</param>
/// <param name="Result">The outcome of the requested action.</param>
internal sealed record InteractionResultPacket(InteractionAction Action, InteractionResult Result) : ClientboundPacket
{
    public override ClientboundPacketType Type => BuiltinPackets.InteractionResult;

    internal override void Write(ref Writer writer)
    {
        writer.WriteByte((byte)Action);
        writer.WriteByte((byte)Result.Status);
        writer.WriteBoolean(Result.Position.HasValue);
        if (Result.Position is { } position)
            PacketData.WritePosition(ref writer, position);
    }

    internal static InteractionResultPacket Read(ref Reader reader)
    {
        var action = (InteractionAction)reader.ReadByte();
        var status = (InteractionStatus)reader.ReadByte();
        if (action is not (InteractionAction.Attack or InteractionAction.Use or InteractionAction.Pick) ||
            status is not (InteractionStatus.Success or InteractionStatus.NoHit or InteractionStatus.Occupied
                or InteractionStatus.NoItem or InteractionStatus.NoEffect))
            throw new InvalidDataException("Invalid interaction result.");
        return new(action, new InteractionResult(status,
            reader.ReadBoolean() ? PacketData.ReadPosition(ref reader) : null));
    }
}