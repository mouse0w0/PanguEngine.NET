using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace PanguEngine.Generators;

internal static class SyncedModel
{
    internal static (string? Hint, string? Text, Diagnostic? Error) Analyze(
        GeneratorAttributeSyntaxContext source, CancellationToken token)
    {
        if (source.TargetSymbol is not IPropertySymbol target)
            return default;

        target = target.PartialDefinitionPart ?? target;
        var type = target.ContainingType;
        var marker = source.Attributes[0].AttributeClass!;
        var properties = new List<(IPropertySymbol Symbol, AttributeData Attribute)>();
        foreach (var member in type.GetMembers())
        {
            if (member is not IPropertySymbol property || property.IsImplicitlyDeclared)
                continue;
            foreach (var attribute in property.GetAttributes())
            {
                if (!SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, marker))
                    continue;
                if (properties.Count == 0 && !SymbolEqualityComparer.Default.Equals(property, target))
                    return default;
                properties.Add((property, attribute));
                break;
            }
        }

        if (properties.Count == 0)
            return default;

        var block = Declaration(properties[0].Attribute, token);
        var root = marker.ContainingAssembly.GetTypeByMetadataName("PanguEngine.Network.Synchronization.SyncedObject");
        if (!IsOrDerivesFrom(type, root) || block.AncestorsAndSelf().OfType<TypeDeclarationSyntax>().Any(t =>
                !t.Modifiers.Any(SyntaxKind.PartialKeyword) || t.Modifiers.Any(SyntaxKind.FileKeyword)))
            return (null, null, Diagnostic.Create(SyncedDiagnostics.InvalidOwner, target.Locations[0], target.Name));

        foreach (var (property, attribute) in properties)
        {
            var declaration = Declaration(attribute, token);
            if (declaration.SyntaxTree != block.SyntaxTree || declaration.Span != block.Span)
                return (null, null, Diagnostic.Create(SyncedDiagnostics.SplitLayout, property.Locations[0], property.Name));
        }
        properties.Sort(static (a, b) =>
            a.Symbol.Locations[0].SourceSpan.Start.CompareTo(b.Symbol.Locations[0].SourceSpan.Start));

        var fieldType = marker.ContainingAssembly.GetTypeByMetadataName("PanguEngine.Network.Synchronization.SyncedField`2");
        var codecType = marker.ContainingAssembly.GetTypeByMetadataName("PanguEngine.Network.Serialization.NetworkCodec`1");
        var definitions = new HashSet<IFieldSymbol>(SymbolEqualityComparer.Default);
        var emitter = new SyncedEmitter(type, block);
        foreach (var (property, attribute) in properties)
        {
            token.ThrowIfCancellationRequested();
            var location = property.Locations[0];
            var arguments = attribute.ConstructorArguments;
            if (property.IsStatic || property.IsAbstract || property.GetMethod is null ||
                property.SetMethod is not { IsInitOnly: false } || !property.ExplicitInterfaceImplementations.IsEmpty ||
                property.PartialImplementationPart is not null ||
                property.DeclaringSyntaxReferences[0].GetSyntax(token) is not PropertyDeclarationSyntax syntax ||
                !property.IsPartialDefinition && (arguments.IsEmpty || !HasSetterBody(syntax)))
                return (null, null, Diagnostic.Create(SyncedDiagnostics.InvalidProperty, location, property.Name));

            if (arguments.IsEmpty)
            {
                var codec = DefaultCodec(property.Type.SpecialType);
                if (codec is null)
                    return (null, null, Diagnostic.Create(SyncedDiagnostics.MissingCodec, location, property.Name,
                        property.Type.ToDisplayString()));
                emitter.AddGeneratedProperty(property, syntax,
                    "global::PanguEngine.Network.Serialization.NetworkCodecs." + codec);
                continue;
            }

            var local = arguments.Length == 1;
            var provider = local ? type : arguments[0].Value as INamedTypeSymbol;
            var member = provider is { IsUnboundGenericType: false } && arguments[arguments.Length - 1].Value is string name
                ? provider.GetMembers(name).FirstOrDefault() : null;
            if (local && member is IFieldSymbol field && IsDefinition(field, fieldType, property))
            {
                if (!definitions.Add(field))
                    return (null, null, Diagnostic.Create(SyncedDiagnostics.DuplicateField, location, property.Name, field.Name));
                emitter.AddProperty(property, syntax, SyncedEmitter.Reference(field));
                continue;
            }
            if (property.IsPartialDefinition && member is not null &&
                IsCodec(member, codecType, property, source.SemanticModel.Compilation))
            {
                emitter.AddGeneratedProperty(property, syntax, SyncedEmitter.Reference(member));
                continue;
            }
            return (null, null, Diagnostic.Create(SyncedDiagnostics.InvalidReference, location, property.Name,
                type.ToDisplayString(), property.Type.ToDisplayString()));
        }

        return (emitter.Hint, emitter.Finish(), null);
    }

    private static TypeDeclarationSyntax Declaration(AttributeData attribute, CancellationToken token) =>
        attribute.ApplicationSyntaxReference!.GetSyntax(token).FirstAncestorOrSelf<TypeDeclarationSyntax>()!;

    private static bool IsOrDerivesFrom(INamedTypeSymbol? type, ITypeSymbol? ancestor)
    {
        for (; type is not null; type = type.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(type, ancestor))
                return true;
        }
        return false;
    }

    private static bool HasSetterBody(PropertyDeclarationSyntax syntax) =>
        syntax.AccessorList!.Accessors.Any(static a => a.IsKind(SyntaxKind.SetAccessorDeclaration) &&
            (a.Body is not null || a.ExpressionBody is not null));

    private static bool IsDefinition(IFieldSymbol field, INamedTypeSymbol? fieldType, IPropertySymbol property) =>
        field is { IsStatic: true, IsReadOnly: true, Type: INamedTypeSymbol definition } &&
        field.NullableAnnotation != NullableAnnotation.Annotated &&
        SymbolEqualityComparer.Default.Equals(definition.OriginalDefinition, fieldType) &&
        SymbolEqualityComparer.Default.Equals(property.ContainingType, definition.TypeArguments[0]) &&
        SymbolEqualityComparer.IncludeNullability.Equals(property.Type, definition.TypeArguments[1]);

    private static bool IsCodec(ISymbol member, INamedTypeSymbol? codecType, IPropertySymbol property,
        Compilation compilation)
    {
        if (!member.IsStatic || !member.CanBeReferencedByName || member.IsAbstract ||
            !compilation.IsSymbolAccessibleWithin(member, property.ContainingType))
            return false;
        for (var type = member.ContainingType; type is not null; type = type.ContainingType)
        {
            if (type.IsFileLocal)
                return false;
        }
        var value = member switch
        {
            IFieldSymbol { IsReadOnly: true } field => field.Type,
            IPropertySymbol { IsReadOnly: true, GetMethod: not null, ReturnsByRef: false } codec => codec.Type,
            _ => null
        };
        return value is INamedTypeSymbol { NullableAnnotation: not NullableAnnotation.Annotated } named &&
            SymbolEqualityComparer.Default.Equals(named.OriginalDefinition, codecType) &&
            SymbolEqualityComparer.IncludeNullability.Equals(property.Type, named.TypeArguments[0]);
    }

    private static string? DefaultCodec(SpecialType type) => type switch
    {
        SpecialType.System_Boolean => "Boolean",
        SpecialType.System_Byte => "Byte",
        SpecialType.System_SByte => "SByte",
        SpecialType.System_Int16 => "Int16",
        SpecialType.System_UInt16 => "UInt16",
        SpecialType.System_Int32 => "Int32",
        SpecialType.System_UInt32 => "UInt32",
        SpecialType.System_Int64 => "Int64",
        SpecialType.System_UInt64 => "UInt64",
        SpecialType.System_Single => "Single",
        SpecialType.System_Double => "Double",
        _ => null
    };
}
