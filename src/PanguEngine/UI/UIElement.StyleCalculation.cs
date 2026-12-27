using PanguEngine.ComponentModel;
using PanguEngine.UI.Styling;

namespace PanguEngine.UI;

public abstract partial class UIElement
{
    internal double GetSnapshotFontSize(double? sheetFont) => HasLocalValue(FontSizeProperty)
        ? FontSize
        : sheetFont ?? Parent?.FontSize ?? FontSizeProperty.DefaultValue;

    internal StyleContext GetStyleContext(Property property, StyleExpression expression, double? fontSize = null)
    {
        var dependencies = StyleValueEvaluator.GetDependencies(property, expression);
        var references = GetStyleReferences(property, dependencies);
        var ancestor = references.Ancestor;
        object? inherited = null;
        if ((dependencies & StyleDependencies.Inherited) != 0)
            inherited = ancestor is null ? property.DefaultValue : property.GetBoxedValue(ancestor);
        var em = (dependencies & (StyleDependencies.ParentFont | StyleDependencies.Font)) != 0
            ? ReadFont(references.Font)
            : 0;
        var rem = (dependencies & StyleDependencies.RootFont) != 0 ? ReadFont(references.Root) : 0;
        return new StyleContext(references, inherited, ancestor?.GetPercentages(property), em, rem, _adoptedReference);

        double ReadFont(UIElement? source) => ReferenceEquals(source, this)
            ? fontSize ?? FontSize
            : source?.FontSize ?? FontSizeProperty.DefaultValue;
    }

    private StyleReferences GetStyleReferences(Property property, StyleDependencies dependencies)
    {
        var ancestor = (dependencies & StyleDependencies.Inherited) != 0
            ? (UIElement?)FindInheritanceAncestor(Parent, property)
            : null;
        var font = (dependencies & StyleDependencies.ParentFont) != 0 ? Parent :
            (dependencies & StyleDependencies.Font) != 0 ? this : null;
        var root = (dependencies & StyleDependencies.RootFont) != 0 ? GetStyleRoot() : null;
        if (property == FontSizeProperty && ReferenceEquals(root, this))
            root = null;
        return new StyleReferences(ancestor, font, root);
    }

    private StyleResult EvaluateStyle(Property property, StyleExpression expression,
        IReadOnlyList<StyleValueSource>? sources) =>
        StyleValueEvaluator.Evaluate(property, expression, sources, GetStyleContext(property, expression));

    internal TValue LayoutValue<TValue, TDeclaredValue>(StyleProperty<TValue, TDeclaredValue> property)
    {
        var value = GetValueCore(property);
        if (GetPercentages(property) is not { } percentages)
            return value;
        try
        {
            return property.Evaluator.ResolveLayout(property, value, percentages, _measureReference);
        }
        catch (ArgumentOutOfRangeException error) when (!HasLocalValue(property))
        {
            throw StyleSnapshot.Rejection(property, error, _styleSources![property]);
        }
    }

    internal struct ReferenceNotifications(bool defer)
    {
        private List<(UIElement Node, Property Property, object? Previous, object Value)>? _changes;

        internal void Publish(UIElement node, Property property, object? previous, object value)
        {
            if (defer)
                (_changes ??= []).Add((node, property, previous, value));
            else
                property.RaiseEffectiveValueChanged(node, previous, value);
        }

        internal readonly void Flush()
        {
            if (_changes is null)
                return;
            foreach (var (node, property, previous, value) in _changes)
            {
                if (property.AreEqual(value, property.GetBoxedValue(node)))
                    property.RaiseEffectiveValueChanged(node, previous, value);
            }
        }
    }

    private void AdoptReference(Size reference, ref ReferenceNotifications notifications)
    {
        if (_adoptedReference == reference && !_referencePending)
            return;
        _referencePending = false;
        _adoptedReference = reference;
        if (_dynamicStyles is null)
            return;

        foreach (var property in _dynamicStyles.Keys.ToArray())
        {
            if (_adoptedReference != reference)
                return;
            if (GetPercentages(property) is not { } percentages)
                continue;
            var previous = property.GetBoxedValue(this);
            object value;
            try
            {
                value = StyleProperty.GetEvaluator(property).ResolveLayout(property, previous!, percentages, reference);
            }
            catch (ArgumentOutOfRangeException error) when (!HasLocalValue(property))
            {
                throw StyleSnapshot.Rejection(property, error, _styleSources![property]);
            }

            if (HasLocalValue(property))
                SetLocalValue(property, value);
            else
                SetStyleValue(property, value);
            if (!property.AreEqual(previous, value))
                notifications.Publish(this, property, previous, value);
        }
    }
}