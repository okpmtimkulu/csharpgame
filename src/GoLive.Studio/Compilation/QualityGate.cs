using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace GoLive.Studio.Compilation;

/// <summary>
/// The static analysis step of the pipeline. Every rule is a mistake that has cost a real bank money or sleep.
/// Rules marked error block the release. The rest cost the "clean code" star.
/// </summary>
public static partial class QualityGate
{
    public static readonly IReadOnlyDictionary<string, string> Rules = new Dictionary<string, string>
    {
        ["KPB101"] = "Blocking on async code",
        ["KPB102"] = "async void",
        ["KPB103"] = "Floating point money",
        ["KPB104"] = "new HttpClient()",
        ["KPB105"] = "Empty catch block",
        ["KPB106"] = "SQL built from strings",
        ["KPB107"] = "Reading the system clock directly",
        ["KPB108"] = "Personal information in logs",
        ["KPB109"] = "Interpolated log message",
        ["KPB110"] = "Unfinished work",
    };

    public static IEnumerable<CodeIssue> Review(SyntaxTree tree, SemanticModel model, CancellationToken ct)
    {
        var root = tree.GetRoot(ct);
        foreach (var node in root.DescendantNodes())
        {
            var issue = node switch
            {
                MemberAccessExpressionSyntax access => CheckMember(access, model, ct),
                InvocationExpressionSyntax call => CheckCall(call, model, ct),
                MethodDeclarationSyntax { ReturnType: PredefinedTypeSyntax { Keyword.RawKind: (int)SyntaxKind.VoidKeyword } } m when m.Modifiers.Any(SyntaxKind.AsyncKeyword)
                    => Issue(m.Identifier.GetLocation(), "warning", "KPB102", "An 'async void' method cannot be awaited, and an exception inside it brings the process down. Return Task."),
                ObjectCreationExpressionSyntax creation when model.GetTypeInfo(creation, ct).Type is { Name: "HttpClient" }
                    => Issue(creation.GetLocation(), "warning", "KPB104", "Creating an HttpClient per call exhausts sockets under load. Ask IHttpClientFactory for one."),
                CatchClauseSyntax { Block.Statements.Count: 0 } c
                    => Issue(c.CatchKeyword.GetLocation(), "warning", "KPB105", "This catch block hides the failure. Handle it, log it, or let it through."),
                PropertyDeclarationSyntax p when IsMoney(p.Identifier.Text) && IsFloating(p.Type) => Money(p.Type, p.Identifier.Text),
                ParameterSyntax { Type: { } type } p when IsMoney(p.Identifier.Text) && IsFloating(type) => Money(type, p.Identifier.Text),
                VariableDeclarationSyntax v when IsFloating(v.Type) && v.Variables.Any(x => IsMoney(x.Identifier.Text)) => Money(v.Type, v.Variables[0].Identifier.Text),
                _ => null,
            };
            if (issue is not null) yield return issue;
        }

        foreach (var trivia in root.DescendantTrivia().Where(t => t.IsKind(SyntaxKind.SingleLineCommentTrivia) && t.ToString().Contains("TODO", StringComparison.Ordinal)))
            yield return Issue(trivia.GetLocation(), "warning", "KPB110", "There is still a TODO here. Finish it or delete the comment.");
    }

    private static CodeIssue? CheckMember(MemberAccessExpressionSyntax access, SemanticModel model, CancellationToken ct)
    {
        var name = access.Name.Identifier.Text;
        switch (name)
        {
            case "Result" when model.GetSymbolInfo(access, ct).Symbol?.ContainingType is { Name: "Task" or "ValueTask" }:
                return Issue(access.Name.GetLocation(), "warning", "KPB101", "'.Result' blocks a thread until the task finishes and can deadlock. Use await.");
            case "Now" or "UtcNow" or "Today" when model.GetSymbolInfo(access, ct).Symbol?.ContainingType is { Name: "DateTime" or "DateTimeOffset" }:
                return Issue(access.GetLocation(), "warning", "KPB107", $"'{access}' cannot be controlled in a test. Inject TimeProvider and call GetUtcNow().");
            default:
                return null;
        }
    }

    private static CodeIssue? CheckCall(InvocationExpressionSyntax call, SemanticModel model, CancellationToken ct)
    {
        if (call.Expression is not MemberAccessExpressionSyntax access) return null;
        var method = access.Name.Identifier.Text;
        var arguments = call.ArgumentList.Arguments;

        if (method is "Wait" or "GetResult" && model.GetSymbolInfo(call, ct).Symbol?.ContainingType.Name is "Task" or "TaskAwaiter" or "ValueTaskAwaiter")
            return Issue(access.Name.GetLocation(), "warning", "KPB101", $"'.{method}()' blocks a thread until the task finishes and can deadlock. Use await.");

        if (method is "FromSqlRaw" or "ExecuteSqlRaw" or "ExecuteSqlRawAsync" or "SqlQueryRaw" && arguments.Count > 0
            && arguments[0].Expression is InterpolatedStringExpressionSyntax or BinaryExpressionSyntax or IdentifierNameSyntax)
            return Issue(call.GetLocation(), "error", "KPB106", $"This builds SQL out of strings, which lets an attacker rewrite the query. Use LINQ, or {method.Replace("Raw", "")}($\"...\"), which turns each value into a parameter.");

        if (method.StartsWith("Log", StringComparison.Ordinal) && model.GetSymbolInfo(call, ct).Symbol is IMethodSymbol { ContainingType.Name: "LoggerExtensions" })
        {
            if (PersonalData().Match(call.ArgumentList.ToString()) is { Success: true } leak)
                return Issue(call.GetLocation(), "error", "KPB108", $"'{leak.Value}' is personal information and must never reach the logs. Log an id instead.");
            if (arguments.Any(a => a.Expression is InterpolatedStringExpressionSyntax { Contents: var parts } && parts.Any(p => p is InterpolationSyntax)))
                return Issue(call.GetLocation(), "warning", "KPB109", "An interpolated message loses its structure. Use a template such as LogInformation(\"Paid {Amount}\", amount) so the values can be searched.");
        }
        return null;
    }

    private static bool IsFloating(TypeSyntax type) => type.ToString().TrimEnd('?') is "double" or "float" or "Double" or "Single";

    private static bool IsMoney(string name) => MoneyName().IsMatch(name);

    private static CodeIssue Money(TypeSyntax type, string name) =>
        Issue(type.GetLocation(), "warning", "KPB103", $"'{name}' looks like money, and {type} cannot hold 0.10 exactly. Use decimal.");

    private static CodeIssue Issue(Location location, string severity, string code, string message) =>
        CodeCompiler.At(location, severity, "quality", code, message);

    [GeneratedRegex("amount|balance|price|total|fee|limit|value|cost|income|instal", RegexOptions.IgnoreCase)] private static partial Regex MoneyName();
    [GeneratedRegex(@"\b\w*(IdNumber|CardNumber|\bPan\b|Password|GovernmentId|AccountNumber)\b", RegexOptions.IgnoreCase)] private static partial Regex PersonalData();
}
