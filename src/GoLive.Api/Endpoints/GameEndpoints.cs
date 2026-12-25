using GoLive.Api.Game;
using GoLive.Api.Live;
using GoLive.Quests;
using GoLive.Studio.Hosting;
using Microsoft.AspNetCore.SignalR;

namespace GoLive.Api.Endpoints;

public static class GameEndpoints
{
    public sealed record CodeRequest(string Code);
    public sealed record ShipRequest(string Code, string? Script, IReadOnlyList<BrowserCheck>? Checks);
    public sealed record AnswerRequest(int Answer);
    public sealed record LineRequest(int Line);
    public sealed record PlayerRequest(string? Name, bool? UnlockAll);

    private const int LongestCode = 60_000;

    public static void Map(IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api");
        api.MapGet("/game", (GameService game) => game.View());
        api.MapPut("/game", (PlayerRequest request, GameStore store, GameService game) =>
        {
            store.Update(g =>
            {
                if (request.Name is { } name) g.Player = name.Trim() is { Length: > 40 } text ? text[..40] : name.Trim();
                if (request.UnlockAll is { } unlock) g.UnlockAll = unlock;
            });
            return game.View();
        });
        api.MapPost("/game/reset", async (GameStore store, LiveBank bank, Release release, CancellationToken ct) =>
        {
            if (release.IsRunning) return Results.Problem("A release is running. Try again when it is done.", statusCode: 409);
            await bank.ResetAsync(ct);
            store.Reset();
            return Results.NoContent();
        });

        var quest = api.MapGroup("/quests/{id}").AddEndpointFilter(async (context, next) =>
        {
            var catalog = context.HttpContext.RequestServices.GetRequiredService<QuestCatalog>();
            var store = context.HttpContext.RequestServices.GetRequiredService<GameStore>();
            if (catalog.Find((string)context.HttpContext.GetRouteValue("id")!) is not { } found) return Results.NotFound();
            var open = store.Read(g => Rules.IsUnlocked(g, catalog, catalog.Sprints.First(s => s.Id == found.Sprint)));
            return open ? await next(context) : Results.Problem("This sprint has not started yet. Ship two tickets in the one before it.", statusCode: 423);
        });

        quest.MapGet("/", (string id, QuestCatalog catalog, GameService game) => Detail(catalog.Find(id)!, game.Progress(id)));

        quest.MapPut("/draft", (string id, CodeRequest request, GameService game) =>
        {
            if (request.Code.Length > LongestCode) return TooLong();
            game.Change(id, p => p.Draft = request.Code, quiet: true);
            return Results.NoContent();
        });

        quest.MapPost("/hint", (string id, QuestCatalog catalog, GameService game) =>
        {
            var hints = catalog.Find(id)!.Hints;
            game.Change(id, p => p.HintsUsed = Math.Min(p.HintsUsed + 1, hints.Count));
            return hints.Take(game.Progress(id).HintsUsed);
        });

        quest.MapPost("/solution", (string id, QuestCatalog catalog, GameService game) =>
        {
            var found = catalog.Find(id)!;
            if (found.Solution.Length == 0) return Results.NotFound();
            game.Change(id, p => p.SolutionSeen = true);
            return Results.Ok(new { code = found.Solution });
        });

        quest.MapPost("/wingman", (string id, QuestCatalog catalog, GameService game) =>
        {
            if (catalog.Find(id)!.Wingman is not { } wingman) return Results.NotFound();
            game.Change(id, p => p.WingmanAsked = true);
            return Results.Ok(ViewWingman(wingman, game.Progress(id)));
        });

        quest.MapPost("/wingman/answer", (string id, AnswerRequest request, QuestCatalog catalog, GameService game) =>
        {
            if (catalog.Find(id)!.Wingman is not { } wingman) return Results.NotFound();
            // The first answer counts.
            game.Change(id, p => (p.WingmanAsked, p.WingmanRight, p.WingmanAnswer) = (true, p.WingmanAnswer is null ? request.Answer == wingman.Answer : p.WingmanRight, p.WingmanAnswer ?? request.Answer));
            var badges = game.Refresh();
            return Results.Ok(new { wingman = ViewWingman(wingman, game.Progress(id)), badges });
        });

        quest.MapPost("/check", async (string id, CodeRequest request, QuestCatalog catalog, Release release, GameService game, CancellationToken ct) =>
        {
            var found = catalog.Find(id)!;
            if (found.Kind is not ("csharp" or "sql" or "infra")) return Results.Problem("This ticket is checked in the browser.", statusCode: 400);
            if (request.Code.Length > LongestCode) return TooLong();
            game.Change(id, p => { p.Draft = request.Code; p.Runs++; }, quiet: true);
            return Results.Ok(await release.CheckAsync(found, request.Code, ct));
        });

        quest.MapPost("/ship", async (string id, ShipRequest request, QuestCatalog catalog, Release release, GameService game, CancellationToken ct) =>
        {
            var found = catalog.Find(id)!;
            if (found.Kind is "review" or "loadtest") return Results.Problem("There is nothing to ship here.", statusCode: 400);
            if (request.Code.Length > LongestCode) return TooLong();
            game.Change(id, p => p.Draft = request.Code, quiet: true);
            return Results.Ok(await release.ShipAsync(found, request.Code, request.Script, request.Checks, ct));
        });

        quest.MapPost("/review", (string id, LineRequest request, QuestCatalog catalog, GameService game) =>
        {
            if (catalog.Find(id) is not { Review: { } review } found) return Results.NotFound();
            var finding = review.Findings.Find(f => f.Line == request.Line);
            game.Change(id, p =>
            {
                var list = finding is null ? p.ReviewWrong : p.ReviewFound;
                if (!list.Contains(request.Line)) list.Add(request.Line);
            }, quiet: true);
            var progress = game.Progress(id);
            Award? award = null;
            if (!progress.IsShipped && progress.ReviewFound.Count == review.Findings.Count)
                award = game.Complete(found, clean: true, starsOverride: progress.ReviewWrong.Count switch { 0 => 3, 1 => 2, _ => 1 });
            return Results.Ok(new { hit = finding is not null, review = ViewReview(review, progress), award });
        });

        quest.MapPost("/load-test", async (string id, QuestCatalog catalog, GameService game, LoadTest test, Release release, IHubContext<GameHub> hub, CancellationToken ct) =>
        {
            if (catalog.Find(id) is not { Kind: "loadtest" } found) return Results.NotFound();
            if (release.IsRunning) return Results.Problem("A release is running. Try again when it is done.", statusCode: 409);
            var report = await test.RunAsync(point => hub.Clients.All.SendAsync("load", point, ct), ct);
            var award = report.Passed ? game.Complete(found, report.Tests.All(t => t.Passed)) : null;
            return Results.Ok(new { report, award });
        });

        MapBoard(api);
        MapLab(api);
    }

    private static IResult TooLong() => Results.Problem("That is more code than any ticket here needs.", statusCode: 413);

    private static object Detail(Quest q, QuestProgress p) => new
    {
        q.Id, q.Number, q.Sprint, q.Title, q.Kind, q.File, q.Language, q.Service, q.Xp, q.Type, q.From, q.Story, q.Criteria, q.Toolbox, q.Learn, q.Tech, q.Unlocks, q.UnlockText, q.Starter,
        code = p.Draft ?? p.Shipped ?? q.Starter,
        shipped = p.IsShipped,
        shippedCode = p.Shipped,
        p.Stars,
        hints = q.Hints.Take(p.HintsUsed),
        hintCount = q.Hints.Count,
        p.SolutionSeen,
        hasSolution = q.Solution.Length > 0,
        hasWingman = q.Wingman is not null,
        wingman = q.Wingman is { } w && p.WingmanAsked ? ViewWingman(w, p) : null,
        review = q.Review is { } r ? ViewReview(r, p) : null,
    };

    private static object ViewWingman(WingmanAdvice w, QuestProgress p) => new
    {
        w.Say, w.Code, w.Options,
        chosen = p.WingmanAnswer,
        answer = p.WingmanAnswer is null ? (int?)null : w.Answer,
        right = p.WingmanRight,
        explain = p.WingmanAnswer is null ? null : w.Explain,
        good = p.WingmanAnswer is null ? (bool?)null : w.Good,
    };

    private static object ViewReview(ReviewTask r, QuestProgress p) => new
    {
        r.Author, r.Description,
        total = r.Findings.Count,
        found = r.Findings.Where(f => p.ReviewFound.Contains(f.Line)).Select(f => new { f.Line, f.Title, f.Explain }),
        wrong = p.ReviewWrong,
    };

    private static void MapBoard(IEndpointRouteBuilder api)
    {
        api.MapGet("/board/{sprint}", (string sprint, QuestCatalog catalog, GameStore store) =>
            catalog.Sprints.FirstOrDefault(s => s.Id == sprint) is { } found ? Results.Ok(View(found, store)) : Results.NotFound());

        api.MapPost("/board/{sprint}/{question:int}", (string sprint, int question, AnswerRequest request, QuestCatalog catalog, GameStore store, GameService game) =>
        {
            if (catalog.Sprints.FirstOrDefault(s => s.Id == sprint) is not { } found || question < 0 || question >= found.Board.Count) return Results.NotFound();
            store.Update(g => g.Board.TryAdd(Rules.BoardKey(found, question), new BoardAnswer(request.Answer, request.Answer == found.Board[question].Answer)));
            return Results.Ok(new { board = View(found, store), badges = game.Refresh() });
        });

        static object View(Sprint sprint, GameStore store) => new
        {
            sprint.Id, sprint.Title,
            questions = sprint.Board.Select((q, i) =>
            {
                var answer = store.Read(g => g.Board.GetValueOrDefault(Rules.BoardKey(sprint, i)));
                return new { q.Ask, q.Options, q.Tech, chosen = answer?.Answer, answer = answer is null ? (int?)null : q.Answer, explain = answer is null ? null : q.Explain };
            }),
        };
    }

    private const string LabStarter = """
        using Kestrel.Bank;
        using Microsoft.EntityFrameworkCore;

        // Your own corner of the bank. Everything you map here is online under /lab.
        public class LabModule : IBankModule
        {
            public void Map(IEndpointRouteBuilder app)
            {
                app.MapGet("/hello", (CurrentClient me) => Results.Ok(new { message = $"Hello {me.Name}" })).RequireAuthorization();

                app.MapGet("/biggest", async (BankDb db, CurrentClient me, CancellationToken ct) =>
                    await db.Transactions
                        .Where(t => db.Accounts.Any(a => a.Id == t.AccountId && a.ClientId == me.Id))
                        .OrderBy(t => t.Amount)
                        .Take(5)
                        .Select(t => new { t.Description, t.Amount, t.PostedAt })
                        .ToListAsync(ct)).RequireAuthorization();
            }
        }

        """;

    private static void MapLab(IEndpointRouteBuilder api)
    {
        api.MapGet("/lab", (GameStore store, LiveBank bank) => new
        {
            code = store.Read(g => g.Lab) ?? LabStarter,
            deployed = bank.Modules.ContainsKey(BankHost.LabName),
        });
        api.MapPost("/lab", async (CodeRequest request, Release release, CancellationToken ct) =>
            request.Code.Length > LongestCode ? TooLong() : Results.Ok(await release.DeployLabAsync(request.Code, ct)));
    }
}
