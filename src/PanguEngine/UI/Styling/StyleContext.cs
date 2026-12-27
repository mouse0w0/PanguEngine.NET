using PanguEngine.ComponentModel;

namespace PanguEngine.UI.Styling;

[Flags]
internal enum StyleDependencies : byte
{
    None = 0,
    Inherited = 1,
    Font = 2,
    ParentFont = 4,
    RootFont = 8
}

internal readonly record struct StyleReferences(UIElement? Ancestor, UIElement? Font, UIElement? Root)
{
    internal UIElement? DistinctRoot => ReferenceEquals(Font, Root) ? null : Root;

    internal bool Matches(StyleReferences other) => ReferenceEquals(Ancestor, other.Ancestor) &&
                                                    ReferenceEquals(Font, other.Font) &&
                                                    ReferenceEquals(Root, other.Root);
}

internal readonly record struct StyleContext(
    StyleReferences References,
    object? Inherited,
    ILayoutPercentages? InheritedPercentages,
    double Em,
    double Rem,
    Size Reference)
{
    internal bool Matches(Property property, in StyleContext other) => References.Matches(other.References) &&
                                                                       Em == other.Em && Rem == other.Rem &&
                                                                       Reference == other.Reference &&
                                                                       Equals(InheritedPercentages,
                                                                           other.InheritedPercentages) &&
                                                                       (ReferenceEquals(Inherited, other.Inherited) ||
                                                                        property.AreEqual(Inherited, other.Inherited));
}

internal readonly record struct StyleResult(
    object? Value,
    ILayoutPercentages? Percentages = null,
    StyleReferences References = default);