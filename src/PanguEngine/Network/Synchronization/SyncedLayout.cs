namespace PanguEngine.Network.Synchronization;

/// <summary>Provides the synchronized field layout for a class and its subclasses.</summary>
/// <remarks>Classes with <see cref="SyncedAttribute"/> declarations receive a generated implementation.</remarks>
public interface ISyncedLayoutProvider
{
    /// <summary>The shared layout in wire order, including inherited definitions.</summary>
    static abstract SyncedLayout Layout { get; }
}

/// <summary>The ordered synchronized field definitions shared by a class.</summary>
public sealed class SyncedLayout
{
    internal static readonly SyncedLayout Empty = new([]);
    private readonly SyncedField[] _fields;
    private volatile bool _bound;

    private SyncedLayout(SyncedField[] fields) => _fields = fields;

    /// <summary>Creates a layout that appends the declared definitions to the inherited fields.</summary>
    /// <typeparam name="TBase">The direct base class of the declaring type.</typeparam>
    /// <param name="declared">The new definitions in wire order.</param>
    /// <returns>The combined layout for the derived class.</returns>
    public static SyncedLayout Extend<TBase>(ReadOnlySpan<SyncedField> declared)
        where TBase : SyncedObject, ISyncedLayoutProvider => new([.. TBase.Layout._fields, .. declared]);

    internal SyncedField[] Bind(Type owner)
    {
        if (_bound)
            return _fields;

        var seen = new HashSet<SyncedField>(_fields.Length, ReferenceEqualityComparer.Instance);
        foreach (var definition in _fields)
        {
            if (!definition.Owner.IsAssignableFrom(owner) || !seen.Add(definition))
                throw new InvalidOperationException("Invalid or duplicate synchronized field in the layout.");
        }
        SyncedField.BindIndices(_fields);
        _bound = true;
        return _fields;
    }
}
