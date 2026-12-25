using Kestrel.Bank;
using Microsoft.EntityFrameworkCore;

public record AccountDto(int Id, string Name, string Number, AccountKind Kind, string Currency, decimal Balance, decimal Available);

public class AccountsModule : IBankModule
{
    public void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/accounts", async (BankDb db, CurrentClient me, CancellationToken ct) =>
        {
            var accounts = await db.Accounts
                .Where(a => a.ClientId == me.Id)
                .OrderBy(a => a.Id)
                .Select(a => new AccountDto(a.Id, a.Name, a.Number, a.Kind, a.Currency, a.Balance, a.Balance + a.OverdraftLimit))
                .ToListAsync(ct);

            return Results.Ok(accounts);
        }).RequireAuthorization();
    }
}
