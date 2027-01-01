using PanguEngine.Network.Serialization;

namespace PanguEngine.Network.Packets.Clientbound;

internal enum WorldTimeAction : byte
{
    Synchronize,
    Set,
    Pause,
    Resume
}

internal sealed record WorldTimePacket(TimeOnly TimeOfDay, WorldTimeAction Action) : ClientboundPacket
{
    public override ClientboundPacketType Type => BuiltinPackets.WorldTime;

    internal override void Write(ref Writer writer)
    {
        writer.WriteInt64(TimeOfDay.Ticks);
        writer.WriteByte((byte)Action);
    }

    internal static WorldTimePacket Read(ref Reader reader)
    {
        var time = PacketData.ReadTimeOfDay(ref reader);
        var action = reader.ReadByte();
        if (action > (byte)WorldTimeAction.Resume)
            throw new InvalidDataException("Invalid world time action.");
        return new(time, (WorldTimeAction)action);
    }
}