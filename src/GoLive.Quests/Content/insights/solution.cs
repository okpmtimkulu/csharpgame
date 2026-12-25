using Kestrel.Bank;
using Microsoft.EntityFrameworkCore;

public record CategorySpend(string Category, decimal Spent, int Count);

public class InsightsModule : IBankModule
{
    public void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/insights", async (BankDb db, CurrentClient me, TimeProvider clock, CancellationToken ct, int days = 30) =>
        {
            var since = clock.GetUtcNow().UtcDateTime.AddDays(-days);

            var categories = await db.Transactions
                .Where(t => t.PostedAt >= since && t.Amount < 0 && t.Category != "Transfer")
                .Where(t => db.Accounts.Any(a => a.Id == t.AccountId && a.ClientId == me.Id))
                .GroupBy(t => t.Category)
                .Select(g => new { Category = g.Key, Spent = -g.Sum(t => t.Amount), Count = g.Count() })
                .OrderByDescending(c => c.Spent)
                .ToListAsync(ct);

            var spend = categories.Select(c => new CategorySpend(c.Category, c.Spent, c.Count)).ToList();
            return Results.Ok(new { days, totalSpent = spend.Sum(c => c.Spent), categories = spend });
        }).RequireAuthorization();
    }
}
