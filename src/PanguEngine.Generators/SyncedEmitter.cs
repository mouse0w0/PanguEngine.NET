using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace PanguEngine.Generators;

internal sealed class SyncedEmitter
{
    private const string Sync = "global::PanguEngine.Network.Synchronization";
    private const string Provider = Sync + ".ISyncedLayoutProvider";
    private const string Layout = Sync + ".SyncedLayout";
    private static readonly SymbolDisplayFormat TypeFormat = SymbolDisplayFormat.FullyQualifiedFormat
        .AddMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    private readonly StringBuilder _source = new();
    private readonly List<string> _generatedFields = new();
    private readonly List<string> _definitions = new();
    private readonly INamedTypeSymbol _type;
    private readonly string _owner;
    private readonly string _prefix = "__Synced";
    private int _indent;

    internal SyncedEmitter(INamedTypeSymbol type, TypeDeclarationSyntax declaration)
    {
        _type = type;
        _owner = type.ToDisplayString(TypeFormat);
        while (type.GetMembers().Any(m => m.Name.StartsWith(_prefix, StringComparison.Ordinal)))
            _prefix += "_";

        Line("#nullable enable");
        var ns = type.ContainingNamespace;
        var name = "";
        if (!ns.IsGlobalNamespace)
        {
            var namespaceName = ns.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat
                .WithGlobalNamespaceStyle(SymbolDisplayGlobalNamespaceStyle.Omitted));
            Line($"namespace {namespaceName};");
            _source.AppendLine();
            name = namespaceName.Replace("@", "") + ".";
        }
        var names = new Stack<string>();
        for (var current = type; current is not null; current = current.ContainingType)
            names.Push(current.MetadataName);
        Hint = name + string.Join("+", names) + ".Synced.g.cs";

        foreach (var part in declaration.AncestorsAndSelf().OfType<TypeDeclarationSyntax>().Reverse())
        {
            var kind = part.Keyword.Text;
            if (part is RecordDeclarationSyntax record && record.ClassOrStructKeyword.IsKind(SyntaxKind.StructKeyword))
                kind = "record struct";
            var parameters = part.TypeParameterList is { } list
                ? "<" + string.Join(", ", list.Parameters.Select(p => Modifiers(p.VarianceKeyword) + p.Identifier.Text)) + ">"
                : "";
            var provider = part == declaration ? " : " + Provider : "";
            Line($"{Modifiers(part.Modifiers)}{kind} {part.Identifier.Text}{parameters}{provider}");
            Open();
        }
    }

    internal string Hint { get; }

    internal static string Reference(ISymbol member) =>
        member.ContainingType.ToDisplayString(TypeFormat) + "." + Identifier(member.Name);

    internal void AddGeneratedProperty(IPropertySymbol property, PropertyDeclarationSyntax syntax, string codec)
    {
        var name = syntax.Identifier.Text;
        var valueType = property.Type.ToDisplayString(TypeFormat);
        var definition = _prefix + "_" + property.Name;
        _generatedFields.Add($"internal static readonly {Sync}.SyncedField<{_owner}, {valueType}> {definition} = new(");
        _generatedFields.Add($"    static o => o.{name}, static (o, value) => o.{name} = value, {codec});");
        AddProperty(property, syntax, $"{_prefix}Storage.{definition}");
    }

    internal void AddProperty(IPropertySymbol property, PropertyDeclarationSyntax syntax, string reference)
    {
        _definitions.Add(reference);
        if (!property.IsPartialDefinition)
            return;

        Line($"{Modifiers(syntax.Modifiers)}{property.Type.ToDisplayString(TypeFormat)} {syntax.Identifier.Text}");
        Open();
        foreach (var accessor in syntax.AccessorList!.Accessors)
        {
            var modifiers = Modifiers(accessor.Modifiers);
            Line(accessor.IsKind(SyntaxKind.GetAccessorDeclaration)
                ? $"{modifiers}get {{ EnsureThread(); return field; }}"
                : $"{modifiers}set => SetSynced({reference}, ref field, value);");
        }
        Close();
        _source.AppendLine();
    }

    internal string Finish()
    {
        var storage = _prefix + "Storage";
        Line($"static {Layout} {Provider}.Layout => {storage}.Value;");
        Line($"protected override {Layout} GetSyncedLayout() => {storage}.Value;");
        _source.AppendLine();
        Line($"private static class {storage}");
        Open();
        foreach (var line in _generatedFields)
            Line(line);
        var parent = _type.BaseType!.ToDisplayString(TypeFormat);
        Line($"internal static readonly {Layout} Value =");
        Line($"    {Layout}.Extend<{parent}>([{string.Join(", ", _definitions)}]);");
        while (_indent > 0)
            Close();
        return _source.ToString();
    }

    private static string Identifier(string name) => SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None ||
        SyntaxFacts.GetContextualKeywordKind(name) != SyntaxKind.None ? "@" + name : name;

    private static string Modifiers(SyntaxTokenList modifiers) => string.Concat(modifiers.Select(Modifiers));

    private static string Modifiers(SyntaxToken token) => token.RawKind == 0 ? "" : token.Text + " ";

    private void Open()
    {
        Line("{");
        _indent++;
    }

    private void Close()
    {
        _indent--;
        Line("}");
    }

    private void Line(string text) => _source.Append(' ', _indent * 4).AppendLine(text);
}
