using GoLive.Studio.Compilation;
using GoLive.Studio.Sql;
using GoLive.Studio.Testing;

namespace GoLive.Quests.Checks;

/// <summary>A small fact about the result, such as the size of an image. Shown next to the checks.</summary>
public sealed record Fact(string Label, string Value, string? Before = null);

/// <summary>The result of checking a SQL or infrastructure file.</summary>
public sealed record CheckRun(IReadOnlyList<CodeIssue> Issues, IReadOnlyList<TestOutcome> Tests)
{
    public QueryRun? Query { get; init; }
    public QueryRun? Baseline { get; init; }
    public IReadOnlyList<Fact> Facts { get; init; } = [];

    public static CheckRun Unreadable(string message, int line) => new([new CodeIssue("error", "compiler", "FILE", message, line, 1, line, 200)], []);
}

/// <summary>Collects checks one by one. A check passes when it has nothing to say.</summary>
internal sealed class CheckList(string kind)
{
    private readonly List<TestOutcome> _outcomes = [];

    public IReadOnlyList<TestOutcome> Outcomes => _outcomes;
    public bool Passed => _outcomes.All(o => o.Passed || o.Bonus);

    public void Add(string name, string? problem, bool bonus = false) => _outcomes.Add(new TestOutcome(name, kind, problem is null, bonus, problem, 0, [], []));

    /// <summary>Reports the first problem that applies.</summary>
    public void Add(string name, bool bonus, params ReadOnlySpan<(bool Wrong, string Message)> problems)
    {
        foreach (var (wrong, message) in problems)
            if (wrong) { Add(name, message, bonus); return; }
        Add(name, null, bonus);
    }
}
