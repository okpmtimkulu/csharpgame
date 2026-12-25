namespace GoLive.Studio.Compilation;

/// <summary>A message about a place in the player's code. Lines and columns start at 1.</summary>
/// <param name="Severity">error, warning or info.</param>
/// <param name="Source">compiler, sandbox or quality.</param>
public sealed record CodeIssue(string Severity, string Source, string Code, string Message, int Line, int Column, int EndLine, int EndColumn);

public sealed record CompiledModule(string Name, byte[] Assembly, byte[] Symbols, IReadOnlyList<CodeIssue> Issues, double Ms);

public sealed record CompileOutcome(CompiledModule? Module, IReadOnlyList<CodeIssue> Issues)
{
    public bool Success => Module is not null;
}

public sealed record CompletionItem(string Label, string Kind, string Detail, string Insert);

public sealed record HoverInfo(string Signature, string? Summary);
