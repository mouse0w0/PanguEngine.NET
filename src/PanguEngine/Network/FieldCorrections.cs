using System.Runtime.InteropServices;

namespace PanguEngine.Network;

internal sealed class FieldCorrections
{
    private readonly Dictionary<uint, (int Offset, int Count)> _ranges = [];
    internal List<int> Fields { get; } = [];
    internal bool IsEmpty => _ranges.Count == 0;

    internal ReadOnlySpan<int> GetFields(uint id) => _ranges.TryGetValue(id, out var range)
        ? CollectionsMarshal.AsSpan(Fields).Slice(range.Offset, range.Count)
        : [];

    internal void RecordRange(uint id, int offset)
    {
        if (Fields.Count != offset)
            _ranges.Add(id, (offset, Fields.Count - offset));
    }

    internal void Remove(uint id, int index)
    {
        if (!_ranges.TryGetValue(id, out var range))
            return;
        var fields = CollectionsMarshal.AsSpan(Fields).Slice(range.Offset, range.Count);
        var i = 0;
        while (i < fields.Length && fields[i] < index)
            i++;
        if (i == fields.Length || fields[i] != index)
            return;
        if (range.Count == 1)
        {
            _ranges.Remove(id);
            return;
        }

        fields[..i].CopyTo(fields[1..]);
        _ranges[id] = (range.Offset + 1, range.Count - 1);
    }

    internal void Clear()
    {
        _ranges.Clear();
        Fields.Clear();
    }
}