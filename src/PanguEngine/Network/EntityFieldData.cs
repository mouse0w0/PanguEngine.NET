using PanguEngine.Network.Packets;
using PanguEngine.Network.Serialization;
using PanguEngine.Network.Synchronization;
using PanguEngine.World.Entities;

namespace PanguEngine.Network;

internal static class EntityFieldData
{
    internal static ReadOnlyMemory<byte> CaptureFull(Entity entity, Dictionary<uint, FieldSnapshot?[]>? joining,
        PacketBuffer buffer)
    {
        var offset = buffer.WrittenMemory.Length;
        var writer = new Writer(buffer);
        var starts = SyncedData.WriteFull(entity, ref writer, joining is not null);
        if (starts is not null)
            joining!.Add(entity.NetworkId, starts);
        return buffer.WrittenMemory.Slice(offset);
    }

    internal static EntityDelta? CaptureDelta(Entity entity, PacketBuffer? buffer = null,
        FieldSnapshot?[]? joining = null, ReadOnlySpan<int> pending = default, FieldCorrections? next = null)
    {
        buffer ??= new PacketBuffer(16);
        var offset = buffer.WrittenMemory.Length;
        var writer = new Writer(buffer);
        var correctionOffset = next?.Fields.Count ?? 0;
        var reset = SyncedData.WriteDelta(entity, ref writer, joining, pending, next?.Fields);
        next?.RecordRange(entity.NetworkId, correctionOffset);
        var data = buffer.WrittenMemory.Slice(offset);
        return data.IsEmpty ? null : new EntityDelta(entity.NetworkId, reset, data);
    }
}
