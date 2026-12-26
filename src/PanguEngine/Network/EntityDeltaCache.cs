using System.Runtime.InteropServices;
using PanguEngine.Network.Packets;
using PanguEngine.World.Entities;

namespace PanguEngine.Network;

internal sealed class EntityDeltaCache
{
    private readonly record struct Entry(int Previous, int Offset, int PendingCount, int NextCount, EntityDelta? Delta);

    private readonly Dictionary<uint, int> _heads = [];
    private readonly List<Entry> _entries = [];
    private readonly List<int> _fields = [];

    internal EntityDelta? Capture(Entity entity, ReadOnlySpan<int> pending, FieldCorrections next,
        ref PacketBuffer? buffer)
    {
        var id = entity.NetworkId;
        var offset = next.Fields.Count;
        var head = _heads.TryGetValue(id, out var index) ? index : -1;
        for (var i = head; i >= 0;)
        {
            var entry = _entries[i];
            var fields = CollectionsMarshal.AsSpan(_fields);
            if (pending.SequenceEqual(fields.Slice(entry.Offset, entry.PendingCount)))
            {
                foreach (var field in fields.Slice(entry.Offset + entry.PendingCount, entry.NextCount))
                    next.Fields.Add(field);
                next.RecordRange(id, offset);
                return entry.Delta;
            }

            i = entry.Previous;
        }

        var delta = EntityFieldData.CaptureDelta(entity, buffer ??= new(64), pending: pending, next: next);
        var corrections = CollectionsMarshal.AsSpan(next.Fields)[offset..];
        _heads[id] = _entries.Count;
        _entries.Add(new Entry(head, _fields.Count, pending.Length, corrections.Length, delta));
        foreach (var field in pending)
            _fields.Add(field);
        foreach (var field in corrections)
            _fields.Add(field);
        return delta;
    }

    internal void Clear()
    {
        _heads.Clear();
        _entries.Clear();
        _fields.Clear();
    }
}