namespace PanguEngine.Network.Synchronization;

/// <summary>Owns synchronized properties and their per-instance network state.</summary>
/// <remarks>
/// Declare synchronized properties with <see cref="SyncedAttribute"/> in a partial class.
/// Assignments on a replica affect local values without changing its network baselines.
/// </remarks>
public abstract class SyncedObject : ISyncedLayoutProvider
{
    static SyncedLayout ISyncedLayoutProvider.Layout => SyncedLayout.Empty;

    /// <summary>Whether assignments are tracked for publication to replicas.</summary>
    protected abstract bool IsAuthoritative { get; }

    internal FieldSnapshot?[]? Snapshots { get; private set; }
    internal bool[]? ChangedFields { get; private set; }
    internal bool HasFieldChanges { get; private set; }

    /// <summary>Checks that synchronized properties may be accessed on the current thread.</summary>
    protected virtual void EnsureThread()
    {
    }

    /// <summary>Returns the shared layout provided by the most derived class declaring synchronized properties.</summary>
    /// <returns>The generated layout, or an empty layout for an object without synchronized properties.</returns>
    protected virtual SyncedLayout GetSyncedLayout() => SyncedLayout.Empty;

    internal SyncedField[] GetSyncedFields() => GetSyncedLayout().Bind(GetType());

    /// <summary>Updates a property and records its first change in the current publication round.</summary>
    /// <typeparam name="TOwner">The class declaring the property.</typeparam>
    /// <typeparam name="TValue">The property type.</typeparam>
    /// <param name="definition">The shared definition registered for this property.</param>
    /// <param name="storage">The property's current storage.</param>
    /// <param name="value">The proposed value.</param>
    /// <remarks>Only assignments are tracked. Mutating the contents of an existing value is not observed.</remarks>
    /// <returns>Whether the stored value changed.</returns>
    /// <exception cref="InvalidOperationException">The authoritative layout is invalid or does not declare this field.</exception>
    protected bool SetSynced<TOwner, TValue>(SyncedField<TOwner, TValue> definition, ref TValue storage, TValue value)
        where TOwner : SyncedObject
    {
        EnsureThread();
        if (definition.Comparer.Equals(storage, value))
            return false;
        if (IsAuthoritative)
        {
            var fields = GetSyncedFields();
            var index = definition.Index;
            if ((uint)index >= (uint)fields.Length || !ReferenceEquals(fields[index], definition))
                throw new InvalidOperationException("The synchronized field is missing from the object's layout.");
            ChangedFields ??= new bool[fields.Length];
            if (!ChangedFields[index])
            {
                definition.Remember(this, storage);
                ChangedFields[index] = true;
                HasFieldChanges = true;
            }
        }
        storage = value;
        return true;
    }

    internal ref FieldSnapshot? SnapshotSlot(SyncedField definition)
    {
        Snapshots ??= new FieldSnapshot?[GetSyncedFields().Length];
        return ref Snapshots[definition.Index];
    }

    internal void ClearSyncChange(SyncedField definition)
    {
        if (ChangedFields is not { } changed || !changed[definition.Index])
            return;
        changed[definition.Index] = false;
        Snapshots?[definition.Index]?.Clear();
        HasFieldChanges = changed.Contains(true);
    }

    internal void ClearSyncChanges()
    {
        if (!HasFieldChanges)
            return;
        if (Snapshots is { } snapshots)
        {
            for (var i = 0; i < snapshots.Length; i++)
            {
                if (ChangedFields![i])
                    snapshots[i]?.Clear();
            }
        }
        Array.Clear(ChangedFields!);
        HasFieldChanges = false;
    }

    internal void ReleaseSyncState()
    {
        Snapshots = null;
        ChangedFields = null;
        HasFieldChanges = false;
    }
}
