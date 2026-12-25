using Kestrel.Bank;
using Microsoft.EntityFrameworkCore;

public record TransferRequest(int FromAccountId, int ToAccountId, decimal Amount, string? Reference);

public class TransfersModule : IBankModule
{
    public void Map(IEndpointRouteBuilder app)
    {
        app.MapPost("/transfers", async (TransferRequest request, BankDb db, CurrentClient me, TimeProvider clock, CancellationToken ct) =>
        {
            if (request.Amount == 0 || decimal.Round(request.Amount, 2) != request.Amount || request.FromAccountId == request.ToAccountId)
                return Results.Problem("Check the amount and the accounts.", statusCode: 400);

            var from = await db.Accounts.FirstOrDefaultAsync(a => a.Id == request.FromAccountId && a.ClientId == me.Id, ct);
            var to = await db.Accounts.FirstOrDefaultAsync(a => a.Id == request.ToAccountId && a.ClientId == me.Id, ct);
            if (from is null || to is null) return Results.NotFound();

            if (from.Balance + from.OverdraftLimit < request.Amount)
                return Results.Problem("There is not enough money in that account.", statusCode: 422);

            var now = clock.GetUtcNow().UtcDateTime;
            var reference = request.Reference ?? "Transfer";

            from.Balance -= request.Amount;
            to.Balance += request.Amount;
            db.Transactions.Add(new Transaction { AccountId = from.Id, PostedAt = now, Amount = -request.Amount, Description = $"Transfer to {to.Name}", Category = "Transfer", Reference = reference });
            db.Transactions.Add(new Transaction { AccountId = to.Id, PostedAt = now, Amount = request.Amount, Description = $"Transfer from {from.Name}", Category = "Transfer", Reference = reference });
            await db.SaveChangesAsync(ct);

            return Results.Ok(new { amount = request.Amount, fromBalance = from.Balance, toBalance = to.Balance });
        }).RequireAuthorization();
    }
}
