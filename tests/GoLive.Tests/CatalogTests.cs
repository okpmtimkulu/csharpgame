using GoLive.Quests;
using GoLive.Quests.Checks;
using Xunit;

namespace GoLive.Tests;

public sealed class CatalogTests
{
    private static readonly QuestCatalog Catalog = QuestCatalog.Load();

    [Fact]
    public void The_plan_has_eight_sprints_and_every_ticket_is_complete()
    {
        Assert.Equal(8, Catalog.Sprints.Count);
        Assert.Equal(36, Catalog.Quests.Count);
        Assert.All(Catalog.Quests, q =>
        {
            Assert.True(q.Title.Length > 0 && q.Story.Length > 0 && q.Learn.Length > 0 && q.From.Length > 0 && q.UnlockText.Length > 0 && q.Tech.Count > 0 && q.Criteria.Count > 0, q.Id);
            if (q.Kind is not ("review" or "loadtest")) Assert.True(q.Starter.Length > 0 && q.Solution.Length > 0 && q.Hints.Count == 3, q.Id);
            if (q.Wingman is { } w) Assert.True(w.Code.Length > 0 && w.Answer >= 0 && w.Answer < w.Options.Count, q.Id);
        });
    }

    [Fact]
    public void Every_architecture_question_has_an_answer() => Assert.All(Catalog.Sprints, s =>
    {
        Assert.Equal(3, s.Board.Count);
        Assert.All(s.Board, q => Assert.True(q.Answer >= 0 && q.Answer < q.Options.Count && q.Explain.Length > 0 && q.Tech.Length > 0, q.Ask));
    });

    [Fact]
    public void Every_csharp_ticket_has_tests() =>
        Assert.Equal(Catalog.Quests.Where(q => q.Kind == "csharp").Select(q => q.Id).Order(), CSharpChecks.All.Keys.Order());

    [Fact]
    public void Review_findings_point_at_different_lines() => Assert.All(Catalog.Quests.Where(q => q.Review is not null), q =>
        Assert.Equal(q.Review!.Findings.Count, q.Review.Findings.Select(f => f.Line).Distinct().Count()));
}
