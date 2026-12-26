using Microsoft.CodeAnalysis;

namespace PanguEngine.Generators;

/// <summary>Generates synchronized properties and their inherited wire layouts.</summary>
[Generator(LanguageNames.CSharp)]
public sealed class SyncedGenerator : IIncrementalGenerator
{
    /// <inheritdoc/>
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var results = context.SyntaxProvider.ForAttributeWithMetadataName(
            "PanguEngine.Network.Synchronization.SyncedAttribute",
            static (_, _) => true,
            static (source, token) => SyncedModel.Analyze(source, token));

        context.RegisterSourceOutput(results, static (output, result) =>
        {
            if (result.Error is { } error)
                output.ReportDiagnostic(error);
            else if (result.Hint is { } hint)
                output.AddSource(hint, result.Text!);
        });
    }
}
