using PanguEngine.Network.Serialization;

namespace PanguEngine.Network.Synchronization;

/// <summary>Encodes and applies the synchronized fields of a single object.</summary>
internal static class SyncedData
{
    /// <summary>Writes all fields in layout order, optionally retaining baselines for changes already in progress.</summary>
    /// <returns>The retained baselines, or <see langword="null"/> when none are needed.</returns>
    internal static FieldSnapshot?[]? WriteFull(SyncedObject owner, ref Writer writer, bool rememberChanges = false)
    {
        var fields = owner.GetSyncedFields();
        FieldSnapshot?[]? starts = null;
        for (var i = 0; i < fields.Length; i++)
        {
            var remember = rememberChanges && owner.ChangedFields?[i] == true;
            if (fields[i].WriteFull(owner, remember, ref writer) is { } snapshot)
            {
                starts ??= new FieldSnapshot?[fields.Length];
                starts[i] = snapshot;
            }
        }
        return starts;
    }

    /// <summary>Writes changes and pending corrections, appending the next correction indices in wire order.</summary>
    /// <returns>Whether a field requested a reset with its full value.</returns>
    internal static bool WriteDelta(SyncedObject owner, ref Writer writer, FieldSnapshot?[]? joining = null,
        ReadOnlySpan<int> pending = default, List<int>? next = null)
    {
        var fields = owner.GetSyncedFields();
        if (!owner.HasFieldChanges)
        {
            foreach (var index in pending)
                fields[index].WriteChange(owner, null, pendingCorrection: true, fromInitial: false, ref writer);
            return false;
        }

        var changedFields = owner.ChangedFields!;
        var reset = false;
        for (var i = 0; i < fields.Length; i++)
        {
            var pendingCorrection = !pending.IsEmpty && pending[0] == i;
            if (pendingCorrection)
                pending = pending[1..];
            var changed = changedFields[i];
            if (!changed && !pendingCorrection)
                continue;

            var initial = joining?[i];
            var start = changed ? initial ?? owner.Snapshots?[i] : null;
            var result = fields[i].WriteChange(owner, start, pendingCorrection, initial is not null, ref writer);
            if (result == DeltaWriteResult.UseFullValueAndReset)
                reset = true;
            else if (result == DeltaWriteResult.WrittenWithCorrection)
                next?.Add(i);
        }
        return reset;
    }

    internal static void ApplyFull(SyncedObject owner, ReadOnlySpan<byte> data)
    {
        var reader = new Reader(data);
        foreach (var field in owner.GetSyncedFields())
            field.Apply(owner, false, ref reader);
        if (reader.RemainingLength != 0)
            throw new ConnectionClosedException("Unexpected data after the synchronized fields.");
    }

    /// <summary>Applies ordered changes and runs the optional action immediately after the required full value.</summary>
    internal static void ApplyDelta<TOwner>(TOwner owner, ReadOnlySpan<byte> data,
        (SyncedField Field, Action<TOwner> AfterApply)? requiredFull = null) where TOwner : SyncedObject
    {
        if (data.IsEmpty)
            throw new ConnectionClosedException("Empty synchronized field delta.");
        var reader = new Reader(data);
        var fields = owner.GetSyncedFields();
        var previous = -1;
        while (reader.RemainingLength != 0)
        {
            uint tag;
            try
            {
                tag = reader.ReadVarUInt32();
            }
            catch (Exception error) when (error is InvalidDataException or EndOfStreamException)
            {
                throw new ConnectionClosedException(error.Message);
            }
            var index = (int)(tag >> 1);
            if (index <= previous || index >= fields.Length)
                throw new ConnectionClosedException("Invalid synchronized field identifier.");
            var field = fields[index];
            var relative = (tag & 1) != 0;
            if (requiredFull is { } required && index >= required.Field.Index)
            {
                if (!ReferenceEquals(field, required.Field) || relative)
                    throw new ConnectionClosedException("Missing required full field value.");
                field.Apply(owner, false, ref reader);
                required.AfterApply(owner);
                requiredFull = null;
            }
            else
                field.Apply(owner, relative, ref reader);
            previous = index;
        }
        if (requiredFull is not null)
            throw new ConnectionClosedException("Missing required full field value.");
    }
}
