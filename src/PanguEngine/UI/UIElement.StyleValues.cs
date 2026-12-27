using System.Runtime.CompilerServices;
using PanguEngine.ComponentModel;
using PanguEngine.UI.Styling;

namespace PanguEngine.UI;

public abstract partial class UIElement
{
    private Dictionary<Property, DynamicStyle>? _dynamicStyles;
    private Dictionary<Property, HashSet<StyleDependent>>? _styleDependents;
    private bool _retryLocalStyles;

    /// <summary>Replaces the local input with a global style keyword.</summary>
    /// <remarks>Use <c>ClearValue</c> to remove the local input and restore the current fallback value.</remarks>
    /// <exception cref="ArgumentException">The property is direct, read-only or incompatible with this element.</exception>
    /// <exception cref="InvalidOperationException">The property is bound or the element cannot be modified.</exception>
    public void SetStyle<T>(Property<T> property, StyleKeyword keyword)
    {
        ArgumentNullException.ThrowIfNull(property);
        property.VerifyCanStyle(nameof(property));
        SetStyleInput(property, StyleSetter.KeywordInput(property, keyword));
    }

    /// <summary>Replaces the local input with a declared value evaluated in this element's context.</summary>
    /// <typeparam name="TValue">The type of the effective value exposed by the property.</typeparam>
    /// <typeparam name="TDeclaredValue">The declared value type, including all components of a composite value.</typeparam>
    /// <remarks>Assigning a concrete value replaces the declared value. Use <c>ClearValue</c> to remove the local input.</remarks>
    /// <exception cref="InvalidOperationException">The property is bound or the element cannot be modified.</exception>
    public void SetStyle<TValue, TDeclaredValue>(StyleProperty<TValue, TDeclaredValue> property, TDeclaredValue input)
    {
        ArgumentNullException.ThrowIfNull(property);
        SetStyleInput(property, property.Prepare(input));
    }

    private void SetStyleInput<T>(Property<T> property, object? input)
    {
        if (IsBound(property))
            throw new InvalidOperationException($"Unbind '{property.Name}' before setting a style declaration.");
        VerifyMutationAccess();
        if (input is StyleExpression expression)
        {
            ReplaceLocalInput(property, expression, EvaluateStyle(property, expression, null));
            return;
        }

        var value = input is null ? default! : (T)input;
        property.ValidateValue(value);
        SetLocalValueCore(property, value);
    }

    private protected override void SetLocalValueCore<T>(Property<T> property, T value)
    {
        if (IsLayoutRequest(property) || _dynamicStyles?.ContainsKey(property) == true)
            ReplaceLocalInput(property, null, new StyleResult(value));
        else
            base.SetLocalValueCore(property, value);
    }

    private void ReplaceLocalInput(Property property, StyleExpression? input, StyleResult result)
    {
        var oldValue = property.GetBoxedValue(this);
        var previous = GetPercentages(property);
        SetLocalValue(property, result.Value);
        UpdateDeclaration(property, local: true, input, result, masked: false);
        CompleteStyleChange(property, oldValue, previous);
    }

    private protected override void ClearLocalValueCore<T>(Property<T> property)
    {
        var style = GetDynamicStyle(property);
        if (style is null && !IsLayoutRequest(property))
        {
            base.ClearLocalValueCore(property);
            return;
        }

        if (!HasLocalValue(property))
            return;

        var previous = style?.Percentages;
        var restored = default(StyleResult);
        if (style?.Sheet is { } input)
        {
            restored = EvaluateStyle(property, input, _styleSources![property]);
            SetStyleValue(property, restored.Value);
        }

        TryClearLocalValue(property, out var oldValue);
        UpdateDeclaration(property, local: true, null, restored, masked: false);
        CompleteStyleChange(property, oldValue, previous);
    }

    private static bool IsLayoutRequest(Property property) =>
        property is IEvaluatedStyleProperty { Evaluator.IsLayoutRequest: true };

    private DynamicStyle? GetDynamicStyle(Property property) =>
        _dynamicStyles is not null && _dynamicStyles.TryGetValue(property, out var style) ? style : null;

    private ILayoutPercentages? GetPercentages(Property property) => GetDynamicStyle(property)?.Percentages;

    private void UpdateDeclaration(Property property, bool local, StyleExpression? input, StyleResult result,
        bool masked)
    {
        var style = GetDynamicStyle(property);
        if (style is null)
        {
            if (input is null)
                return;
            _dynamicStyles ??= new(ReferenceEqualityComparer.Instance);
            _dynamicStyles.Add(property, style = new DynamicStyle());
        }

        if (local)
            style.Local = input;
        else
            style.Sheet = input;
        if (!masked)
            UpdateReferences(property, style, result);

        if (style.Local is null && style.Sheet is null)
        {
            _dynamicStyles!.Remove(property);
            if (_dynamicStyles.Count == 0)
                _dynamicStyles = null;
        }
    }

    private void CompleteStyleChange(Property property, object? previous, ILayoutPercentages? oldPercentages)
    {
        var current = property.GetBoxedValue(this);
        var changed = !property.AreEqual(previous, current);
        var requestChanged =
            IsLayoutRequest(property) && (changed || !Equals(oldPercentages, GetPercentages(property)));
        if (requestChanged)
            InvalidateMeasure();
        if (changed)
            property.RaiseEffectiveValueChanged(this, previous, current);
        if (!requestChanged)
            return;
        try
        {
            RefreshDependents(property);
        }
        catch
        {
            InvalidateDependentStyles(property);
            throw;
        }
    }

    /// <inheritdoc />
    protected override void RaisePropertyChanged<T>(Property<T> property, T oldValue, T newValue)
    {
        try
        {
            base.RaisePropertyChanged(property, oldValue, newValue);
        }
        catch
        {
            InvalidateDependentStyles(property);
            throw;
        }
    }

    private void InvalidateDependentStyles(Property property)
    {
        if (_styleDependents is not null && _styleDependents.TryGetValue(property, out var targets))
        {
            foreach (var (node, target) in targets)
            {
                if (node.GetDynamicStyle(target)?.Local is not null)
                    node._retryLocalStyles = true;
                node.InvalidateStyleState();
            }
        }

        if (property.Inherits && this is Container container)
        {
            foreach (var child in container.ReadOnlyChildren)
                child.InvalidateDependentStyles(property);
        }
    }

    private void RetryLocalStyles()
    {
        if (_dynamicStyles is not null)
        {
            foreach (var property in _dynamicStyles.Keys.ToArray())
            {
                if (property != FontSizeProperty && GetDynamicStyle(property)?.Local is not null)
                    RefreshStyle(property);
            }
        }

        _retryLocalStyles = false;
    }

    /// <inheritdoc />
    private protected override void OnEffectiveValueChanged(Property property)
    {
        if (_styleDependents is not null && !IsLayoutRequest(property))
            RefreshDependents(property);
    }

    private void UpdateReferences(Property property, DynamicStyle style, StyleResult result)
    {
        style.Percentages = result.Percentages;
        UpdateReferences(property, style, result.References);
    }

    private void UpdateReferences(Property property, DynamicStyle style, StyleReferences next)
    {
        var old = style.References;
        if (old.Matches(next))
            return;
        old.Ancestor?.RemoveDependent(property, this, property);
        old.Font?.RemoveDependent(FontSizeProperty, this, property);
        old.DistinctRoot?.RemoveDependent(FontSizeProperty, this, property);
        style.References = next;
        next.Ancestor?.AddDependent(property, this, property);
        next.Font?.AddDependent(FontSizeProperty, this, property);
        next.DistinctRoot?.AddDependent(FontSizeProperty, this, property);
    }

    private void AddDependent(Property source, UIElement node, Property target)
    {
        _styleDependents ??= new(ReferenceEqualityComparer.Instance);
        if (!_styleDependents.TryGetValue(source, out var targets))
            _styleDependents.Add(source, targets = []);
        targets.Add(new StyleDependent(node, target));
    }

    private void RemoveDependent(Property source, UIElement node, Property target)
    {
        var targets = _styleDependents![source];
        targets.Remove(new StyleDependent(node, target));
        if (targets.Count == 0)
            _styleDependents.Remove(source);
        if (_styleDependents.Count == 0)
            _styleDependents = null;
    }

    private void RefreshDependents(Property property)
    {
        if (_styleDependents is null || !_styleDependents.TryGetValue(property, out var targets))
            return;
        var pending = targets.ToArray();
        if (property == FontSizeProperty)
        {
            foreach (var dependent in pending)
            {
                if (dependent.Target == FontSizeProperty && targets.Contains(dependent))
                    dependent.Node.RefreshStyle(FontSizeProperty);
            }
        }

        foreach (var dependent in pending)
        {
            if (dependent.Target != FontSizeProperty && targets.Contains(dependent))
                dependent.Node.RefreshStyle(dependent.Target);
        }
    }

    private void ReconnectPendingStyles()
    {
        if (_dynamicStyles is null)
            return;
        foreach (var (property, style) in _dynamicStyles)
        {
            var input = HasLocalValue(property) ? style.Local : style.Sheet;
            if (input is null)
                continue;
            _retryLocalStyles |= style.Local is not null;
            var dependencies = StyleValueEvaluator.GetDependencies(property, input);
            UpdateReferences(property, style, GetStyleReferences(property, dependencies));
        }
    }

    private void RefreshStyleReferences()
    {
        if (_dynamicStyles is not null)
        {
            RefreshStyle(FontSizeProperty, reconnect: true);
            if (_dynamicStyles is not null)
            {
                foreach (var property in _dynamicStyles.Keys.ToArray())
                {
                    if (property != FontSizeProperty)
                        RefreshStyle(property, reconnect: true);
                }
            }
        }

        if (this is Container container)
        {
            foreach (var child in container.ReadOnlyChildren.ToArray())
            {
                if (ReferenceEquals(child.Parent, this))
                    child.RefreshStyleReferences();
            }
        }
    }

    private bool HasPendingStyleUpdate(Property property)
    {
        if (property != FontSizeProperty && (_applyingStyleFont || _retryLocalStyles && IsUpdatingStyles))
            return true;
        if (!IsStyleValid)
        {
            for (var ancestor = Parent; ancestor is not null; ancestor = ancestor.Parent)
                if (ancestor.IsUpdatingStyles)
                    return true;
        }

        return false;
    }

    private void RefreshStyle(Property property, bool reconnect = false)
    {
        var style = GetDynamicStyle(property);
        if (style is null)
            return;
        var local = HasLocalValue(property);
        if (!local && !reconnect && HasPendingStyleUpdate(property))
            return;
        var input = local ? style.Local : style.Sheet;
        if (input is null)
            return;
        var context = GetStyleContext(property, input);
        if (reconnect && style.References.Matches(context.References))
            return;
        var previous = property.GetBoxedValue(this);
        var previousPercentages = style.Percentages;
        var result = StyleValueEvaluator.Evaluate(property, input, local ? null : _styleSources![property], context);
        if (local)
            SetLocalValue(property, result.Value);
        else
            SetStyleValue(property, result.Value);
        UpdateReferences(property, style, result);
        CompleteStyleChange(property, previous, previousPercentages);
    }

    private readonly record struct StyleDependent(UIElement Node, Property Target)
    {
        public bool Equals(StyleDependent other) =>
            ReferenceEquals(Node, other.Node) && ReferenceEquals(Target, other.Target);

        public override int GetHashCode() =>
            HashCode.Combine(RuntimeHelpers.GetHashCode(Node), RuntimeHelpers.GetHashCode(Target));
    }

    private sealed class DynamicStyle
    {
        internal StyleExpression? Local;
        internal StyleExpression? Sheet;
        internal StyleReferences References;
        internal ILayoutPercentages? Percentages;
    }
}