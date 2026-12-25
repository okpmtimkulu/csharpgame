using System.Security.Cryptography;
using Kestrel.Bank;
using Microsoft.EntityFrameworkCore;

public record VoucherRequest(int AccountId, decimal Amount);

public class VouchersModule : IBankModule
{
    private static readonly SemaphoreSlim OneAtATime = new(1, 1);

    public void Map(IEndpointRouteBuilder app)
    {
        app.MapPost("/vouchers", async (VoucherRequest request, BankDb db, CurrentClient me, TimeProvider clock, CancellationToken ct) =>
        {
            if (request.Amount <= 0) return Results.Problem("The amount must be more than zero.", statusCode: 400);

            await OneAtATime.WaitAsync(ct);
            try
            {
                var account = await db.Accounts.FirstOrDefaultAsync(a => a.Id == request.AccountId && a.ClientId == me.Id, ct);
                if (account is null) return Results.NotFound();

                if (account.Balance + account.OverdraftLimit < request.Amount)
                    return Results.Problem("There is not enough money in that account.", statusCode: 422);
                account.Balance -= request.Amount;

                var now = clock.GetUtcNow().UtcDateTime;
                var code = RandomNumberGenerator.GetString("0123456789", 10);
                db.Transactions.Add(new Transaction { AccountId = account.Id, PostedAt = now, Amount = -request.Amount, Description = "Cash voucher", Category = "Cash", Reference = code });
                await db.SaveChangesAsync(ct);

                return Results.Created($"/vouchers/{code}", new { code, amount = request.Amount, expiresAt = now.AddHours(24) });
            }
            finally { OneAtATime.Release(); }
        }).RequireAuthorization();
    }
}
