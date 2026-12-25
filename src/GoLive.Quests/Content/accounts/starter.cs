using Kestrel.Bank;
using Microsoft.EntityFrameworkCore;

public record AccountDto(int Id, string Name, string Number, AccountKind Kind, string Currency, decimal Balance, decimal Available);

public class AccountsModule : IBankModule
{
    public void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/accounts", () =>
        {
            // Replace this with the signed-in client's accounts.
            return Results.Ok(Array.Empty<AccountDto>());
        });
    }
}
