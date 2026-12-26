using Microsoft.CodeAnalysis;

namespace PanguEngine.Generators;

internal static class SyncedDiagnostics
{
    internal static readonly DiagnosticDescriptor InvalidOwner = new(
        "PGSYNC001", "Invalid synchronized object",
        "'{0}' must belong to a partial class derived from SyncedObject with partial containing types",
        "Synchronization", DiagnosticSeverity.Error, true);

    internal static readonly DiagnosticDescriptor SplitLayout = new(
        "PGSYNC002", "Ambiguous synchronized field order",
        "Move '{0}' and all other [Synced] properties of this class into the same partial declaration",
        "Synchronization", DiagnosticSeverity.Error, true);

    internal static readonly DiagnosticDescriptor InvalidProperty = new(
        "PGSYNC003", "Invalid synchronized property",
        "'{0}' must be a non-indexed instance property with get and set; declare it partial or name a field definition and implement the setter",
        "Synchronization", DiagnosticSeverity.Error, true);

    internal static readonly DiagnosticDescriptor MissingCodec = new(
        "PGSYNC004", "No default synchronized field encoding",
        "'{0}' has no default encoding for '{1}'; specify a codec or field definition with [Synced(nameof(...))]",
        "Synchronization", DiagnosticSeverity.Error, true);

    internal static readonly DiagnosticDescriptor InvalidReference = new(
        "PGSYNC005", "Invalid synchronized field or codec reference",
        "'{0}' requires a local static readonly SyncedField<{1}, {2}> or, for a partial property, an accessible static readonly NetworkCodec<{2}> field or get-only property",
        "Synchronization", DiagnosticSeverity.Error, true);

    internal static readonly DiagnosticDescriptor DuplicateField = new(
        "PGSYNC007", "Duplicate synchronized field",
        "'{0}' registers field definition '{1}' more than once",
        "Synchronization", DiagnosticSeverity.Error, true);
}
