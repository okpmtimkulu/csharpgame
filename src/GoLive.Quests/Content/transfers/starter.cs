using Kestrel.Bank;
using Microsoft.EntityFrameworkCore;

public record TransferRequest(int FromAccountId, int ToAccountId, decimal Amount, string? Reference);

public class TransfersModule : IBankModule
{
    public void Map(IEndpointRouteBuilder app)
    {
        app.MapPost("/transfers", async (TransferRequest request, BankDb db, CurrentClient me, TimeProvider clock, CancellationToken ct) =>
        {
            // 1. Validate the request.

            // 2. Load both accounts and make sure they belong to the caller.

            // 3. Check there is enough money.

            // 4. Move it, record it, save once.
            await Task.CompletedTask;
            return Results.StatusCode(501);
        }).RequireAuthorization();
    }
}
