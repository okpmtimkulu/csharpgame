using GoLive.Quests;
using GoLive.Quests.Checks;
using GoLive.Studio.Compilation;
using GoLive.Studio.Hosting;
using GoLive.Studio.Testing;
using Xunit;

namespace GoLive.Tests;

/// <summary>Proves that each C# ticket can be finished, that it is not already finished, and that Wingman's advice is labelled correctly.</summary>
public sealed class QuestTests
{
    private static readonly QuestCatalog Catalog = QuestCatalog.Load();
    private static readonly CodeCompiler Compiler = new();

    public static TheoryData<string> CSharpQuests => [.. Catalog.Quests.Where(q => q.Kind == "csharp").Select(q => q.Id)];
    public static TheoryData<string> CSharpQuestsWithAdvice => [.. Catalog.Quests.Where(q => q is { Kind: "csharp", Wingman: not null }).Select(q => q.Id)];

    private static async Task<(IReadOnlyList<CodeIssue> Issues, IReadOnlyList<TestOutcome> Tests)> TryAsync(string id, string code)
    {
        var outcome = Compiler.Compile(code, id, TestContext.Current.CancellationToken);
        Assert.True(outcome.Success, $"{id} does not compile:\n" + string.Join("\n", outcome.Issues.Select(i => $"  {i.Line}: {i.Code} {i.Message}")));
        var tests = await TestRunner.RunAsync(CSharpChecks.All[id], [new LoadedModule(outcome.Module!)], ct: TestContext.Current.CancellationToken);
        return (outcome.Issues, tests);
    }

    [Theory, MemberData(nameof(CSharpQuests))]
    public async Task The_reference_solution_passes_every_test_and_the_quality_gate(string id)
    {
        var (issues, tests) = await TryAsync(id, Catalog.Find(id)!.Solution);
        Assert.True(tests.All(t => t.Passed), string.Join("\n", tests.Where(t => !t.Passed).Select(t => $"{t.Name}: {t.Message}")));
        Assert.True(issues.Count == 0, string.Join("\n", issues.Select(i => $"{i.Line}: {i.Code} {i.Message}")));
    }

    [Theory, MemberData(nameof(CSharpQuests))]
    public async Task The_starting_code_compiles_but_is_not_finished(string id)
    {
        var (_, tests) = await TryAsync(id, Catalog.Find(id)!.Starter);
        Assert.Contains(tests, t => !t.Passed && !t.Bonus);
    }

    [Theory, MemberData(nameof(CSharpQuestsWithAdvice))]
    public async Task Wingman_advice_is_as_good_as_it_says(string id)
    {
        var wingman = Catalog.Find(id)!.Wingman!;
        Assert.InRange(wingman.Answer, 0, wingman.Options.Count - 1);
        var (issues, tests) = await TryAsync(id, wingman.Code);
        var ships = tests.All(t => t.Passed || t.Bonus) && issues.All(i => i.Severity != "error");
        Assert.True(ships == wingman.Good, $"Wingman's code {(ships ? "passes" : "fails")}, but the quest says good: {wingman.Good}.\n" + string.Join("\n", tests.Where(t => !t.Passed).Select(t => $"  {t.Name}: {t.Message}")));
    }
}
