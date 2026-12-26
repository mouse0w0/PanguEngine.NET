namespace PanguEngine.Network.Synchronization;

/// <summary>Declares a property for synchronization from an authority to its replicas.</summary>
/// <remarks>
/// Mark readable and writable instance properties in a single partial declaration of each class.
/// Each property contributes one field in source order after the inherited fields.
/// A partial property receives generated accessors. A handwritten property must name its definition
/// and call <see cref="SyncedObject.SetSynced{TOwner,TValue}"/> with that definition in its setter.
/// </remarks>
[AttributeUsage(AttributeTargets.Property, Inherited = false)]
public sealed class SyncedAttribute : Attribute
{
    /// <summary>Uses the default full-value encoding of a partial property.</summary>
    public SyncedAttribute()
    {
    }

    /// <summary>Uses a local field definition, or a local complete-value codec when generating accessors.</summary>
    /// <param name="member">The name of a static readonly field or a static get-only codec property in this class.</param>
    public SyncedAttribute(string member) => Member = member;

    /// <summary>Uses a shared complete-value codec for a partial property.</summary>
    /// <param name="codecType">The type declaring the codec.</param>
    /// <param name="member">The name of a static readonly codec field or static get-only codec property.</param>
    public SyncedAttribute(Type codecType, string member)
    {
        CodecType = codecType;
        Member = member;
    }

    /// <summary>The explicit codec provider, or <see langword="null"/> for a local or default member.</summary>
    public Type? CodecType { get; }

    /// <summary>The referenced member, or <see langword="null"/> for a default codec.</summary>
    public string? Member { get; }
}
