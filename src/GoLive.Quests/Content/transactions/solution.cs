using Kestrel.Bank;
using Microsoft.EntityFrameworkCore;

public record TransactionDto(long Id, DateTime PostedAt, string Description, string Category, decimal Amount);

public class TransactionsModule : IBankModule
{
    public void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/accounts/{id:int}/transactions", async (
            int id, BankDb db, CurrentClient me, CancellationToken ct, int page = 1, int pageSize = 20, string? search = null) =>
        {
            var isMine = await db.Accounts.AnyAsync(a => a.Id == id && a.ClientId == me.Id, ct);
            if (!isMine) return Results.NotFound();

            page = Math.Max(page, 1);
            pageSize = Math.Clamp(pageSize, 1, 100);

            var query = db.Transactions.Where(t => t.AccountId == id);
            if (!string.IsNullOrWhiteSpace(search))
                query = query.Where(t => t.Description.Contains(search));

            var total = await query.CountAsync(ct);
            var items = await query
                .OrderByDescending(t => t.PostedAt)
                .ThenByDescending(t => t.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(t => new TransactionDto(t.Id, t.PostedAt, t.Description, t.Category, t.Amount))
                .ToListAsync(ct);

            return Results.Ok(new { items, page, pageSize, total });
        }).RequireAuthorization();
    }
}
