using GoLive.Quests;

namespace GoLive.Api.Game;

public sealed record Rank(string Title, int Xp);

public sealed record Badge(string Id, string Title, string How);

/// <summary>One line of the job description, and the tags that prove it.</summary>
public sealed record Skill(string Id, string Title, string From, string[] Tech);

public static class Rules
{
    public const int WingmanXp = 25;
    public const int BoardXp = 40;

    public static readonly Rank[] Ranks =
    [
        new("Graduate Engineer", 0),
        new("Junior Engineer", 500),
        new("Software Engineer", 1_500),
        new("Senior Software Engineer", 3_000),
        new("Technical Lead", 5_000),
        new("Solution Architect", 7_500),
        new("Principal Engineer", 10_000),
    ];

    public static readonly Badge[] Badges =
    [
        new("first-pulse", "First pulse", "Ship your first ticket"),
        new("clean-sheet", "Clean sheet", "Earn three stars on five tickets"),
        new("second-opinion", "Second opinion", "Judge five of Wingman's suggestions correctly"),
        new("sharp-eyes", "Sharp eyes", "Finish a code review without a wrong click"),
        new("polyglot", "Polyglot", "Ship C#, TypeScript, SQL and infrastructure code"),
        new("firefighter", "Firefighter", "Fix a production incident"),
        new("safety-net", "Safety net", "Have a release stopped by your own pipeline"),
        new("monkey", "Chaos monkey", "Break an internal system while clients are using the bank"),
        new("human-touch", "Human touch", "Answer a client's message from the CRM"),
        new("watchdog", "Watchdog", "Decide on an anti-money-laundering alert"),
        new("boardroom", "Boardroom", "Get all three architecture questions of a sprint right"),
        new("platform", "Paved road", "Finish every ticket in the platform sprint"),
        new("second-look", "Second look", "Improve a ticket that was already in production"),
        new("black-friday", "Black Friday", "Take the bank through its busiest day"),
        new("full-house", "Full house", "Ship every ticket"),
    ];

    public static readonly Skill[] Skills =
    [
        new("csharp", "C# and .NET", "Strong C#, .NET and .NET Core", ["csharp", "dotnet"]),
        new("rest", "RESTful APIs", "Design and build RESTful APIs", ["rest"]),
        new("microservices", "Microservices and integration", "Microservices, reusable components and system integration", ["microservices", "integration"]),
        new("internal", "D365, KYC and AML", "Integrate with D365, AML and KYC platforms", ["d365", "kyc", "aml"]),
        new("frontend", "Angular and TypeScript", "Angular, TypeScript, HTML and CSS, responsive UX", ["angular", "typescript", "html-css", "ux"]),
        new("sql", "SQL Server and Azure SQL", "Data modelling and performance optimisation", ["sql", "efcore"]),
        new("performance", "High availability", "Performance, resilience and high availability", ["performance", "resilience", "caching"]),
        new("azure", "Azure", "App Services, Functions and container-based solutions", ["azure", "app-service", "azure-functions", "servicebus"]),
        new("containers", "Docker and Kubernetes", "Containerisation and orchestration", ["docker", "kubernetes"]),
        new("devops", "Azure DevOps and CI/CD", "Pipelines, automated deployments and GitOps", ["azure-devops", "cicd", "devops", "gitops"]),
        new("iac", "Infrastructure as code", "Terraform or Bicep", ["iac", "bicep", "terraform"]),
        new("testing", "Testing and quality", "Unit, integration and regression testing", ["testing"]),
        new("security", "Secure coding", "Secure coding and code reviews", ["security", "code-review"]),
        new("support", "Production support", "Monitoring, logging and troubleshooting", ["monitoring"]),
        new("ways", "Ways of working", "Agile delivery, and critical judgement of AI tools", ["agile", "ai-tools"]),
    ];

    /// <summary>One star for shipping, one for doing it alone, one for leaving nothing to improve.</summary>
    public static int Stars(QuestProgress progress, bool clean) =>
        progress.SolutionSeen ? 1 : 1 + (progress.HintsUsed == 0 ? 1 : 0) + (clean ? 1 : 0);

    public static int Xp(Quest quest, int stars, bool solutionSeen) =>
        (int)Math.Round(quest.Xp * (solutionSeen ? 0.5 : 1 + 0.15 * (stars - 1)));

    public static int TotalXp(SaveGame game) =>
        game.Quests.Values.Sum(q => q.Xp + (q.WingmanRight ? WingmanXp : 0)) + game.Board.Values.Count(b => b.Right) * BoardXp;

    public static Rank RankFor(int xp) => Ranks.Last(r => r.Xp <= xp);

    public static string BoardKey(Sprint sprint, int question) => $"{sprint.Id}/{question}";

    public static bool IsUnlocked(SaveGame game, QuestCatalog catalog, Sprint sprint)
    {
        if (game.UnlockAll || sprint.Number == 1) return true;
        var previous = catalog.Sprints[sprint.Number - 2];
        return IsUnlocked(game, catalog, previous) && previous.Quests.Count(q => IsShipped(game, q.Id)) >= Math.Min(2, previous.Quests.Count);
    }

    public static bool IsShipped(SaveGame game, string quest) => game.Quests.TryGetValue(quest, out var p) && p.IsShipped;

    /// <summary>Badges that follow from the save game alone. The others are given out where they happen.</summary>
    public static IEnumerable<string> EarnedBadges(SaveGame game, QuestCatalog catalog)
    {
        var shipped = catalog.Quests.Where(q => IsShipped(game, q.Id)).ToList();
        if (shipped.Count > 0) yield return "first-pulse";
        if (game.Quests.Values.Count(q => q.Stars == 3) >= 5) yield return "clean-sheet";
        if (game.Quests.Values.Count(q => q.WingmanRight) >= 5) yield return "second-opinion";
        if (shipped.Any(q => q.Kind == "review" && game.Quests[q.Id].ReviewWrong.Count == 0)) yield return "sharp-eyes";
        if (new[] { "csharp", "angular", "sql", "infra" }.All(kind => shipped.Any(q => q.Kind == kind))) yield return "polyglot";
        if (shipped.Any(q => q.Type == "incident")) yield return "firefighter";
        if (catalog.Sprints.Any(s => s.Board.Count > 0 && Enumerable.Range(0, s.Board.Count).All(i => game.Board.GetValueOrDefault(BoardKey(s, i))?.Right == true))) yield return "boardroom";
        if (catalog.Sprints.First(s => s.Id == "platform").Quests.All(shipped.Contains)) yield return "platform";
        if (IsShipped(game, "go-live")) yield return "black-friday";
        if (shipped.Count == catalog.Quests.Count) yield return "full-house";
    }
}
