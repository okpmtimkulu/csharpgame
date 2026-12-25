using GoLive.Api.Game;
using GoLive.Api.Live;
using GoLive.InternalSystems;
using Kestrel.Bank;
using Microsoft.EntityFrameworkCore;

namespace GoLive.Api.Endpoints;

/// <summary>The screens the bank's own people use: CRM, KYC, AML, payments, ledger, cards, credit, treasury and functions.</summary>
public static class OfficeEndpoints
{
    public sealed record ReplyRequest(string Reply, bool Resolve);
    public sealed record DecisionRequest(string Decision);

    public static void Map(IEndpointRouteBuilder app)
    {
        var office = app.MapGroup("/api/office");

        office.MapGet("/crm", (LiveBank bank) =>
        {
            var crm = bank.Systems.Crm;
            var names = crm.Contacts.ToDictionary(c => c.Id, c => c.FullName);
            return new
            {
                contacts = crm.Contacts.Select(c => new { c.Id, c.FullName, c.Email, c.Mobile, c.Segment, owner = crm.Users.FirstOrDefault(u => u.Id == c.OwnerId)?.FullName, c.CreatedOn }),
                cases = crm.Cases.OrderByDescending(c => c.CreatedOn).Take(60).Select(c => new { c.Id, c.TicketNumber, c.Title, c.Description, c.Reply, c.Resolved, c.CreatedOn, customer = names.GetValueOrDefault(c.CustomerId) }),
            };
        });
        office.MapPost("/crm/cases/{id:guid}/reply", (Guid id, ReplyRequest request, LiveBank bank, GameService game) =>
        {
            if (string.IsNullOrWhiteSpace(request.Reply)) return Results.Problem("Write a reply first.", statusCode: 400);
            if (bank.Systems.Crm.ReplyToCase(id, request.Reply.Trim(), request.Resolve) is null) return Results.NotFound();
            return Results.Ok(new { badge = game.Earn("human-touch") });
        });

        office.MapGet("/kyc", (LiveBank bank) => bank.Systems.Kyc.All.Take(60));
        office.MapPost("/kyc/{id}/decision", (string id, DecisionRequest request, LiveBank bank) =>
            request.Decision is not ("Approved" or "Declined") ? Results.Problem("Choose Approved or Declined.", statusCode: 400)
            : bank.Systems.Kyc.Decide(id, request.Decision) is { } decided ? Results.Ok(decided) : Results.NotFound());

        office.MapGet("/aml", async (LiveBank bank, CancellationToken ct) =>
        {
            var alerts = bank.Systems.Aml.Alerts.Take(60).ToList();
            var ids = alerts.Select(a => a.ClientId).Distinct().ToList();
            var names = await bank.QueryAsync(db => db.Clients.Where(c => ids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.FullName, ct));
            return alerts.Select(a => new { a.AlertId, a.PaymentId, client = names.GetValueOrDefault(a.ClientId), a.RuleCode, a.Score, a.Reason, a.Amount, a.Status, a.At });
        });
        office.MapPost("/aml/{id}/decision", (string id, DecisionRequest request, LiveBank bank, GameService game) =>
            request.Decision is not ("Cleared" or "Reported") ? Results.Problem("Choose Cleared or Reported.", statusCode: 400)
            : bank.Systems.Aml.Decide(id, request.Decision) is null ? Results.NotFound()
            : Results.Ok(new { badge = game.Earn("watchdog") }));

        office.MapGet("/payments", (LiveBank bank) => bank.Systems.Hub.Instructions.Take(60).Select(i => new
        {
            i.InstructionId, i.Rail, i.Amount, i.CreditorName, i.CreditorAccount, i.Reference, i.At, status = i.StatusAt(DateTime.UtcNow),
        }));

        office.MapGet("/ledger", async (LiveBank bank, CancellationToken ct) => await bank.QueryAsync(async db =>
        {
            var totals = await db.Accounts.GroupBy(a => a.Kind).Select(g => new { kind = g.Key, accounts = g.Count(), balance = g.Sum(a => a.Balance) }).ToListAsync(ct);
            var latest = await db.Transactions.OrderByDescending(t => t.Id).Take(40)
                .Join(db.Accounts, t => t.AccountId, a => a.Id, (t, a) => new { t.Id, t.PostedAt, t.Amount, t.Description, t.Category, account = a.Number, a.ClientId })
                .Join(db.Clients, t => t.ClientId, c => c.Id, (t, c) => new { t.Id, t.PostedAt, t.Amount, t.Description, t.Category, t.account, client = c.FullName })
                .ToListAsync(ct);
            return new { totals = totals.OrderBy(t => t.kind), latest = latest.OrderByDescending(t => t.Id), transactions = await db.Transactions.CountAsync(ct), clients = await db.Clients.CountAsync(ct) };
        }));

        office.MapGet("/cards", async (LiveBank bank, CancellationToken ct) =>
        {
            var cards = await bank.QueryAsync(db => db.Cards.Join(db.Clients, c => c.ClientId, p => p.Id, (c, p) => new { c.Id, c.Nickname, c.Last4, c.Kind, c.IsFrozen, c.DailyLimit, client = p.FullName }).OrderBy(c => c.Id).ToListAsync(ct));
            return cards.Select(c => new { c.Id, c.Nickname, c.Last4, c.Kind, c.IsFrozen, c.DailyLimit, c.client, scheme = bank.Systems.Cards.Find(c.Id) });
        });

        office.MapGet("/credit", (LiveBank bank) => bank.Systems.CallsTo("credit-bureau").Reverse().Take(40).Select(c => new { c.At, c.Status, ms = Math.Round(c.Ms) }));

        office.MapGet("/treasury", (LiveBank bank) => new { rates = bank.Systems.Treasury.Rates, prices = bank.Systems.Market.Prices, calls = bank.Systems.CallsTo("treasury").Count });

        office.MapGet("/functions", async (LiveBank bank, CancellationToken ct) => new
        {
            functions = bank.Host.Functions.Functions,
            messages = bank.Telemetry.Bus.Reverse().Take(30),
            rewards = await bank.QueryAsync(db => db.Rewards.OrderByDescending(r => r.Id).Take(12).Select(r => new { r.Points, r.Reason, r.EarnedAt, r.ClientId }).ToListAsync(ct)),
        });
        office.MapPost("/functions/{name}/run", async (string name, LiveBank bank, CancellationToken ct) =>
        {
            if (bank.Host.Functions.Functions.FirstOrDefault(f => f.Name == name && f.Trigger == "timer") is null) return Results.NotFound();
            var before = await bank.QueryAsync(db => db.Transactions.CountAsync(t => t.Category == "Interest", ct));
            try { await bank.Host.Functions.RunTimerAsync(name, ct); }
            catch (Exception e) when (e is not OperationCanceledException) { return Results.Problem(GoLive.Studio.Hosting.BankHost.Explain(e), statusCode: 500); }
            var after = await bank.QueryAsync(db => db.Transactions.CountAsync(t => t.Category == "Interest", ct));
            return Results.Ok(new { posted = after - before });
        });
    }
}

/// <summary>The operations room.</summary>
public static class OpsEndpoints
{
    public sealed record ChaosRequest(string System, FaultMode Mode);

    public static void Map(IEndpointRouteBuilder app)
    {
        var ops = app.MapGroup("/api/ops");

        ops.MapGet("/", (LiveBank bank, LiveMetrics metrics, GameStore store, Release release) =>
        {
            var (requests, failures, p95) = metrics.Summary();
            var pods = release.Pods;
            return new
            {
                bank.Version, bank.StartedAt, database = bank.DatabaseName,
                canary = bank.CanaryVersion is { } canary ? new { version = canary, weight = bank.CanaryWeight } : null,
                requests, failures, p95,
                pods = Enumerable.Range(0, pods).Select(i => new { name = $"kestrel-bank-{PodSuffix(bank.Version, i)}", version = bank.Version }),
                services = metrics.Services(),
                series = metrics.Series(),
                deployments = store.Read(g => g.Deployments.ToList()),
                logs = bank.Telemetry.Logs.Reverse().Take(80),
            };
        });

        ops.MapGet("/traces", (LiveBank bank, LiveMetrics metrics) => bank.Telemetry.Requests.Reverse().Take(80).Select(t => new
        {
            id = t.TraceId, t.At, service = metrics.ServiceFor(t.Method, t.Route), t.Method, t.Path, t.Status, ms = Math.Round(t.Ms, 1), t.Caller, t.Error, spans = t.Spans.Count,
        }));
        ops.MapGet("/traces/{id}", (string id, LiveBank bank) => bank.Telemetry.Requests.LastOrDefault(t => t.TraceId == id) is { } trace
            ? Results.Ok(new { trace, logs = bank.Telemetry.Logs.Where(l => l.TraceId == id) }) : Results.NotFound());

        ops.MapGet("/routes", (LiveBank bank, GoLive.Quests.QuestCatalog catalog) => bank.Host.Routes.Select(r => new
        {
            r.Method, r.Pattern, r.Module, r.RequiresSignIn, ticket = catalog.Find(r.Module)?.Title ?? (r.Module == "lab" ? "Your lab" : "Platform team"), service = catalog.Find(r.Module)?.Service ?? r.Module,
        }));

        ops.MapPost("/chaos", (ChaosRequest request, LiveBank bank, ChaosMonkey chaos, GameService game) =>
        {
            if (!Systems.Names.Contains(request.System)) return Results.NotFound();
            chaos.Set(request.System, request.Mode);
            return Results.Ok(new { badge = request.Mode != FaultMode.Healthy && bank.Modules.Count > 1 ? game.Earn("monkey") : null, seconds = (int)ChaosMonkey.Duration.TotalSeconds });
        });
    }

    /// <summary>Looks like a pod name. The studio runs one process, so the pods are for the story.</summary>
    private static string PodSuffix(string version, int index)
    {
        var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"{version}/{index}")));
        return $"{hash[..6]}-{hash[6..11]}";
    }
}
