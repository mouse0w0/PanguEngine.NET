using System.Text;
using PanguEngine.Network.Serialization;

namespace PanguEngine.Network.Synchronization;

internal abstract class FieldSnapshot
{
    internal abstract void Clear();
}

internal sealed class FieldSnapshot<TValue> : FieldSnapshot
{
    internal TValue Value = default!;

    internal override void Clear() => Value = default!;
}

internal enum DeltaWriteResult
{
    UseFullValue,
    UseFullValueAndReset,
    Omitted,
    Written,
    WrittenWithCorrection
}

internal abstract class FieldDeltaCodec<TOwner, TValue> where TOwner : SyncedObject
{
    internal virtual TValue Snapshot(TValue value) => value;
    internal abstract DeltaWriteResult WriteDelta(TOwner owner, uint tag, TValue start, TValue value,
        bool unchanged, ref Writer writer);
    internal abstract TValue ReadDelta(TValue start, ref Reader reader);
}

internal sealed class CustomDeltaCodec<TOwner, TValue>(ISyncedDeltaCodec<TValue> codec)
    : FieldDeltaCodec<TOwner, TValue> where TOwner : SyncedObject
{
    internal override TValue Snapshot(TValue value) => codec.Snapshot(value);

    internal override DeltaWriteResult WriteDelta(TOwner owner, uint tag, TValue start, TValue value,
        bool unchanged, ref Writer writer)
    {
        if (!codec.CanEncode(start, value))
            return DeltaWriteResult.UseFullValue;
        var needsCorrection = codec.NeedsCorrection(start, value);
        if (unchanged && needsCorrection)
            return DeltaWriteResult.Omitted;

        writer.WriteVarUInt32(tag);
        codec.WriteDelta(start, value, ref writer);
        return needsCorrection ? DeltaWriteResult.WrittenWithCorrection : DeltaWriteResult.Written;
    }

    internal override TValue ReadDelta(TValue start, ref Reader reader) => codec.ReadDelta(start, ref reader);
}

/// <summary>Describes one field in a shared synchronization layout.</summary>
public abstract class SyncedField
{
    private static readonly Lock BindingLock = new();

    private protected SyncedField(Type owner) => Owner = owner;

    internal Type Owner { get; }
    internal int Index { get; private set; } = -1;

    internal static void BindIndices(SyncedField[] fields)
    {
        lock (BindingLock)
        {
            for (var i = 0; i < fields.Length; i++)
            {
                var index = fields[i].Index;
                if (index >= 0 && index != i)
                    throw new InvalidOperationException($"Synchronized field at index {i} is already bound to index {index}.");
            }

            for (var i = 0; i < fields.Length; i++)
            {
                if (fields[i].Index < 0)
                    fields[i].Index = i;
            }
        }
    }

    internal abstract FieldSnapshot? WriteFull(SyncedObject owner, bool remember, ref Writer writer);
    internal abstract DeltaWriteResult WriteChange(SyncedObject owner, FieldSnapshot? start, bool pendingCorrection,
        bool fromInitial, ref Writer writer);
    internal abstract void Apply(SyncedObject owner, bool relative, ref Reader reader);
}

/// <summary>Associates a synchronized property with its network representation.</summary>
/// <typeparam name="TOwner">The class declaring the property.</typeparam>
/// <typeparam name="TValue">The property's value type.</typeparam>
/// <remarks>
/// A shared definition must have the same zero-based index in every layout that declares it.
/// Use separate definitions if a property occupies different positions in different layouts.
/// Accessors and codecs must not capture an individual instance. Reading a value for transmission
/// must not change application state. Encoded values can be shared by observers,
/// so accessors and writers must not depend on invocation order or count.
/// </remarks>
public sealed class SyncedField<TOwner, TValue> : SyncedField where TOwner : SyncedObject
{
    private readonly Func<TOwner, TValue> _get;
    private readonly Action<TOwner, TValue> _set;
    private readonly NetworkCodec<TValue> _codec;
    private readonly FieldDeltaCodec<TOwner, TValue>? _delta;

    /// <summary>Defines the accessors, network codec and equality used by the property's setter.</summary>
    /// <param name="get">Reads the current value without changing application state.</param>
    /// <param name="set">Applies a decoded value to a replica.</param>
    /// <param name="codec">Encodes and decodes complete values, including fallbacks and corrections.</param>
    /// <param name="comparer">The equality used to detect a change, or the default for the value type.</param>
    /// <param name="delta">An optional relative codec for changes between stable snapshots.</param>
    public SyncedField(Func<TOwner, TValue> get, Action<TOwner, TValue> set, NetworkCodec<TValue> codec,
        IEqualityComparer<TValue>? comparer = null, ISyncedDeltaCodec<TValue>? delta = null)
        : this(get, set, codec, delta is null ? null : new CustomDeltaCodec<TOwner, TValue>(delta), comparer)
    {
    }

    internal SyncedField(Func<TOwner, TValue> get, Action<TOwner, TValue> set, NetworkCodec<TValue> codec,
        FieldDeltaCodec<TOwner, TValue>? delta, IEqualityComparer<TValue>? comparer = null)
        : base(typeof(TOwner))
    {
        _get = get;
        _set = set;
        _codec = codec;
        _delta = delta;
        Comparer = comparer ?? EqualityComparer<TValue>.Default;
    }

    internal IEqualityComparer<TValue> Comparer { get; }

    internal void Remember(SyncedObject owner, TValue value)
    {
        if (_delta is null)
            return;
        ref var slot = ref owner.SnapshotSlot(this);
        var snapshot = (FieldSnapshot<TValue>)(slot ??= new FieldSnapshot<TValue>());
        snapshot.Value = _delta.Snapshot(value);
    }

    internal override FieldSnapshot? WriteFull(SyncedObject owner, bool remember, ref Writer writer)
    {
        var value = _get((TOwner)owner);
        _codec.Encode(ref writer, value);
        return remember && _delta is not null ? new FieldSnapshot<TValue> { Value = _delta.Snapshot(value) } : null;
    }

    internal override DeltaWriteResult WriteChange(SyncedObject owner, FieldSnapshot? start, bool pendingCorrection,
        bool fromInitial, ref Writer writer)
    {
        var value = _get((TOwner)owner);
        var tag = (uint)Index << 1;
        var result = DeltaWriteResult.UseFullValue;
        if (_delta is not null && start is FieldSnapshot<TValue> snapshot)
        {
            var unchanged = Comparer.Equals(snapshot.Value, value);
            if (unchanged && !pendingCorrection && fromInitial)
                return DeltaWriteResult.Omitted;

            if (!unchanged || !pendingCorrection)
                result = _delta.WriteDelta((TOwner)owner, tag | 1u, snapshot.Value, value, unchanged, ref writer);
        }

        if (result is DeltaWriteResult.UseFullValue or DeltaWriteResult.UseFullValueAndReset)
        {
            writer.WriteVarUInt32(tag);
            _codec.Encode(ref writer, value);
        }
        return result;
    }

    internal override void Apply(SyncedObject owner, bool relative, ref Reader reader)
    {
        TValue value;
        try
        {
            if (!relative)
                value = _codec.Decode(ref reader);
            else if (_delta is not null && owner.Snapshots?[Index] is FieldSnapshot<TValue> start)
                value = _delta.ReadDelta(start.Value, ref reader);
            else
                throw new InvalidDataException("Missing delta codec or field baseline.");
        }
        catch (Exception error) when (error is InvalidDataException or EndOfStreamException or DecoderFallbackException)
        {
            throw new ConnectionClosedException(error.Message);
        }

        Remember(owner, value);
        _set((TOwner)owner, value);
    }
}
