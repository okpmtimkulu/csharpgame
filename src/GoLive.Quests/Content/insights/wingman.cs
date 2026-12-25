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
            var mine = await db.Accounts.Where(a => a.ClientId == me.Id).Select(a => a.Id).ToListAsync(ct);

            var transactions = await db.Transactions
                .Where(t => mine.Contains(t.AccountId) && t.PostedAt >= since && t.Amount < 0 && t.Category != "Transfer")
                .ToListAsync(ct);

            var spend = transactions
                .GroupBy(t => t.Category)
                .Select(g => new CategorySpend(g.Key, -g.Sum(t => t.Amount), g.Count()))
                .OrderByDescending(c => c.Spent)
                .ToList();

            return Results.Ok(new { days, totalSpent = spend.Sum(c => c.Spent), categories = spend });
        }).RequireAuthorization();
    }
}
