using PanguEngine.Maths;
using PanguEngine.Network.Serialization;
using PanguEngine.World.Interaction;

namespace PanguEngine.Network.Packets.Serverbound;

/// <summary>Absolute movement axes in the representation shared by local and remote connections.</summary>
internal readonly record struct PlayerMove(sbyte ForwardUnits, sbyte RightUnits)
{
    private static readonly FixedPointQuantizer Axis = new(sbyte.MaxValue);

    internal double Forward => (double)ForwardUnits / Axis.Scale;
    internal double Right => (double)RightUnits / Axis.Scale;

    internal static PlayerMove FromAxes(double forward, double right) =>
        new(checked((sbyte)Axis.QuantizeInt32(forward)), checked((sbyte)Axis.QuantizeInt32(right)));

    internal static PlayerMove Read(ref Reader reader)
    {
        var move = new PlayerMove(reader.ReadSByte(), reader.ReadSByte());
        if (move.ForwardUnits == sbyte.MinValue || move.RightUnits == sbyte.MinValue)
            throw new InvalidDataException("Invalid movement axes.");
        return move;
    }
}

/// <summary>Updates the supplied input groups before performing at most one interaction.</summary>
internal sealed record PlayerInputPacket(
    PlayerMove? Move = null,
    PlayerLook? Look = null,
    InteractionAction? Action = null) : ServerboundPacket
{
    [Flags]
    private enum Groups : byte
    {
        Move = 1,
        Look = 2,
        Interaction = 4
    }

    public override ServerboundPacketType Type => BuiltinPackets.PlayerInput;

    internal override void Write(ref Writer writer)
    {
        var flags = (Move.HasValue ? Groups.Move : 0) | (Look.HasValue ? Groups.Look : 0) |
                    (Action.HasValue ? Groups.Interaction : 0);
        writer.WriteByte((byte)flags);
        if (Move is { } move)
        {
            writer.WriteSByte(move.ForwardUnits);
            writer.WriteSByte(move.RightUnits);
        }

        if (Look is { } look)
            look.Write(ref writer);
        if (Action is { } action)
            writer.WriteByte((byte)action);
    }

    internal static PlayerInputPacket Read(ref Reader reader)
    {
        var flags = (Groups)reader.ReadByte();
        if (flags == 0 || (flags & ~(Groups.Move | Groups.Look | Groups.Interaction)) != 0)
            throw new InvalidDataException("Invalid player input flags.");

        PlayerMove? move = (flags & Groups.Move) != 0 ? PlayerMove.Read(ref reader) : null;
        PlayerLook? look = (flags & Groups.Look) != 0 ? PlayerLook.Read(ref reader) : null;
        InteractionAction? action = null;
        if ((flags & Groups.Interaction) != 0)
        {
            action = (InteractionAction)reader.ReadByte();
            if (action is not (InteractionAction.Attack or InteractionAction.Use or InteractionAction.Pick))
                throw new InvalidDataException("Invalid interaction action.");
        }

        return new(move, look, action);
    }
}