using System.Reflection;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace GoLive.Quests;

public sealed class Quest
{
    public string Id { get; set; } = "";
    public string Sprint { get; set; } = "";
    public string Title { get; set; } = "";
    /// <summary>csharp, angular, web, sql, infra, review or loadtest.</summary>
    public string Kind { get; set; } = "csharp";
    public string File { get; set; } = "Module.cs";
    /// <summary>The Monaco language id.</summary>
    public string Language { get; set; } = "csharp";
    /// <summary>Which deployable the code ends up in.</summary>
    public string Service { get; set; } = "";
    public int Xp { get; set; } = 100;
    /// <summary>story, bug or incident.</summary>
    public string Type { get; set; } = "story";
    public string From { get; set; } = "";
    public string Story { get; set; } = "";
    public List<string> Criteria { get; set; } = [];
    public List<ToolboxItem> Toolbox { get; set; } = [];
    public List<string> Hints { get; set; } = [];
    public string Learn { get; set; } = "";
    public List<string> Tech { get; set; } = [];
    /// <summary>What lights up when it ships: a phone screen, a back office app, or operations.</summary>
    public string Unlocks { get; set; } = "";
    public string UnlockText { get; set; } = "";
    public WingmanAdvice? Wingman { get; set; }
    public ReviewTask? Review { get; set; }

    [YamlIgnore] public int Number { get; set; }
    [YamlIgnore] public string Starter { get; set; } = "";
    [YamlIgnore] public string Solution { get; set; } = "";
}

public sealed class ToolboxItem
{
    public string Name { get; set; } = "";
    public string Note { get; set; } = "";
    public string? Code { get; set; }
}

/// <summary>A suggestion from the AI pair programmer. It is sometimes wrong, and noticing is worth XP.</summary>
public sealed class WingmanAdvice
{
    public string Say { get; set; } = "";
    /// <summary>True when the suggestion is safe to ship as it is.</summary>
    public bool Good { get; set; }
    public List<string> Options { get; set; } = [];
    public int Answer { get; set; }
    public string Explain { get; set; } = "";
    [YamlIgnore] public string Code { get; set; } = "";
}

/// <summary>A pull request to review: find the lines that should not be merged.</summary>
public sealed class ReviewTask
{
    public string Author { get; set; } = "";
    public string Description { get; set; } = "";
    public List<ReviewFinding> Findings { get; set; } = [];
}

public sealed class ReviewFinding
{
    /// <summary>Text that identifies the faulty line.</summary>
    public string Match { get; set; } = "";
    public string Title { get; set; } = "";
    public string Explain { get; set; } = "";
    [YamlIgnore] public int Line { get; set; }
}

public sealed class Sprint
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Goal { get; set; } = "";
    public List<BoardQuestion> Board { get; set; } = [];
    [YamlIgnore] public int Number { get; set; }
    [YamlIgnore] public List<Quest> Quests { get; set; } = [];
}

/// <summary>An architecture board question. Asked at the end of a sprint, the way an interviewer would.</summary>
public sealed class BoardQuestion
{
    public string Ask { get; set; } = "";
    public List<string> Options { get; set; } = [];
    public int Answer { get; set; }
    public string Explain { get; set; } = "";
    public string Tech { get; set; } = "";
}

public sealed class QuestCatalog
{
    private readonly Dictionary<string, Quest> _byId;

    public IReadOnlyList<Sprint> Sprints { get; }
    public IReadOnlyList<Quest> Quests { get; }

    private sealed class SprintFile
    {
        public List<SprintEntry> Sprints { get; set; } = [];
    }

    private sealed class SprintEntry
    {
        public string Id { get; set; } = "";
        public string Title { get; set; } = "";
        public string Goal { get; set; } = "";
        public List<string> Quests { get; set; } = [];
        public List<BoardQuestion> Board { get; set; } = [];
    }

    private QuestCatalog(IReadOnlyList<Sprint> sprints)
    {
        Sprints = sprints;
        Quests = [.. sprints.SelectMany(s => s.Quests)];
        _byId = Quests.ToDictionary(q => q.Id);
    }

    public Quest? Find(string id) => _byId.GetValueOrDefault(id);

    public static QuestCatalog Load()
    {
        var yaml = new DeserializerBuilder().WithNamingConvention(CamelCaseNamingConvention.Instance).Build();
        var names = typeof(QuestCatalog).Assembly.GetManifestResourceNames().ToDictionary(n => n.Replace('\\', '/'));

        var number = 0;
        var sprints = new List<Sprint>();
        foreach (var entry in Parse<SprintFile>("sprints.yaml").Sprints)
        {
            var sprint = new Sprint { Id = entry.Id, Title = entry.Title, Goal = entry.Goal, Board = entry.Board, Number = sprints.Count + 1 };
            foreach (var id in entry.Quests)
            {
                var quest = Parse<Quest>($"{id}/quest.yaml");
                (quest.Id, quest.Sprint, quest.Number) = (id, sprint.Id, ++number);
                quest.Starter = Find(id, "starter") ?? "";
                quest.Solution = Find(id, "solution") ?? "";
                if (quest.Wingman is { } wingman) wingman.Code = Find(id, "wingman") ?? quest.Solution;
                if (quest.Review is { } review)
                {
                    var lines = quest.Starter.Split('\n');
                    foreach (var finding in review.Findings)
                    {
                        finding.Line = Array.FindIndex(lines, l => l.Contains(finding.Match, StringComparison.Ordinal)) + 1;
                        if (finding.Line == 0) throw new InvalidDataException($"{id}: no line contains '{finding.Match}'.");
                    }
                }
                sprint.Quests.Add(quest);
            }
            sprints.Add(sprint);
        }
        return new QuestCatalog(sprints);

        string? Find(string id, string stem) => names.Keys.FirstOrDefault(n => n.StartsWith($"{id}/{stem}.", StringComparison.Ordinal)) is { } name ? Read(name) : null;

        T Parse<T>(string name)
        {
            try { return yaml.Deserialize<T>(Read(name)); }
            catch (YamlDotNet.Core.YamlException e) { throw new InvalidDataException($"{name}, line {e.Start.Line}: {e.InnerException?.Message ?? e.Message}", e); }
        }

        string Read(string name)
        {
            if (!names.TryGetValue(name, out var resource)) throw new FileNotFoundException($"The quest content '{name}' is missing.");
            using var reader = new StreamReader(Assembly.GetAssembly(typeof(QuestCatalog))!.GetManifestResourceStream(resource)!);
            return reader.ReadToEnd().ReplaceLineEndings("\n");
        }
    }
}
