using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace GoLive.Studio.Compilation;

/// <summary>
/// Stops a ticket from touching the machine it runs on. This protects against accidents. It is not a security
/// boundary against a determined attacker, which is why the game only listens on localhost.
/// </summary>
internal static class ForbiddenApis
{
    private static readonly string[] Namespaces =
    [
        "System.IO", "System.Reflection", "System.Runtime.InteropServices", "System.Runtime.Loader", "System.Net.Sockets", "System.Net.NetworkInformation",
        "Microsoft.Win32", "Microsoft.Data.Sqlite", "Microsoft.Data.SqlClient", "SQLitePCL", "Microsoft.Extensions.Hosting", "Azure.Identity",
        "Microsoft.AspNetCore.Server", "Microsoft.Extensions.FileProviders", "Kestrel.Bank.Runtime", "Mono",
    ];

    private static readonly HashSet<string> Types =
    [
        "System.Environment", "System.AppDomain", "System.Activator", "System.GC", "System.Diagnostics.Process", "System.Diagnostics.ProcessStartInfo",
        "System.Threading.Thread", "System.Threading.ThreadPool", "System.Console", "Microsoft.AspNetCore.Builder.WebApplication", "Kestrel.Bank.SeedData",
    ];

    /// <summary>Harmless corners of otherwise closed namespaces.</summary>
    private static readonly HashSet<string> Allowed = ["System.IO.Stream", "System.IO.MemoryStream", "System.IO.IOException", "System.Reflection.MemberInfo"];

    public static IEnumerable<CodeIssue> Find(SyntaxTree tree, SemanticModel model, CancellationToken ct)
    {
        foreach (var name in tree.GetRoot(ct).DescendantNodes().OfType<SimpleNameSyntax>())
        {
            var symbol = model.GetSymbolInfo(name, ct).Symbol;
            var type = symbol as INamedTypeSymbol ?? symbol?.ContainingType;
            if (symbol is null || type is null || symbol is INamespaceSymbol) continue;

            var typeName = type.OriginalDefinition.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat.WithGenericsOptions(SymbolDisplayGenericsOptions.None));
            if (Allowed.Contains(typeName)) continue;
            var ns = type.ContainingNamespace?.ToDisplayString() ?? "";
            if (Types.Contains(typeName) || Namespaces.Any(n => ns == n || ns.StartsWith(n + ".", StringComparison.Ordinal)))
                yield return CodeCompiler.At(name.GetLocation(), "error", "sandbox", "KPB001",
                    $"'{type.Name}' is off limits. Bank modules reach the outside world through the services they are given: BankDb, IHttpClientFactory, IEventPublisher, ILogger.");
        }
    }
}
