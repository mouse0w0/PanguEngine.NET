using PanguEngine.Network.Synchronization;
using PanguEngine.World.Entities;

namespace PanguEngine.Network.Packets;

internal readonly record struct EntitySpawn(uint NetworkId, EntityType Type, ReadOnlyMemory<byte> Fields)
{
    internal static EntitySpawn Capture(Entity entity, Dictionary<uint, FieldSnapshot?[]>? joining = null,
        PacketBuffer? buffer = null)
    {
        var fields = EntityFieldData.CaptureFull(entity, joining, buffer ?? new PacketBuffer(64));
        return new EntitySpawn(entity.NetworkId, entity.Type, fields);
    }
}