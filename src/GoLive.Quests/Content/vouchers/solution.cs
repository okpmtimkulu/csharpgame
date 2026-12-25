using System.Security.Cryptography;
using Kestrel.Bank;
using Microsoft.EntityFrameworkCore;

public record VoucherRequest(int AccountId, decimal Amount);

public class VouchersModule : IBankModule
{
    public void Map(IEndpointRouteBuilder app)
    {
        app.MapPost("/vouchers", async (VoucherRequest request, BankDb db, CurrentClient me, TimeProvider clock, CancellationToken ct) =>
        {
            if (request.Amount <= 0) return Results.Problem("The amount must be more than zero.", statusCode: 400);

            var isMine = await db.Accounts.AnyAsync(a => a.Id == request.AccountId && a.ClientId == me.Id, ct);
            if (!isMine) return Results.NotFound();

            await using var tx = await db.Database.BeginTransactionAsync(ct);

            // The check and the debit are one statement, so nothing can happen between them.
            var debited = await db.Accounts
                .Where(a => a.Id == request.AccountId && a.Balance + a.OverdraftLimit >= request.Amount)
                .ExecuteUpdateAsync(set => set.SetProperty(a => a.Balance, a => a.Balance - request.Amount), ct);
            if (debited == 0)
                return Results.Problem("There is not enough money in that account.", statusCode: 422);

            var now = clock.GetUtcNow().UtcDateTime;
            var code = RandomNumberGenerator.GetString("0123456789", 10);
            db.Transactions.Add(new Transaction { AccountId = request.AccountId, PostedAt = now, Amount = -request.Amount, Description = "Cash voucher", Category = "Cash", Reference = code });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            return Results.Created($"/vouchers/{code}", new { code, amount = request.Amount, expiresAt = now.AddHours(24) });
        }).RequireAuthorization();
    }
}
