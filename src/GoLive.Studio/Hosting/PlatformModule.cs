using System.Text.Json;
using Kestrel.Bank;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GoLive.Studio.Hosting;

/// <summary>
/// The parts of the bank another team already built. They call into the player's code, so each only appears once
/// the ticket behind it has shipped.
/// </summary>
internal static class PlatformModule
{
    public sealed record TapRequest(string Merchant, string Mcc, decimal Amount, string? Currency, string? CountryCode, bool TravelMode, DateTime? At);

    public static void Map(IEndpointRouteBuilder app, BankHostOptions options, bool hasCardProgram, bool hasFunctions)
    {
        if (hasCardProgram) app.MapPost("/cards/{id:int}/tap", TapAsync).RequireAuthorization();
        if (hasFunctions) app.MapGet("/rewards", RewardsAsync).RequireAuthorization();
        if (options.Statement is { } statement)
            app.MapGet("/statements/{accountId:int}", (int accountId, string month, BankDb db, CurrentClient me, CancellationToken ct) =>
                StatementAsync(statement, accountId, month, db, me, ct)).RequireAuthorization();
    }

    private static async Task<IResult> TapAsync(int id, TapRequest tap, BankDb db, CurrentClient me, ICardProgram program, IEventPublisher events, TimeProvider clock, CancellationToken ct)
    {
        var card = await db.Cards.FirstOrDefaultAsync(c => c.Id == id && c.ClientId == me.Id, ct);
        if (card is null) return Results.NotFound();
        if (tap.Amount <= 0) return Results.Problem("The amount must be positive.", statusCode: 400);

        var now = clock.GetUtcNow().UtcDateTime;
        var account = await db.Accounts.SingleAsync(a => a.Id == card.AccountId, ct);
        var reference = $"CARD{card.Last4}";
        var spentToday = -await db.Transactions.Where(t => t.AccountId == account.Id && t.Reference == reference && t.PostedAt >= now.Date).SumAsync(t => t.Amount, ct);

        var swipe = new CardSwipe(tap.Merchant, tap.Mcc, tap.Amount, tap.Currency ?? "ZAR", tap.CountryCode ?? "ZA", tap.At ?? now);
        var decision =
            card.IsFrozen ? CardDecision.Decline("Card is frozen")
            : account.Balance + account.OverdraftLimit < tap.Amount ? CardDecision.Decline("Insufficient funds")
            : program.BeforeTransaction(swipe, new CardContext(spentToday, card.DailyLimit, tap.TravelMode));

        if (!decision.Approved) return Results.Ok(new { approved = false, reason = decision.Reason, saved = 0m, balance = account.Balance });

        account.Balance -= tap.Amount;
        db.Transactions.Add(new Transaction { AccountId = account.Id, PostedAt = now, Amount = -tap.Amount, Description = tap.Merchant, Category = CategoryFor(tap.Mcc), Reference = reference });

        var saved = program.AfterTransaction(swipe);
        var savings = saved > 0 ? await db.Accounts.FirstOrDefaultAsync(a => a.ClientId == me.Id && a.Kind == AccountKind.Savings, ct) : null;
        if (savings is not null)
        {
            account.Balance -= saved;
            savings.Balance += saved;
            db.Transactions.Add(new Transaction { AccountId = account.Id, PostedAt = now, Amount = -saved, Description = "Round-up to savings", Category = "Transfer", Reference = "ROUNDUP" });
            db.Transactions.Add(new Transaction { AccountId = savings.Id, PostedAt = now, Amount = saved, Description = $"Round-up, {tap.Merchant}", Category = "Transfer", Reference = "ROUNDUP" });
        }
        await db.SaveChangesAsync(ct);
        await events.PublishAsync("card-transactions", new CardSpent(Guid.NewGuid().ToString("N"), me.Id, card.Id, tap.Merchant, tap.Amount), ct);
        return Results.Ok(new { approved = true, reason = decision.Reason, saved = savings is null ? 0m : saved, balance = account.Balance });
    }

    private static string CategoryFor(string mcc) => mcc switch
    {
        "5411" => "Groceries",
        "5812" or "5814" => "Eating out",
        "5541" or "4121" => "Transport",
        "4511" or "7011" => "Travel",
        "7995" => "Gambling",
        _ => "Shopping",
    };

    private static async Task<IResult> RewardsAsync(BankDb db, CurrentClient me, CancellationToken ct) => Results.Ok(new
    {
        points = await db.Rewards.Where(r => r.ClientId == me.Id).SumAsync(r => r.Points, ct),
        recent = await db.Rewards.Where(r => r.ClientId == me.Id).OrderByDescending(r => r.Id).Take(5).Select(r => new { r.Points, r.Reason, r.EarnedAt }).ToListAsync(ct),
    });

    private static async Task<IResult> StatementAsync(StatementQuery statement, int accountId, string month, BankDb db, CurrentClient me, CancellationToken ct)
    {
        if (!DateTime.TryParseExact(month, "yyyy-MM", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out var from))
            return Results.Problem("The month must look like 2026-03.", statusCode: 400);
        if (!await db.Accounts.AnyAsync(a => a.Id == accountId && a.ClientId == me.Id, ct)) return Results.NotFound();
        return Results.Ok(await statement.RunAsync(db, accountId, from, from.AddMonths(1), ct));
    }
}

/// <summary>The statement query the player shipped, ready to run against the live database.</summary>
public sealed record StatementQuery(Func<BankDb, int, DateTime, DateTime, CancellationToken, Task<IReadOnlyList<Dictionary<string, object?>>>> RunAsync);
