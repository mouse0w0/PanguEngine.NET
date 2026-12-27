using PanguEngine.ComponentModel;

namespace PanguEngine.UI.Styling;

/// <summary>
/// Provides an immutable per-node view of the winning declarations from the active style sheets.
/// </summary>
/// <remarks>
/// The snapshot exposes resolved values and their diagnostic sources but never a mutable declaration dictionary.
/// </remarks>
internal sealed class StyleSnapshot
{
    internal readonly record struct Entry(object? Input, IReadOnlyList<StyleValueSource> Sources);

    internal static StyleSnapshot Empty { get; } = new();

    private readonly Dictionary<Property, Entry> _entries;
    private readonly Dictionary<Property, (StyleContext Context, StyleResult Result)>? _computed;

    private StyleSnapshot() => _entries = [];

    internal StyleSnapshot(UIElement element, Dictionary<Property, Entry> entries)
    {
        _entries = entries;
        object? font = null;
        if (entries.TryGetValue(UIElement.FontSizeProperty, out var fontEntry))
        {
            if (fontEntry.Input is StyleExpression expression)
            {
                var context = element.GetStyleContext(UIElement.FontSizeProperty, expression);
                var result = StyleValueEvaluator.Evaluate(UIElement.FontSizeProperty, expression,
                    fontEntry.Sources, context);
                _computed = new() { [UIElement.FontSizeProperty] = (context, result) };
                font = result.Value;
            }
            else
            {
                ValidateValue(UIElement.FontSizeProperty, fontEntry);
                font = fontEntry.Input;
            }
        }

        double? fontSize = null;
        foreach (var (property, entry) in entries)
        {
            if (property == UIElement.FontSizeProperty)
                continue;
            if (entry.Input is StyleExpression input)
            {
                fontSize ??= element.GetSnapshotFontSize((double?)font);
                var context = element.GetStyleContext(property, input, fontSize);
                _computed ??= new();
                _computed.Add(property,
                    (context, StyleValueEvaluator.Evaluate(property, input, entry.Sources, context)));
            }
            else
                ValidateValue(property, entry);
        }
    }

    internal bool TryGetEntry(Property property, out Entry entry) => _entries.TryGetValue(property, out entry);

    internal StyleResult GetComputedValue(UIElement element, Property property, StyleExpression input)
    {
        var (original, result) = _computed![property];
        var current = element.GetStyleContext(property, input);
        return original.Matches(property, current)
            ? result
            : StyleValueEvaluator.Evaluate(property, input, _entries[property].Sources, current);
    }

    internal Dictionary<Property, Entry>.KeyCollection StyledProperties => _entries.Keys;

    /// <summary>Validates the resolved property values and reports CSS rejection with declaration sources.</summary>
    /// <exception cref="ArgumentException">Thrown when a value from C# declarations is rejected.</exception>
    /// <exception cref="StyleParseException">Thrown when a value with CSS declarations is rejected.</exception>
    private static void ValidateValue(Property property, Entry entry)
    {
        if (property.GetBoxedValidationError(entry.Input) is { } error)
            throw Rejection(property, error, entry.Sources);
    }

    internal static Exception Rejection(Property property, ArgumentException error,
        IReadOnlyList<StyleValueSource>? sources)
    {
        var cssSource = property is Property<Thickness> && error is ArgumentOutOfRangeException { ParamName: { } edge }
            ? sources?.FirstOrDefault(source =>
                string.Equals(source.Component?.ToString(), edge, StringComparison.OrdinalIgnoreCase))
            : null;
        cssSource ??= sources?.FirstOrDefault(static source => source.CssPropertyName is not null);
        if (cssSource is not { CssPropertyName: not null, SourceLocation: { } location })
            return error;
        var declarations = string.Join(Environment.NewLine, sources!.Select(source =>
            source.CssPropertyName is { } cssName && source.SourceLocation is { } sourceLocation
                ? $"  {cssName} at {sourceLocation.SourceName ?? source.SheetSourceName}({sourceLocation.Line}:{sourceLocation.Column})"
                : $"  {property.Name} ({source.Component}) from C# selector '{source.SelectorText}'").Distinct());
        return new StyleParseException(
            StyleParseError.InvalidValue,
            location.SourceName ?? cssSource.SheetSourceName,
            location.Line,
            location.Column,
            location.Length,
            error,
            $"Reason: {error.Message}{Environment.NewLine}" +
            $"Winning declarations:{Environment.NewLine}{declarations}",
            propertyName: property.Name);
    }

    /// <summary>Gets the resolved style value for a property, or its descriptor default when no rule applies.</summary>
    /// <typeparam name="T">The property value type.</typeparam>
    /// <param name="property">The property descriptor.</param>
    /// <returns>The winning style value, or the descriptor default when no rule targets the property.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="property"/> is null.</exception>
    internal T GetValue<T>(Property<T> property)
    {
        ArgumentNullException.ThrowIfNull(property);
        if (!_entries.TryGetValue(property, out var entry))
            return property.DefaultValue;
        var value = entry.Input is StyleExpression ? _computed![property].Result.Value : entry.Input;
        return value is null ? default! : (T)value;
    }

    /// <summary>Gets the winning declaration sources for the styled components of a property.</summary>
    /// <param name="property">The property descriptor.</param>
    /// <returns>The immutable sources in component order, or an empty list when no rule applies.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="property"/> is null.</exception>
    internal IReadOnlyList<StyleValueSource> GetSources(Property property)
    {
        ArgumentNullException.ThrowIfNull(property);
        return _entries.TryGetValue(property, out var entry) ? entry.Sources : Array.Empty<StyleValueSource>();
    }
}