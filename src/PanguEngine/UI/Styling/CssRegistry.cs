using PanguEngine.ComponentModel;

namespace PanguEngine.UI.Styling;

/// <summary>
/// Registers CSS element names and property definitions for UI element types.
/// </summary>
/// <remarks>
/// Definitions are registered from control static constructors and resolved along the CLR base type chain.
/// Queries read already registered definitions without initializing control types.
/// Later registrations are used when invalidated element styles are recomputed.
/// </remarks>
public static class CssRegistry
{
    private static readonly Lock RegistryLock = new();
    private static readonly Dictionary<Type, Dictionary<string, PropertyDefinition>> PropertyRegistry = [];
    private static readonly Dictionary<Type, string> ElementNames = [];
    private static long _version;

    /// <summary>Gets the global version of the registered CSS definitions.</summary>
    internal static long Version
    {
        get
        {
            lock (RegistryLock)
                return _version;
        }
    }

    /// <summary>
    /// Registers a stable CSS element name for an element type.
    /// </summary>
    /// <typeparam name="TNode">The element type to name.</typeparam>
    /// <param name="name">The ASCII identifier element name, compared with ordinal case sensitivity.</param>
    /// <exception cref="ArgumentException">Thrown when the name is not a valid ASCII identifier.</exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the target type already has a registered element name.
    /// </exception>
    public static void RegisterElement<TNode>(string name)
        where TNode : UIElement
    {
        StyleIdentifier.ThrowIfInvalid(name, nameof(name));
        var targetType = typeof(TNode);
        lock (RegistryLock)
        {
            if (!ElementNames.TryAdd(targetType, name))
                throw new InvalidOperationException(
                    $"An element name is already registered for '{targetType}'.");

            _version++;
        }
    }

    /// <summary>
    /// Registers a CSS property that converts text into a strongly typed value.
    /// </summary>
    /// <typeparam name="TTarget">The element type on which the CSS property applies.</typeparam>
    /// <typeparam name="TValue">The property value type.</typeparam>
    /// <param name="name">The CSS property name.</param>
    /// <param name="property">The property assigned by the converted value.</param>
    /// <param name="converter">The converter from a trimmed CSS value to the typed value.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="property"/> or <paramref name="converter"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// Thrown when the name is invalid or the property is direct, read-only or incompatible with
    /// <typeparamref name="TTarget"/>.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the target/name pair is already registered.
    /// </exception>
    public static void RegisterProperty<TTarget, TValue>(
        string name,
        Property<TValue> property,
        Func<string, TValue> converter)
        where TTarget : UIElement
    {
        ArgumentNullException.ThrowIfNull(property);
        ArgumentNullException.ThrowIfNull(converter);
        property.VerifyCanStyle(nameof(property));
        if (!property.TargetType.IsAssignableFrom(typeof(TTarget)))
            throw new ArgumentException(
                $"Property '{property.Name}' targets '{property.TargetType}' which is not assignable from '{typeof(TTarget)}'.",
                nameof(property));

        Publish(name, typeof(TTarget), value => [StyleSetter.Create(property, converter(value))],
            keyword => [StyleSetter.Create(property, keyword)]);
    }

    /// <summary>Registers a CSS length with the unit rules of the target property.</summary>
    public static void RegisterLength<TTarget>(string name, StyleProperty<double, Length> property)
        where TTarget : UIElement
    {
        ArgumentNullException.ThrowIfNull(property);
        if (!property.TargetType.IsAssignableFrom(typeof(TTarget)))
            throw new ArgumentException($"Property '{property.Name}' cannot be stored on '{typeof(TTarget)}'.",
                nameof(property));
        PublishLength(name, typeof(TTarget), property);
    }

    internal static void PublishLength(string name, Type target, StyleProperty<double, Length> property,
        Action? publishDescriptor = null) =>
        PublishLengths(name, target,
            value => [StyleSetter.Create(property, CssValueConverters.ParseStyleLength(value))],
            keyword => [StyleSetter.Create(property, keyword)], publishDescriptor);

    internal static void RegisterCorners<TTarget>(string name,
        StyleProperty<CornerRadius, CornerRadius<Length>> property)
        where TTarget : UIElement =>
        PublishLengths(name, typeof(TTarget),
            value => [StyleSetter.Create(property, CssValueConverters.ParseStyleCornerRadius(value))],
            keyword => [StyleSetter.Create(property, keyword)]);

    internal static void RegisterThickness<TTarget>(string name, StyleProperty<Thickness, Thickness<Length>> property,
        bool registerEdges) where TTarget : UIElement
    {
        PublishLengths(name, typeof(TTarget),
            value => [StyleSetter.Create(property, CssValueConverters.ParseStyleThickness(value))],
            keyword => [StyleSetter.Create(property, keyword)]);
        if (!registerEdges)
            return;
        RegisterEdge("top", StyleEdge.Top);
        RegisterEdge("right", StyleEdge.Right);
        RegisterEdge("bottom", StyleEdge.Bottom);
        RegisterEdge("left", StyleEdge.Left);

        void RegisterEdge(string suffix, StyleEdge edge) => PublishLengths($"{name}-{suffix}", typeof(TTarget),
            value => [StyleSetter.CreateEdge(property, edge, CssValueConverters.ParseStyleLength(value))],
            keyword => [StyleSetter.CreateEdge(property, edge, keyword)]);
    }

    private static void PublishLengths(string name, Type target, Func<string, IReadOnlyList<StyleSetter>> converter,
        Func<StyleKeyword, IReadOnlyList<StyleSetter>> keywords, Action? publishDescriptor = null) =>
        Publish(name, target, value =>
        {
            try
            {
                return converter(value);
            }
            catch (ArgumentException error) when (error is not ArgumentOutOfRangeException)
            {
                throw new FormatException($"Unsupported length '{value}'.", error);
            }
        }, keywords, publishDescriptor);

    /// <summary>
    /// Registers a CSS property whose converter expands into one or more style setters.
    /// </summary>
    /// <typeparam name="TTarget">The element type on which the CSS property applies.</typeparam>
    /// <param name="name">The CSS property name.</param>
    /// <param name="converter">The converter from a trimmed CSS value to the resulting setters.</param>
    /// <param name="keywords">The projections of a global keyword onto the affected properties or edges.</param>
    /// <remarks>
    /// Global keywords use <paramref name="keywords"/> instead of <paramref name="converter"/>.
    /// Setters from either delegate are checked at binding time. They must target writable, non-direct
    /// properties compatible with the bound element type.
    /// </remarks>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="converter"/> or <paramref name="keywords"/> is null.</exception>
    /// <exception cref="ArgumentException">Thrown when the name is invalid.</exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the target/name pair is already registered.
    /// </exception>
    public static void RegisterProperty<TTarget>(
        string name,
        Func<string, IReadOnlyList<StyleSetter>> converter,
        Func<StyleKeyword, IReadOnlyList<StyleSetter>> keywords)
        where TTarget : UIElement
    {
        ArgumentNullException.ThrowIfNull(converter);
        ArgumentNullException.ThrowIfNull(keywords);
        Publish(name, typeof(TTarget), converter, keywords);
    }

    /// <summary>
    /// Finds the nearest CLR type in the base chain whose element name matches ordinally.
    /// </summary>
    /// <param name="runtimeType">The element runtime type the search starts from.</param>
    /// <param name="name">The case-sensitive element name to match.</param>
    /// <returns>The nearest matching type, or null when no level matches.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="runtimeType"/> or <paramref name="name"/> is null.</exception>
    internal static Type? MatchElement(Type runtimeType, string name)
    {
        ArgumentNullException.ThrowIfNull(runtimeType);
        ArgumentNullException.ThrowIfNull(name);

        lock (RegistryLock)
        {
            for (var current = runtimeType;
                 current is not null && typeof(UIElement).IsAssignableFrom(current);
                 current = current.BaseType)
            {
                var currentName = ElementNames.TryGetValue(current, out var registered)
                    ? registered
                    : current.Name;
                if (string.Equals(currentName, name, StringComparison.Ordinal))
                    return current;
            }

            return null;
        }
    }

    /// <summary>
    /// Finds the CSS property nearest to a target type for a case-insensitive CSS name.
    /// </summary>
    /// <param name="targetType">The element type being styled.</param>
    /// <param name="name">The CSS property name to resolve.</param>
    /// <returns>The closest registered definition, or null when none is registered for the name.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="targetType"/> or <paramref name="name"/> is null.</exception>
    internal static PropertyDefinition? FindProperty(Type targetType, string name)
    {
        ArgumentNullException.ThrowIfNull(targetType);
        ArgumentNullException.ThrowIfNull(name);

        lock (RegistryLock)
        {
            for (var current = targetType;
                 current is not null && typeof(UIElement).IsAssignableFrom(current);
                 current = current.BaseType)
            {
                if (PropertyRegistry.TryGetValue(current, out var properties) &&
                    properties.TryGetValue(name, out var property))
                {
                    return property;
                }
            }

            return null;
        }
    }

    private static void Publish(
        string name,
        Type targetType,
        Func<string, IReadOnlyList<StyleSetter>> converter,
        Func<StyleKeyword, IReadOnlyList<StyleSetter>> keywords,
        Action? publishDescriptor = null)
    {
        StyleIdentifier.ThrowIfInvalid(name, nameof(name));
        var definition = new PropertyDefinition(name, targetType, converter, keywords);
        lock (RegistryLock)
        {
            if (PropertyRegistry.TryGetValue(targetType, out var existing) && existing.ContainsKey(name))
                throw new InvalidOperationException(
                    $"A CSS property named '{name}' is already registered for '{targetType}'.");

            publishDescriptor?.Invoke();
            if (existing is null)
            {
                existing = new Dictionary<string, PropertyDefinition>(StringComparer.OrdinalIgnoreCase);
                PropertyRegistry[targetType] = existing;
            }

            existing[name] = definition;
            _version++;
        }
    }

    /// <summary>
    /// Holds one registered CSS property name, target type and converting delegate.
    /// </summary>
    internal sealed class PropertyDefinition
    {
        private readonly Func<string, IReadOnlyList<StyleSetter>> _converter;
        private readonly Func<StyleKeyword, IReadOnlyList<StyleSetter>> _keywords;

        internal PropertyDefinition(
            string name,
            Type targetType,
            Func<string, IReadOnlyList<StyleSetter>> converter,
            Func<StyleKeyword, IReadOnlyList<StyleSetter>> keywords)
        {
            Name = name;
            TargetType = targetType;
            _converter = converter;
            _keywords = keywords;
        }

        internal string Name { get; }

        internal Type TargetType { get; }

        internal IReadOnlyList<StyleSetter> Convert(string value)
        {
            var setters = value.Equals("inherit", StringComparison.OrdinalIgnoreCase) ? _keywords(StyleKeyword.Inherit)
                : value.Equals("initial", StringComparison.OrdinalIgnoreCase) ? _keywords(StyleKeyword.Initial)
                : value.Equals("unset", StringComparison.OrdinalIgnoreCase) ? _keywords(StyleKeyword.Unset)
                : _converter(value);
            return Array.AsReadOnly(setters.ToArray());
        }
    }
}