using PanguEngine.Network.Serialization;
using PanguEngine.World.Entities;

namespace PanguEngine.Network.Packets.Clientbound;

internal sealed record InitialWorldStatePacket(
    long Tick,
    uint PlayerNetworkId,
    double StepSeconds,
    IReadOnlyList<EntitySpawn> Entities) : ClientboundPacket
{
    public override ClientboundPacketType Type => BuiltinPackets.InitialWorldState;

    internal override void Write(ref Writer writer)
    {
        writer.WriteInt64(Tick);
        writer.WriteVarUInt32(PlayerNetworkId);
        writer.WriteDouble(StepSeconds);
        PacketData.WriteSpawns(ref writer, Entities);
    }

    internal static InitialWorldStatePacket Read(ref Reader reader)
    {
        var tick = reader.ReadInt64();
        var playerNetworkId = reader.ReadVarUInt32();
        var step = reader.ReadDouble();
        if (tick < 0 || !double.IsFinite(step) || step <= 0)
            throw new InvalidDataException("Invalid initial world metadata.");
        var entities = PacketData.ReadSpawns(ref reader, []);
        if (!entities.Any(entity =>
                entity.NetworkId == playerNetworkId && entity.Type.EntityClass == typeof(PlayerEntity)))
            throw new InvalidDataException("The controlled player is missing from the initial world.");
        return new InitialWorldStatePacket(tick, playerNetworkId, step, entities);
    }
}