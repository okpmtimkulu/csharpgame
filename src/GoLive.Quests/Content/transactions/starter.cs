using Kestrel.Bank;
using Microsoft.EntityFrameworkCore;

public record TransactionDto(long Id, DateTime PostedAt, string Description, string Category, decimal Amount);

public class TransactionsModule : IBankModule
{
    public void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/accounts/{id:int}/transactions", async (int id, BankDb db, CurrentClient me, CancellationToken ct) =>
        {
            // This loads everything, for anyone. It needs an owner check, paging and search.
            var items = await db.Transactions
                .Where(t => t.AccountId == id)
                .Select(t => new TransactionDto(t.Id, t.PostedAt, t.Description, t.Category, t.Amount))
                .ToListAsync(ct);

            return Results.Ok(new { items });
        }).RequireAuthorization();
    }
}
