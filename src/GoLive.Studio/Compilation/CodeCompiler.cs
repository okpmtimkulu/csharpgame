using System.Diagnostics;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.CodeAnalysis.Text;

namespace GoLive.Studio.Compilation;

/// <summary>Turns the player's C# into an assembly with Roslyn, and powers the editor's squiggles and completions.</summary>
public sealed class CodeCompiler
{
    private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.CSharp14);

    private static readonly CSharpCompilationOptions CompilationOptions = new(
        OutputKind.DynamicallyLinkedLibrary,
        optimizationLevel: OptimizationLevel.Debug,
        nullableContextOptions: NullableContextOptions.Enable,
        allowUnsafe: false,
        specificDiagnosticOptions: new Dictionary<string, ReportDiagnostic>
        {
            ["CS1701"] = ReportDiagnostic.Suppress, // assembly version unification
            ["CS1702"] = ReportDiagnostic.Suppress,
            ["CS8019"] = ReportDiagnostic.Suppress, // unnecessary using
            ["CS1591"] = ReportDiagnostic.Suppress,
        });

    /// <summary>The implicit usings every ticket gets, close to what the Web SDK gives a real project.</summary>
    private static readonly SyntaxTree GlobalUsings = CSharpSyntaxTree.ParseText(SourceText.From(string.Join('\n', new[]
    {
        "System", "System.Collections.Generic", "System.Linq", "System.Net.Http", "System.Net.Http.Json", "System.Threading",
        "System.Threading.Tasks", "Microsoft.AspNetCore.Builder", "Microsoft.AspNetCore.Http", "Microsoft.AspNetCore.Routing",
        "Microsoft.Extensions.DependencyInjection", "Microsoft.Extensions.Logging",
    }.Select(ns => $"global using global::{ns};")), System.Text.Encoding.UTF8), ParseOptions, "GlobalUsings.cs");

    private readonly Lazy<IReadOnlyList<MetadataReference>> _references = new(LoadReferences);

    /// <summary>Everything the editor should underline.</summary>
    public IReadOnlyList<CodeIssue> Analyze(string source, CancellationToken ct = default)
    {
        var (tree, compilation) = Prepare(source, "Analysis");
        return Inspect(tree, compilation, ct);
    }

    public CompileOutcome Compile(string source, string name, CancellationToken ct = default)
    {
        var watch = Stopwatch.StartNew();
        var assemblyName = $"{name}-{Guid.NewGuid():N}";
        var (tree, compilation) = Prepare(source, assemblyName);
        var issues = Inspect(tree, compilation, ct);
        // Quality findings block a release, not a test run.
        if (issues.Any(i => i is { Severity: "error", Source: not "quality" })) return new CompileOutcome(null, issues);

        var guarded = CSharpSyntaxTree.Create((CSharpSyntaxNode)new LoopGuardRewriter().Visit(tree.GetRoot(ct)), ParseOptions, "Module.cs", System.Text.Encoding.UTF8);
        using var assembly = new MemoryStream();
        using var symbols = new MemoryStream();
        var emitted = compilation.ReplaceSyntaxTree(tree, guarded)
            .Emit(assembly, symbols, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb), cancellationToken: ct);
        if (!emitted.Success)
            return new CompileOutcome(null, [.. issues, .. emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => ToIssue(d))]);

        return new CompileOutcome(new CompiledModule(name, assembly.ToArray(), symbols.ToArray(), issues, watch.Elapsed.TotalMilliseconds), issues);
    }

    private (SyntaxTree Tree, CSharpCompilation Compilation) Prepare(string source, string assemblyName)
    {
        var tree = CSharpSyntaxTree.ParseText(SourceText.From(source, System.Text.Encoding.UTF8), ParseOptions, "Module.cs");
        return (tree, CSharpCompilation.Create(assemblyName, [GlobalUsings, tree], _references.Value, CompilationOptions));
    }

    private static List<CodeIssue> Inspect(SyntaxTree tree, CSharpCompilation compilation, CancellationToken ct)
    {
        var issues = compilation.GetDiagnostics(ct)
            .Where(d => d.Severity >= DiagnosticSeverity.Warning && (d.Location.SourceTree == tree || d.Location == Location.None))
            .Select(ToIssue).ToList();

        var model = compilation.GetSemanticModel(tree);
        issues.AddRange(ForbiddenApis.Find(tree, model, ct));
        issues.AddRange(QualityGate.Review(tree, model, ct));
        return [.. issues.DistinctBy(i => (i.Code, i.Line, i.Column)).OrderBy(i => i.Severity == "error" ? 0 : 1).ThenBy(i => i.Line)];
    }

    private static CodeIssue ToIssue(Diagnostic d) =>
        At(d.Location, d.Severity == DiagnosticSeverity.Error ? "error" : "warning", "compiler", d.Id, d.GetMessage());

    internal static CodeIssue At(Location location, string severity, string source, string code, string message)
    {
        var span = location.GetLineSpan();
        return new CodeIssue(severity, source, code, message,
            span.StartLinePosition.Line + 1, span.StartLinePosition.Character + 1,
            span.EndLinePosition.Line + 1, span.EndLinePosition.Character + 1);
    }

    // ---- editor help ----

    public IReadOnlyList<CompletionItem> Complete(string source, int position, CancellationToken ct = default)
    {
        var (tree, compilation) = Prepare(source, "Completion");
        position = Math.Clamp(position, 0, source.Length);
        var model = compilation.GetSemanticModel(tree);
        var token = tree.GetRoot(ct).FindToken(Math.Max(0, position - 1));

        // Step back over a half-typed name to reach the dot, if there is one.
        var dot = token.IsKind(SyntaxKind.IdentifierToken) ? token.GetPreviousToken() : token;
        IEnumerable<ISymbol> symbols;
        if (dot.IsKind(SyntaxKind.DotToken))
        {
            var target = dot.Parent switch
            {
                MemberAccessExpressionSyntax access => access.Expression,
                MemberBindingExpressionSyntax { Parent: var p } => p?.FirstAncestorOrSelf<ConditionalAccessExpressionSyntax>()?.Expression,
                QualifiedNameSyntax qualified => qualified.Left,
                _ => (ExpressionSyntax?)null,
            };
            if (target is null) return [];
            var symbol = model.GetSymbolInfo(target, ct).Symbol;
            if (symbol is INamespaceSymbol ns)
            {
                symbols = ns.GetMembers().Where(m => m.DeclaredAccessibility == Accessibility.Public || m is INamespaceSymbol);
            }
            else
            {
                var type = symbol as ITypeSymbol ?? model.GetTypeInfo(target, ct).Type;
                if (type is null or IErrorTypeSymbol) return [];
                var isStatic = symbol is ITypeSymbol;
                symbols = model.LookupSymbols(position, type, includeReducedExtensionMethods: !isStatic)
                    .Where(s => isStatic ? s.IsStatic || s is ITypeSymbol : !s.IsStatic && s is not ITypeSymbol);
            }
        }
        else
        {
            symbols = model.LookupSymbols(position).Where(s => s is not INamespaceSymbol { IsGlobalNamespace: true });
        }

        return [.. symbols
            .Where(s => s.CanBeReferencedByName && !s.Name.StartsWith('<') && !IsHidden(s))
            .GroupBy(s => s.Name)
            .Select(g => (Symbol: g.First(), Count: g.Count()))
            .OrderBy(x => x.Symbol is ILocalSymbol or IParameterSymbol ? 0 : 1).ThenBy(x => x.Symbol.Name)
            .Take(400)
            .Select(x => new CompletionItem(x.Symbol.Name, KindOf(x.Symbol),
                x.Symbol.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat) + (x.Count > 1 ? $" (+{x.Count - 1})" : ""),
                x.Symbol.Name))];
    }

    public HoverInfo? Hover(string source, int position, CancellationToken ct = default)
    {
        var (tree, compilation) = Prepare(source, "Hover");
        if (position < 0 || position >= source.Length) return null;
        var model = compilation.GetSemanticModel(tree);
        var node = tree.GetRoot(ct).FindToken(position).Parent;
        if (node is null) return null;
        var info = model.GetSymbolInfo(node, ct);
        var symbol = info.Symbol ?? info.CandidateSymbols.FirstOrDefault() ?? model.GetDeclaredSymbol(node, ct);
        if (symbol is null or INamespaceSymbol) return null;
        var type = symbol switch { ILocalSymbol l => l.Type, _ => null };
        var text = symbol.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
        return new HoverInfo(type is null ? text : $"(local) {type.ToMinimalDisplayString(model, position)} {symbol.Name}", SummaryOf(symbol));
    }

    private static bool IsHidden(ISymbol symbol) =>
        symbol.ToDisplayString().StartsWith("Kestrel.Bank.Runtime", StringComparison.Ordinal)
        || symbol.GetAttributes().Any(a => a.AttributeClass?.Name == "EditorBrowsableAttribute" && a.ConstructorArguments is [{ Value: 1 }]);

    private static string KindOf(ISymbol symbol) => symbol switch
    {
        IMethodSymbol { IsExtensionMethod: true } or IMethodSymbol { ReducedFrom: not null } => "extension",
        IMethodSymbol => "method",
        IPropertySymbol => "property",
        IFieldSymbol { ContainingType.TypeKind: TypeKind.Enum } => "enumMember",
        IFieldSymbol => "field",
        IEventSymbol => "event",
        ILocalSymbol or IParameterSymbol => "variable",
        INamespaceSymbol => "namespace",
        ITypeSymbol { TypeKind: TypeKind.Interface } => "interface",
        ITypeSymbol { TypeKind: TypeKind.Enum } => "enum",
        ITypeSymbol => "class",
        _ => "text",
    };

    private static string? SummaryOf(ISymbol symbol)
    {
        var xml = symbol.GetDocumentationCommentXml();
        if (string.IsNullOrEmpty(xml)) return null;
        try
        {
            var summary = System.Xml.Linq.XElement.Parse($"<d>{xml}</d>").Descendants("summary").FirstOrDefault()?.Value;
            return summary is null ? null : string.Join(' ', summary.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        }
        catch (System.Xml.XmlException) { return null; }
    }

    // ---- references ----

    private static IReadOnlyList<MetadataReference> LoadReferences()
    {
        // The player's project references the shared framework, EF Core, the Functions worker, xUnit and the bank SDK.
        // The game's own assemblies stay out of sight.
        string[] hidden = ["GoLive.Api", "GoLive.Studio", "GoLive.Quests", "GoLive.InternalSystems", "GoLive.Tests", "Microsoft.CodeAnalysis", "Microsoft.SqlServer.TransactSql",
            "YamlDotNet", "Microsoft.AspNetCore.TestHost", "testhost", "Microsoft.TestPlatform", "Microsoft.VisualStudio", "xunit.v3.runner", "xunit.runner"];
        var trusted = (string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "";
        return [.. trusted.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(path => !hidden.Any(h => Path.GetFileNameWithoutExtension(path).StartsWith(h, StringComparison.OrdinalIgnoreCase)))
            .Select(path =>
            {
                var docs = Path.ChangeExtension(path, ".xml");
                return MetadataReference.CreateFromFile(path, documentation: File.Exists(docs) ? new XmlDocs(docs) : null);
            })];
    }

    /// <summary>Serves the comments from an assembly's XML documentation file.</summary>
    private sealed class XmlDocs(string path) : DocumentationProvider
    {
        private readonly Lazy<Dictionary<string, string>> _members = new(() =>
            System.Xml.Linq.XDocument.Load(path).Descendants("member")
                .Where(m => m.Attribute("name") is not null)
                .GroupBy(m => m.Attribute("name")!.Value)
                .ToDictionary(g => g.Key, g => string.Concat(g.First().Nodes())));

        protected override string GetDocumentationForSymbol(string documentationMemberID, System.Globalization.CultureInfo preferredCulture, CancellationToken cancellationToken = default) =>
            _members.Value.GetValueOrDefault(documentationMemberID, "");

        public override bool Equals(object? obj) => obj is XmlDocs other && other.Path == Path;
        public override int GetHashCode() => Path.GetHashCode(StringComparison.Ordinal);
        private string Path { get; } = path;
    }
}
