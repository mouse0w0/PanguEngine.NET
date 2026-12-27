using PanguEngine.ComponentModel;

namespace PanguEngine.UI.Styling;

/// <summary>
/// Pairs a target property with a concrete value, a global keyword, or a property-specific declared value.
/// </summary>
/// <remarks>
/// C# rules can target writable, non-direct properties on compatible elements without a CSS registration.
/// </remarks>
public sealed class StyleSetter
{
    private StyleSetter(Property property, object? boxedValue, StyleEdge? component = null)
    {
        ArgumentNullException.ThrowIfNull(property);
        Property = property;
        BoxedValue = boxedValue;
        Component = component;
    }

    /// <summary>Gets the property targeted by this setter.</summary>
    public Property Property { get; }

    /// <summary>Gets the declaration input, which can require an element context before use.</summary>
    public object? BoxedValue { get; }

    /// <summary>Gets the thickness edge targeted by this setter, or null for the entire property.</summary>
    public StyleEdge? Component { get; }

    /// <summary>Creates an immutable setter for a strongly typed property.</summary>
    /// <typeparam name="T">The property value type.</typeparam>
    /// <param name="property">The property to set.</param>
    /// <param name="value">The value to assign.</param>
    /// <returns>A new immutable setter.</returns>
    public static StyleSetter Create<T>(Property<T> property, T value) => new(property, value);

    /// <summary>Creates a declaration using a global style keyword.</summary>
    public static StyleSetter Create<T>(Property<T> property, StyleKeyword keyword) =>
        new(property, KeywordInput(property, keyword));

    /// <summary>Creates a setter from a property-specific declared value.</summary>
    /// <typeparam name="TValue">The type of the effective value exposed by the property.</typeparam>
    /// <typeparam name="TDeclaredValue">The declared value type, including all components of a composite value.</typeparam>
    public static StyleSetter Create<TValue, TDeclaredValue>(
        StyleProperty<TValue, TDeclaredValue> property, TDeclaredValue value) =>
        new(property, property.Prepare(value));

    /// <summary>Creates an immutable setter for one edge of a thickness property.</summary>
    /// <param name="property">The thickness property to style.</param>
    /// <param name="edge">The edge to style.</param>
    /// <param name="value">The finite non-negative spacing in logical pixels.</param>
    /// <returns>A setter that affects only the specified edge.</returns>
    public static StyleSetter CreateEdge(Property<Thickness> property, StyleEdge edge, double value) =>
        new(property, new Thickness(value), edge);

    /// <summary>Creates a keyword declaration for one edge.</summary>
    public static StyleSetter CreateEdge(Property<Thickness> property, StyleEdge edge, StyleKeyword keyword) =>
        new(property, KeywordInput(property, keyword), edge);

    /// <summary>Creates a length declaration for one edge.</summary>
    public static StyleSetter CreateEdge(StyleProperty<Thickness, Thickness<Length>> property,
        StyleEdge edge, Length value) =>
        new(property, property.PrepareEdge(value), edge);

    internal static object? KeywordInput(Property property, StyleKeyword keyword) =>
        keyword == StyleKeyword.Inherit || keyword == StyleKeyword.Unset && property.Inherits
            ? StyleExpression.Inherit
            : property.DefaultValue;

    internal IEnumerable<StyleSetter> Expand()
    {
        if (Component is not null || Property is not Property<Thickness> property)
        {
            yield return this;
            yield break;
        }

        yield return new StyleSetter(property, BoxedValue, StyleEdge.Top);
        yield return new StyleSetter(property, BoxedValue, StyleEdge.Right);
        yield return new StyleSetter(property, BoxedValue, StyleEdge.Bottom);
        yield return new StyleSetter(property, BoxedValue, StyleEdge.Left);
    }
}