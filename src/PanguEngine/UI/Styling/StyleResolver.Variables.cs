namespace PanguEngine.UI.Styling;

internal sealed partial class StyleResolver
{
    private readonly List<RuleEntry> _variableRules = [];

    internal bool HasVariables { get; private set; }

    private void InitializeVariableRules()
    {
        foreach (var entry in _rules)
        {
            if (entry.Rule.CssDeclarations.Any(declaration => declaration.IsCustomProperty))
                _variableRules.Add(entry);
        }
    }

    /// <summary>Shares a parent's variables between child resolutions during one style traversal.</summary>
    internal readonly record struct VariableScope(
        StyleResolver Resolver,
        long RegistryVersion,
        CssVariableEnvironment Environment);

    private VariableScope GetVariableScope(UIElement node, ref VariableScope parentScope)
    {
        if (_variableRules.Count == 0)
            return new(this, 0, CssVariableEnvironment.Empty);

        var version = CssRegistry.Version;
        var inherited = CssVariableEnvironment.Empty;
        if (node.Parent is { } parent)
        {
            if (parentScope.Resolver != this || parentScope.RegistryVersion != version)
                parentScope = new(this, version, ResolveVariables(parent));
            inherited = parentScope.Environment;
        }

        return new(this, version, ResolveVariables(node, inherited));
    }

    private CssVariableEnvironment ResolveVariables(UIElement node) =>
        ResolveVariables(node, node.Parent is { } parent ? ResolveVariables(parent) : CssVariableEnvironment.Empty);

    private CssVariableEnvironment ResolveVariables(UIElement node, CssVariableEnvironment parent)
    {
        Dictionary<string, (CascadeKey Key, StyleRule.CssDeclaration Declaration)>? winners = null;
        foreach (var entry in _variableRules)
        {
            var selectors = entry.Rule.Selectors;
            for (var selectorIndex = 0; selectorIndex < selectors.Count; selectorIndex++)
            {
                var selector = selectors[selectorIndex];
                if (!selector.TryMatch(node, out var typeDepth))
                    continue;
                for (var index = 0; index < entry.Rule.CssDeclarations.Count; index++)
                {
                    var declaration = entry.Rule.CssDeclarations[index];
                    if (!declaration.IsCustomProperty)
                        continue;
                    declaration = StyleRule.PrepareImportant(declaration);
                    var key = new CascadeKey(declaration.IsImportant, entry.Origin, selector.IdCount,
                        selector.ClassAndPseudoCount, typeDepth, entry.SheetIndex,
                        entry.DeclarationIndex + index);
                    winners ??= new(StringComparer.Ordinal);
                    if (!winners.TryGetValue(declaration.PropertyName, out var current) ||
                        current.Key.CompareTo(key) < 0)
                        winners[declaration.PropertyName] = (key, declaration);
                }
            }
        }

        if (winners is null)
            return parent;
        return CssVariableEnvironment.Create(parent,
            winners.ToDictionary(pair => pair.Key, pair => pair.Value.Declaration, StringComparer.Ordinal));
    }
}