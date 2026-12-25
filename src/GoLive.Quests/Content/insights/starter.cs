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
            var totals = new Dictionary<string, CategorySpend>();

            var accounts = await db.Accounts.Where(a => a.ClientId == me.Id).ToListAsync(ct);
            foreach (var account in accounts)
            {
                var categories = await db.Transactions
                    .Where(t => t.AccountId == account.Id)
                    .Select(t => t.Category).Distinct().ToListAsync(ct);

                foreach (var category in categories.Where(c => c != "Transfer"))
                {
                    var transactions = await db.Transactions
                        .Where(t => t.AccountId == account.Id && t.Category == category && t.PostedAt >= since && t.Amount < 0)
                        .ToListAsync(ct);
                    if (transactions.Count == 0) continue;

                    var soFar = totals.GetValueOrDefault(category, new CategorySpend(category, 0, 0));
                    totals[category] = new CategorySpend(category, soFar.Spent - transactions.Sum(t => t.Amount), soFar.Count + transactions.Count);
                }
            }

            var ordered = totals.Values.OrderByDescending(c => c.Spent).ToList();
            return Results.Ok(new { days, totalSpent = ordered.Sum(c => c.Spent), categories = ordered });
        }).RequireAuthorization();
    }
}
