using PanguEngine.Network.Serialization;
using PanguEngine.World.Entities;

namespace PanguEngine.Network.Packets.Clientbound;

internal sealed record InitialWorldStatePacket(
    int WorldId,
    long Tick,
    double StepSeconds,
    int DayLengthTicks,
    TimeOnly TimeOfDay,
    bool IsPaused,
    uint TeleportId,
    EntitySpawn Player) : ClientboundPacket
{
    public override ClientboundPacketType Type => BuiltinPackets.InitialWorldState;

    internal override void Write(ref Writer writer)
    {
        writer.WriteInt32(WorldId);
        writer.WriteInt64(Tick);
        writer.WriteDouble(StepSeconds);
        writer.WriteInt32(DayLengthTicks);
        writer.WriteInt64(TimeOfDay.Ticks);
        writer.WriteBoolean(IsPaused);
        writer.WriteVarUInt32(TeleportId);
        PacketData.WriteSpawn(ref writer, Player);
    }

    internal static InitialWorldStatePacket Read(ref Reader reader)
    {
        var worldId = reader.ReadInt32();
        if (worldId < 0)
            throw new InvalidDataException("Invalid world identifier.");
        var tick = reader.ReadInt64();
        if (tick < 0)
            throw new InvalidDataException("Invalid simulation tick.");
        var step = reader.ReadDouble();
        if (!double.IsFinite(step) || step <= 0)
            throw new InvalidDataException("Invalid simulation step.");
        var dayLength = reader.ReadInt32();
        if (dayLength <= 0)
            throw new InvalidDataException("Invalid day length.");
        var time = PacketData.ReadTimeOfDay(ref reader);
        var paused = reader.ReadBoolean();
        var teleportId = reader.ReadVarUInt32();
        var player = PacketData.ReadSpawn(ref reader);
        if (player.Type.EntityClass != typeof(PlayerEntity))
            throw new InvalidDataException("The controlled entity must be a player.");
        return new(worldId, tick, step, dayLength, time, paused, teleportId, player);
    }
}