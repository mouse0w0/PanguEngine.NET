using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using PanguEngine.Network.Synchronization;
using Xunit;

namespace PanguEngine.Generators.Tests;

public sealed class SyncedGeneratorTests
{
    private static readonly CSharpParseOptions Options = new(LanguageVersion.CSharp14);
    private static readonly MetadataReference[] References = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator).Append(typeof(SyncedObject).Assembly.Location).Distinct(StringComparer.OrdinalIgnoreCase)
        .Select(path => MetadataReference.CreateFromFile(path)).ToArray();

    private static (Compilation Output, Diagnostic[] Diagnostics) Generate(string name, string[] sources,
        params MetadataReference[] extra)
    {
        var input = CSharpCompilation.Create(name,
            sources.Select((text, i) => CSharpSyntaxTree.ParseText(text, Options, $"Part{i}.cs")),
            References.Concat(extra), new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable));
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            new[] { new SyncedGenerator().AsSourceGenerator() }, parseOptions: Options);
        driver.RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics);
        return (output, diagnostics.ToArray());
    }

    private static Compilation Compile(string name, string[] sources, params MetadataReference[] extra)
    {
        var (output, diagnostics) = Generate(name, sources, extra);
        Assert.Empty(diagnostics);
        Assert.DoesNotContain(output.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
        return output;
    }

    [Fact]
    public void DerivedModExtendsCompiledParentAcrossAnEmptyClass()
    {
        var parent = Compile("ParentMod", ["""
            using PanguEngine.Network.Synchronization;
            public abstract partial class Living : SyncedObject
            {
                protected override bool IsAuthoritative => true;
                [Synced] public partial double Health { get; internal set; } = 20d;
            }
            public abstract class Animal : Living;
            """]);
        using var image = new MemoryStream();
        var emitted = parent.Emit(image, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
        var child = Compile("ChildMod", ["""
            using PanguEngine.Network.Synchronization;
            public sealed partial class Cow : Animal
            {
                [Synced] public partial int Age { get; private set; }
            }
            """], MetadataReference.CreateFromImage(image.ToArray()));
        Assert.Single(parent.SyntaxTrees.Skip(1));
        Assert.Single(child.SyntaxTrees.Skip(1));
    }

    [Fact]
    public void StandaloneObjectCanExtendACompiledLayoutAndReuseAnExternalCodec()
    {
        var parent = Compile("SharedData", ["""
            using PanguEngine.Network.Serialization;
            using PanguEngine.Network.Synchronization;
            public static class Shared
            {
                public static NetworkCodec<string> Text { get; } = NetworkCodecs.String(32);
            }
            public abstract partial class BaseData : SyncedObject
            {
                [Synced] public partial byte Mode { get; set; }
            }
            """]);
        using var image = new MemoryStream();
        var emitted = parent.Emit(image, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
        Compile("ModData", ["""
            using PanguEngine.Network.Synchronization;
            public sealed partial class Data(bool authority) : BaseData
            {
                protected override bool IsAuthoritative => authority;
                [Synced(typeof(Shared), nameof(Shared.Text))] public partial string Name { get; set; } = "";
                [Synced(typeof(Shared), nameof(Shared.Text))] public partial string Title { get; set; } = "";
            }
            """], MetadataReference.CreateFromImage(image.ToArray()));
    }

    [Theory]
    [InlineData("static NetworkCodec<int> C = NetworkCodecs.Int32;", "nameof(C)")]
    [InlineData("static NetworkCodec<int> C { get; set; } = NetworkCodecs.Int32;", "nameof(C)")]
    [InlineData("static readonly NetworkCodec<int>? C = null;", "nameof(C)")]
    [InlineData("", "typeof(NetworkCodecs), nameof(NetworkCodecs.UInt32)")]
    [InlineData("", "typeof(Other), \"Private\"")]
    [InlineData("", "typeof(Other), nameof(Other.Field)")]
    public void RejectsInvalidCodecReferences(string declaration, string reference)
    {
        AssertDiagnostic("PGSYNC005", "X", $$"""
            static class Other
            {
                private static readonly NetworkCodec<int> Private = NetworkCodecs.Int32;
                public static readonly SyncedField<A, int> Field = null!;
            }
            abstract partial class A : SyncedObject
            {
                {{declaration}}
                [Synced({{reference}})] public partial int X { get; set; }
            }
            """);
    }

    [Fact]
    public void DefinitionsAndCodecsCanBeDeclaredInAnotherFileInEitherOrder()
    {
        const string properties = """
            using PanguEngine.Network.Synchronization;
            partial class A : SyncedObject
            {
                protected override bool IsAuthoritative => true;
                [Synced] public partial bool Visible { get; set; }
                [Synced(nameof(@event))] public partial string Label { get; set; } = "";
                [Synced(nameof(CountField))]
                public int Count
                {
                    get;
                    set => SetSynced(CountField, ref field, value);
                }
            }
            """;
        const string codec = """
            using PanguEngine.Network.Serialization;
            using PanguEngine.Network.Synchronization;
            partial class A
            {
                private static readonly NetworkCodec<string> @event = NetworkCodecs.String(24);
                private static readonly SyncedField<A, int> CountField = new(
                    static a => a.Count, static (a, value) => a.Count = value, NetworkCodecs.VarInt32);
            }
            """;
        static (string Path, string Text) Output(string[] files)
        {
            var tree = Assert.Single(Compile("OrderedMod", files).SyntaxTrees.Skip(files.Length));
            return (tree.FilePath, tree.GetText().ToString());
        }
        Assert.Equal(Output([properties, codec]), Output([codec, properties]));
    }

    [Fact]
    public void NestedGenericTypesSupportPrimitiveFieldsAndEscapedNames()
    {
        Compile("PrimitiveMod", ["""
            using PanguEngine.Network.Synchronization;
            namespace Mods.@public;
            public static partial class Container<T> where T : class
            {
                public abstract partial class Unit : SyncedObject
                {
                    [Synced] public partial bool @event { get; set; }
                    [Synced] internal partial byte B { get; set; }
                    [Synced] internal partial sbyte C { get; set; }
                    [Synced] internal partial short D { get; set; }
                    [Synced] internal partial ushort E { get; set; }
                    [Synced] internal partial int F { get; set; }
                    [Synced] internal partial uint G { get; set; }
                    [Synced] internal partial long H { get; set; }
                    [Synced] internal partial ulong I { get; set; }
                    [Synced] internal partial float J { get; set; }
                    [Synced] public partial double K { private get; set; }
                }
            }
            """]);
    }

    [Fact]
    public void RejectsSplitDeclarationsInEitherCompilationOrder()
    {
        const string a = "using PanguEngine.Network.Synchronization; abstract partial class A : SyncedObject { [Synced] public partial int X { get; set; } }";
        const string second = "partial class A { [Synced] public partial int Y { get; set; } }";
        const string b = "using PanguEngine.Network.Synchronization; " + second;
        foreach (string[] files in new string[][] { [a, b], [b, a], [a + second] })
        {
            var (output, diagnostics) = Generate("SplitMod", files);
            var diagnostic = Assert.Single(diagnostics);
            Assert.Equal("PGSYNC002", diagnostic.Id);
            Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
            Assert.True(diagnostic.Location.IsInSource);
            Assert.Empty(output.SyntaxTrees.Skip(files.Length));
        }
    }

    [Theory]
    [InlineData("partial class A")]
    [InlineData("class A : SyncedObject")]
    [InlineData("class Outer { partial class A : SyncedObject", "}")]
    public void RequiresPartialSyncedObjectAndPartialContainers(string declaration, string end = "")
    {
        AssertDiagnostic("PGSYNC001", "X", declaration + " { [Synced] public partial int X { get; set; } }" + end);
    }

    [Theory]
    [InlineData("SyncedField<A, int>")]
    [InlineData("SyncedField<A, int>[]")]
    public void FieldDefinitionsCannotDeclareLayoutEntries(string type)
    {
        var (output, diagnostics) = Generate("FieldMod", [$$"""
            using PanguEngine.Network.Synchronization;
            abstract partial class A : SyncedObject
            {
                [Synced] static readonly {{type}} F = null!;
            }
            """]);
        Assert.Empty(diagnostics);
        Assert.Contains(output.GetDiagnostics(TestContext.Current.CancellationToken),
            d => d.Id == "CS0592" && d.Location.IsInSource);
        Assert.Single(output.SyntaxTrees);
    }

    [Theory]
    [InlineData("PGSYNC003", "[Synced] public int X { get; set; }")]
    [InlineData("PGSYNC003", "[Synced] public int X { get; set => field = value; }")]
    [InlineData("PGSYNC003", "static readonly SyncedField<A, int> F = null!; [Synced(nameof(F))] public int X { get => field; set; }")]
    [InlineData("PGSYNC003", "static readonly SyncedField<A, int> F = null!; [Synced(nameof(F))] public int this[int i] { get => i; set { } }", "this")]
    [InlineData("PGSYNC003", "[Synced] public partial int X { get; }")]
    [InlineData("PGSYNC003", "[Synced] public partial int X { set; }")]
    [InlineData("PGSYNC003", "[Synced] public partial int X { get; init; }")]
    [InlineData("PGSYNC003", "[Synced] public static partial int X { get; set; }")]
    [InlineData("PGSYNC003", "[Synced] public partial int X { get; set; } public partial int X { get => 1; set { } }")]
    [InlineData("PGSYNC004", "[Synced] public partial string X { get; set; }")]
    [InlineData("PGSYNC005", "[Synced(\"Absent\")] public partial int X { get; set; }")]
    [InlineData("PGSYNC005", "static readonly NetworkCodec<int> C = NetworkCodecs.Int32; [Synced(nameof(C))] public int X { get; set => field = value; }")]
    [InlineData("PGSYNC005", "static readonly NetworkCodec<string> C = NetworkCodecs.String(8); [Synced(nameof(C))] public partial string? X { get; set; }")]
    [InlineData("PGSYNC005", "static SyncedField<A, int> F = null!; [Synced(nameof(F))] public partial int X { get; set; }")]
    [InlineData("PGSYNC005", "static readonly SyncedField<A, byte> F = null!; [Synced(nameof(F))] public partial int X { get; set; }")]
    [InlineData("PGSYNC005", "static readonly SyncedField<SyncedObject, int> F = null!; [Synced(nameof(F))] public partial int X { get; set; }")]
    [InlineData("PGSYNC005", "static readonly SyncedField<A, int>[] F = []; [Synced(nameof(F))] public int X { get; set => field = value; }")]
    [InlineData("PGSYNC007", "static readonly SyncedField<A, int> F = null!; [Synced(nameof(F))] public int Y { get; set => SetSynced(F, ref field, value); } [Synced(nameof(F))] public partial int X { get; set; }")]
    public void InvalidMemberReportsTheExactDeclaration(string id, string members, string member = "X")
    {
        AssertDiagnostic(id, member, "abstract partial class A : SyncedObject { " + members + " }");
    }

    private static void AssertDiagnostic(string id, string member, string declaration)
    {
        var (output, diagnostics) = Generate("InvalidMod", ["""
            using PanguEngine.Network.Serialization;
            using PanguEngine.Network.Synchronization;

            """ + declaration]);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(id, diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.True(diagnostic.Location.IsInSource);
        var source = Assert.Single(output.SyntaxTrees);
        Assert.Same(source, diagnostic.Location.SourceTree);
        Assert.Equal(member, source.GetText().ToString(diagnostic.Location.SourceSpan));
    }
}
