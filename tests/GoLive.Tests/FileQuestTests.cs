using GoLive.Quests;
using GoLive.Quests.Checks;
using Xunit;

namespace GoLive.Tests;

/// <summary>The SQL and infrastructure tickets: solutions pass, starters do not, and well-known mistakes are caught by the right check.</summary>
public sealed class FileQuestTests
{
    private static readonly QuestCatalog Catalog = QuestCatalog.Load();

    public static TheoryData<string> Files => [.. Catalog.Quests.Where(q => q.Kind is "sql" or "infra").Select(q => q.Id)];

    private static CheckRun Run(string id, string source) => Catalog.Find(id)!.Kind == "sql" ? SqlChecks.Run(id, source) : InfraChecks.Run(id, source);

    private static string Describe(CheckRun run) =>
        string.Join("\n", run.Issues.Select(i => $"line {i.Line}: {i.Message}").Concat(run.Tests.Where(t => !t.Passed).Select(t => $"{t.Name}: {t.Message}")));

    [Theory, MemberData(nameof(Files))]
    public void The_reference_solution_passes_every_check(string id)
    {
        var run = Run(id, Catalog.Find(id)!.Solution);
        Assert.True(run.Issues.Count == 0 && run.Tests.Count > 0 && run.Tests.All(t => t.Passed), Describe(run));
    }

    [Theory, MemberData(nameof(Files))]
    public void The_starting_file_is_readable_but_not_finished(string id)
    {
        var run = Run(id, Catalog.Find(id)!.Starter);
        Assert.Empty(run.Issues);
        Assert.Contains(run.Tests, t => !t.Passed && !t.Bonus);
    }

    /// <summary>Each row breaks a solution in one way, and names the one check that should notice.</summary>
    [Theory]
    [InlineData("sql-statement", "PostedAt, Id ROWS UNBOUNDED PRECEDING", "PostedAt", "same second")]
    [InlineData("sql-statement", "PostedAt < @To", "PostedAt <= @To", "@From is included")]
    [InlineData("sql-statement", "PostedAt >= @From", "PostedAt > @From", "@From is included")]
    [InlineData("sql-statement", "AccountId = @AccountId\n  AND ", "", "Only this account's")]
    [InlineData("sql-statement", "THEN -Amount", "THEN Amount", "Money in and money out")]
    [InlineData("sql-statement", "\nORDER BY PostedAt, Id;", ";", "Oldest first")]
    [InlineData("sql-schema", "DECIMAL(19,4)     NOT NULL", "FLOAT NOT NULL", "Amount is exact")]
    [InlineData("sql-schema", "BETWEEN 1 AND 28", "BETWEEN 1 AND 31", "DayOfMonth")]
    [InlineData("sql-schema", "DATE              NOT NULL", "DATE", "Nothing important")]
    [InlineData("sql-schema", "Amount > 0", "Amount >= 0", "Amount is exact")]
    [InlineData("sql-schema", " IDENTITY(1,1)", "", "Id numbers itself")]
    [InlineData("sql-schema", " CONSTRAINT DF_StandingOrders_IsActive DEFAULT 1", "", "sensible standing order")]
    [InlineData("sql-index", "(AccountId, PostedAt DESC)", "(PostedAt DESC, AccountId)", "seeks straight")]
    [InlineData("sql-index", "INCLUDE (Description, Amount)\n", "", "covers the query")]
    [InlineData("sql-index", "(AccountId, PostedAt DESC)\nINCLUDE (Description, Amount)", "(AccountId) INCLUDE (PostedAt, Description, Amount)", "No sorting")]
    [InlineData("dockerfile", "USER $APP_UID\n", "USER root\n", "root")]
    [InlineData("dockerfile", "[\"dotnet\", \"Kestrel.Bank.dll\"]", "dotnet Kestrel.Bank.dll", "stop signal")]
    [InlineData("dockerfile", "dotnet/sdk:10.0", "dotnet/sdk", "version tag")]
    [InlineData("dockerfile", "EXPOSE 8080", "ENV Api__Token=abc", "No secrets")]
    [InlineData("pipeline", "and(succeeded(), eq(variables['Build.SourceBranch'], 'refs/heads/main'))", "eq(variables['Build.SourceBranch'], 'refs/heads/main')", "waits for Build")]
    [InlineData("pipeline", "$(Build.BuildId)", "latest", "build id")]
    [InlineData("pipeline", "      - main\n", "      - main\n      - feature/*\n", "main changes")]
    [InlineData("pipeline", "command: test", "command: build", ".NET tests")]
    [InlineData("kubernetes", "maxUnavailable: 0", "maxUnavailable: 1", "capacity")]
    [InlineData("kubernetes", "kestrel-bank:1482", "kestrel-bank:latest", "exact tag")]
    [InlineData("kubernetes", "replicas: 3", "replicas: 2", "3 replicas")]
    [InlineData("kubernetes", "runAsNonRoot: true", "runAsNonRoot: false", "special rights")]
    [InlineData("bicep", "publicNetworkAccess: 'Disabled'", "publicNetworkAccess: 'Enabled'", "public internet")]
    [InlineData("bicep", "  parent: sql\n", "", "belongs to the server")]
    [InlineData("bicep", "httpsOnly: true", "httpsOnly: false", "modern HTTPS")]
    [InlineData("terraform", "\"Standard\"", "\"Basic\"", "supports topics")]
    [InlineData("terraform", "max_delivery_count                   = 5", "max_delivery_count = 2000", "dead-letter")]
    [InlineData("terraform", "backend \"azurerm\"", "backend \"local\"", "State is shared")]
    [InlineData("gitops", "selfHeal: true", "selfHeal: false", "Git wins")]
    [InlineData("gitops", "- setWeight: 10", "- setWeight: 50", "few clients go first")]
    public void A_common_mistake_is_caught(string id, string right, string wrong, string check)
    {
        var solution = Catalog.Find(id)!.Solution;
        Assert.Contains(right, solution, StringComparison.Ordinal);
        var run = Run(id, solution.Replace(right, wrong));
        Assert.True(run.Issues.Count == 0, Describe(run));
        Assert.True(run.Tests.Any(t => !t.Passed && !t.Bonus && t.Name.Contains(check, StringComparison.OrdinalIgnoreCase)), $"Expected a failure in '{check}', but got:\n{Describe(run)}");
    }

    /// <summary>Other correct answers. The checks look at the result, so they should not insist on one spelling.</summary>
    [Theory]
    [InlineData("sql-statement", "ORDER BY PostedAt, Id ROWS UNBOUNDED PRECEDING", "ORDER BY PostedAt, Id")]
    [InlineData("sql-statement", "FROM dbo.Transactions", "FROM [dbo].[Transactions]")]
    [InlineData("sql-schema", "IsActive      BIT               NOT NULL CONSTRAINT DF_StandingOrders_IsActive DEFAULT 1", "IsActive BIT NOT NULL CONSTRAINT DF_X DEFAULT (1), CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_Y DEFAULT SYSUTCDATETIME()")]
    [InlineData("sql-schema", "AccountId     INT               NOT NULL", "AccountId INT NOT NULL CONSTRAINT FK_B FOREIGN KEY REFERENCES dbo.Accounts (Id)")]
    [InlineData("sql-index", "PostedAt DESC", "PostedAt")]
    [InlineData("dockerfile", "aspnet:10.0-noble-chiseled-extra", "aspnet:10.0-noble-chiseled")]
    [InlineData("kubernetes", "maxUnavailable: 0", "maxUnavailable: 0%")]
    [InlineData("bicep", "location: location", "location: location // same region")]
    [InlineData("gitops", "- setWeight: 10\n        - pause:\n            duration: 5m", "- setWeight: 10\n        - pause: {}")]
    public void Another_right_answer_is_accepted(string id, string one, string other)
    {
        var solution = Catalog.Find(id)!.Solution;
        Assert.Contains(one, solution, StringComparison.Ordinal);
        var run = Run(id, solution.Replace(one, other));
        Assert.True(run.Issues.Count == 0 && run.Tests.All(t => t.Passed || t.Bonus), Describe(run));
    }

    [Theory]
    [InlineData("sql-statement", "SELEC PostedAt FROM dbo.Transactions")]
    [InlineData("kubernetes", "spec:\n  replicas: 3\n bad")]
    [InlineData("bicep", "resource api 'Microsoft.Web/sites@2023-12-01' = {\n  name: 'x'\n")]
    [InlineData("terraform", "resource \"a\" \"b\" {\n  name = \"x\n}")]
    [InlineData("dockerfile", "FORM x")]
    [InlineData("sql-index", "")]
    public void A_file_that_cannot_be_read_says_where(string id, string source)
    {
        var run = Run(id, source);
        Assert.NotEmpty(run.Issues);
        Assert.All(run.Issues, i => Assert.True(i.Line >= 1 && i.Message.Length > 0));
    }
}
