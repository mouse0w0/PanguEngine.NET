using PanguEngine.ComponentModel;

namespace PanguEngine.UI.Styling;

/// <summary>Registers properties that accept declared values in addition to concrete values.</summary>
public static class StyleProperty
{
    /// <summary>Registers a logical length accepting absolute and font-relative units.</summary>
    public static StyleProperty<double, Length> RegisterLength<TOwner>(string name, double defaultValue = 0,
        Action<TOwner, double, double>? onChanged = null, Func<double, bool>? validate = null,
        string? validationMessage = null, IEqualityComparer<double>? comparer = null, bool inherits = false,
        string? cssName = null) where TOwner : UIElement =>
        RegisterAttachedLength<TOwner, TOwner>(name, defaultValue, onChanged, validate, validationMessage,
            comparer, inherits, cssName);

    /// <summary>Registers a length evaluated in the target element's font context.</summary>
    public static StyleProperty<double, Length> RegisterAttachedLength<TOwner, TTarget>(string name,
        double defaultValue = 0, Action<TTarget, double, double>? onChanged = null, Func<double, bool>? validate = null,
        string? validationMessage = null, IEqualityComparer<double>? comparer = null, bool inherits = false,
        string? cssName = null) where TOwner : ObservableObject where TTarget : UIElement =>
        RegisterLength<TTarget>(name, LengthEvaluator.Standard, defaultValue, onChanged, validate, validationMessage,
            comparer, inherits, cssName, typeof(TOwner));

    internal static StyleProperty<double, Length> RegisterLength<TTarget>(string name,
        StyleValueEvaluator<double, Length> evaluator,
        double defaultValue = 0, Action<TTarget, double, double>? onChanged = null, Func<double, bool>? validate = null,
        string? validationMessage = null, IEqualityComparer<double>? comparer = null, bool inherits = false,
        string? cssName = null, Type? owner = null) where TTarget : UIElement
    {
        var property = new StyleProperty<double, Length>(name, owner ?? typeof(TTarget), typeof(TTarget), defaultValue,
            Callback(onChanged), validate, validationMessage, comparer, inherits, evaluator);
        if (cssName is null)
            property.Publish();
        else
            CssRegistry.PublishLength(cssName, typeof(TTarget), property, property.Publish);
        return property;
    }

    internal static StyleProperty<Thickness, Thickness<Length>> RegisterThickness<TOwner>(
        string name, ThicknessEvaluator evaluator, Action<TOwner, Thickness, Thickness>? onChanged = null)
        where TOwner : UIElement
    {
        var property = new StyleProperty<Thickness, Thickness<Length>>(
            name, typeof(TOwner), typeof(TOwner), Thickness.Zero, Callback(onChanged), null, null, null, false,
            evaluator);
        property.Publish();
        return property;
    }

    internal static StyleProperty<CornerRadius, CornerRadius<Length>> RegisterCorners<TOwner>(string name)
        where TOwner : UIElement
    {
        var property = new StyleProperty<CornerRadius, CornerRadius<Length>>(
            name, typeof(TOwner), typeof(TOwner), CornerRadius.Zero, null, null, null, null, false,
            CornerRadiusEvaluator.Instance);
        property.Publish();
        return property;
    }

    /// <summary>Ensures the property can receive style declarations.</summary>
    internal static void VerifyCanStyle(this Property property, string parameterName)
    {
        if (property.IsDirect)
            throw new ArgumentException($"Property '{property.Name}' is direct and cannot be styled.", parameterName);
        if (property.IsReadOnly)
            throw new ArgumentException($"Property '{property.Name}' is read-only and cannot be styled.",
                parameterName);
    }

    internal static StyleValueEvaluator GetEvaluator(Property property) => property switch
    {
        IEvaluatedStyleProperty target => target.Evaluator,
        Property<Thickness> => ThicknessEvaluator.Standard,
        _ => throw new InvalidOperationException($"'{property.Name}' does not accept expressions.")
    };

    internal static object PrepareEdge(this StyleProperty<Thickness, Thickness<Length>> property, Length value) =>
        ((ThicknessEvaluator)property.Evaluator).PrepareEdge(value);

    private static Action<ObservableObject, T, T>? Callback<TOwner, T>(Action<TOwner, T, T>? callback)
        where TOwner : ObservableObject => callback is null
        ? null
        : (owner, oldValue, newValue) => callback((TOwner)owner, oldValue, newValue);
}

/// <summary>Identifies a property that accepts a distinct declared value type.</summary>
/// <typeparam name="TValue">The type of the effective value exposed by the property.</typeparam>
/// <typeparam name="TDeclaredValue">The type of the complete declared value, such as <see cref="Length"/>.</typeparam>
public sealed class StyleProperty<TValue, TDeclaredValue> : Property<TValue>, IEvaluatedStyleProperty
{
    internal StyleProperty(string name, Type owner, Type target, TValue defaultValue,
        Action<ObservableObject, TValue, TValue>? onChanged, Func<TValue, bool>? validate, string? validationMessage,
        IEqualityComparer<TValue>? comparer, bool inherits, StyleValueEvaluator<TValue, TDeclaredValue> evaluator)
        : base(name, owner, target, defaultValue, false, onChanged, validate, validationMessage, comparer, inherits)
    {
        Evaluator = evaluator;
    }

    internal StyleValueEvaluator<TValue, TDeclaredValue> Evaluator { get; }

    internal object? Prepare(in TDeclaredValue input) => Evaluator.Prepare(input);

    internal void Publish() => PublishDescriptor();

    StyleValueEvaluator IEvaluatedStyleProperty.Evaluator => Evaluator;
}

internal interface IEvaluatedStyleProperty
{
    StyleValueEvaluator Evaluator { get; }
}