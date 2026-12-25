using GoLive.Api.Live;
using GoLive.Quests;

namespace GoLive.Api.Game;

public sealed record QuestSummary(string Id, int Number, string Title, string Kind, string Type, string Service, string From, int Xp, IReadOnlyList<string> Tech,
    string UnlockText, bool Shipped, int Stars, bool Started, int EarnedXp);

public sealed record BoardSummary(int Questions, int Answered, int Right);

public sealed record SprintSummary(string Id, int Number, string Title, string Goal, bool Unlocked, BoardSummary Board, IReadOnlyList<QuestSummary> Quests);

public sealed record BadgeView(string Id, string Title, string How, DateTime? EarnedAt);

public sealed record SkillView(string Id, string Title, string From, int Stars, int MaxStars, IReadOnlyList<string> Tickets);

public sealed record GameView(string Player, int Xp, string Rank, int RankXp, string? NextRank, int? NextRankXp, bool UnlockAll,
    IReadOnlyList<SprintSummary> Sprints, IReadOnlyList<BadgeView> Badges, IReadOnlyList<SkillView> Skills, IReadOnlyList<Rank> Ranks,
    IReadOnlyList<string> Unlocks, IReadOnlyDictionary<string, string> Components, int Clients, int Shipped, int Total, string Version, string Database);

/// <summary>What the player gets for a release.</summary>
public sealed record Award(int Xp, int Stars, int PreviousStars, bool First, string UnlockText, string Unlocks, IReadOnlyList<Badge> Badges, string? Promotion, string? NextSprint);

/// <summary>The rules of the game applied to the save game.</summary>
public sealed class GameService(GameStore store, QuestCatalog catalog, LiveBank bank)
{
    // The pilot grows with what the bank can do. This is the story's number, not a count of rows.
    private static readonly int[] ClientsBySprint = [24, 160, 1_200, 5_400, 18_000, 46_000, 98_000, 210_000];
    private const int ClientsAfterLaunch = 412_000;

    public GameView View() => store.Read(game =>
    {
        var xp = Rules.TotalXp(game);
        var rank = Rules.RankFor(xp);
        var next = Rules.Ranks.FirstOrDefault(r => r.Xp > xp);
        var sprints = catalog.Sprints.Select(s => new SprintSummary(s.Id, s.Number, s.Title, s.Goal, Rules.IsUnlocked(game, catalog, s),
            Board(game, s), [.. s.Quests.Select(q => Summarise(game, q))])).ToList();
        var shipped = catalog.Quests.Where(q => Rules.IsShipped(game, q.Id)).ToList();
        return new GameView(game.Player, xp, rank.Title, rank.Xp, next?.Title, next?.Xp, game.UnlockAll, sprints,
            [.. Rules.Badges.Select(b => new BadgeView(b.Id, b.Title, b.How, game.Badges.TryGetValue(b.Id, out var at) ? at : null))],
            [.. Rules.Skills.Select(s => ViewSkill(game, s))], Rules.Ranks,
            [.. shipped.Select(q => q.Unlocks).Distinct()],
            shipped.Where(q => game.Quests[q.Id].Script is not null).ToDictionary(q => q.Id, q => game.Quests[q.Id].Script!),
            Clients(game, shipped.Count), shipped.Count, catalog.Quests.Count, bank.Version, bank.DatabaseName);
    });

    private static BoardSummary Board(SaveGame game, Sprint sprint)
    {
        var answers = Enumerable.Range(0, sprint.Board.Count).Select(i => game.Board.GetValueOrDefault(Rules.BoardKey(sprint, i))).OfType<BoardAnswer>().ToList();
        return new BoardSummary(sprint.Board.Count, answers.Count, answers.Count(a => a.Right));
    }

    private static QuestSummary Summarise(SaveGame game, Quest q)
    {
        var p = game.Quests.GetValueOrDefault(q.Id);
        return new QuestSummary(q.Id, q.Number, q.Title, q.Kind, q.Type, q.Service, q.From, q.Xp, q.Tech, q.UnlockText,
            p?.IsShipped ?? false, p?.Stars ?? 0, p is { IsShipped: false } && (p.Draft is not null || p.ReviewFound.Count > 0), p?.Xp ?? 0);
    }

    private SkillView ViewSkill(SaveGame game, Skill skill)
    {
        var tickets = catalog.Quests.Where(q => q.Tech.Intersect(skill.Tech).Any()).ToList();
        return new SkillView(skill.Id, skill.Title, skill.From, tickets.Sum(q => game.Quests.GetValueOrDefault(q.Id)?.Stars ?? 0), tickets.Count * 3, [.. tickets.Select(q => q.Id)]);
    }

    private int Clients(SaveGame game, int shipped)
    {
        if (Rules.IsShipped(game, "go-live")) return ClientsAfterLaunch;
        if (shipped == 0) return 0;
        var step = Math.Min(shipped * (ClientsBySprint.Length - 1.0) / catalog.Quests.Count, ClientsBySprint.Length - 1.001);
        var (from, to) = (ClientsBySprint[(int)step], ClientsBySprint[(int)step + 1]);
        return (int)(from * Math.Pow((double)to / from, step - Math.Floor(step)));
    }

    /// <summary>Records a release and works out everything it earns.</summary>
    public Award Complete(Quest quest, bool clean, int? starsOverride = null, Action<QuestProgress>? change = null) => store.Update(game =>
    {
        var before = Rules.RankFor(Rules.TotalXp(game)).Title;
        var openBefore = catalog.Sprints.Count(s => Rules.IsUnlocked(game, catalog, s));
        var progress = game.Quests.TryGetValue(quest.Id, out var existing) ? existing : game.Quests[quest.Id] = new QuestProgress();
        change?.Invoke(progress);

        var first = !progress.IsShipped;
        var previous = progress.Stars;
        var stars = Math.Max(previous, starsOverride ?? Rules.Stars(progress, clean));
        var xp = Math.Max(progress.Xp, Rules.Xp(quest, stars, progress.SolutionSeen));
        var gained = xp - progress.Xp;
        (progress.Stars, progress.Xp, progress.ShippedAt) = (stars, xp, progress.ShippedAt ?? DateTime.UtcNow);
        progress.Releases++;

        var extra = !first && stars > previous ? ["second-look"] : Array.Empty<string>();
        var badges = Grant(game, [.. Rules.EarnedBadges(game, catalog), .. extra]);
        var after = Rules.RankFor(Rules.TotalXp(game)).Title;
        var opened = catalog.Sprints.LastOrDefault(s => Rules.IsUnlocked(game, catalog, s));
        return new Award(gained, stars, previous, first, quest.UnlockText, quest.Unlocks, badges, after == before ? null : after,
            opened is not null && opened.Number > openBefore ? opened.Title : null);
    });

    public QuestProgress Progress(string quest) => store.Read(game => game.Quests.GetValueOrDefault(quest) ?? new QuestProgress());

    public void Change(string quest, Action<QuestProgress> change, bool quiet = false)
    {
        void Apply(SaveGame game) => change(game.Quests.TryGetValue(quest, out var p) ? p : game.Quests[quest] = new QuestProgress());
        if (quiet) store.Quietly(Apply); else store.Update(Apply);
    }

    /// <summary>Gives out a badge that is earned by doing something, and returns it the first time.</summary>
    public Badge? Earn(string badge) => store.Read(game => game.Badges.ContainsKey(badge)) ? null : store.Update(game => Grant(game, [badge]).FirstOrDefault());

    public IReadOnlyList<Badge> Refresh() => store.Update(game => Grant(game, [.. Rules.EarnedBadges(game, catalog)]));

    private static List<Badge> Grant(SaveGame game, IReadOnlyList<string> earned)
    {
        var fresh = earned.Distinct().Where(id => game.Badges.TryAdd(id, DateTime.UtcNow)).ToList();
        return [.. Rules.Badges.Where(b => fresh.Contains(b.Id))];
    }
}
