using Kestrel.Bank;
using Microsoft.EntityFrameworkCore;

public record CardDto(int Id, string Nickname, string Last4, string Kind, bool IsFrozen, decimal DailyLimit);
public record CardUpdate(bool? IsFrozen, decimal? DailyLimit);

public class CardsModule : IBankModule
{
    public void Map(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/cards").RequireAuthorization();

        group.MapGet("/", async (BankDb db, CurrentClient me, CancellationToken ct) =>
            await db.Cards.Where(c => c.ClientId == me.Id).OrderBy(c => c.Id)
                .Select(c => new CardDto(c.Id, c.Nickname, c.Last4, c.Kind, c.IsFrozen, c.DailyLimit))
                .ToListAsync(ct));

        group.MapPatch("/{id:int}", async (int id, CardUpdate update, BankDb db, CurrentClient me, IHttpClientFactory http, CancellationToken ct) =>
        {
            // Tell card management first. Only then update our own record.
            await Task.CompletedTask;
            return Results.StatusCode(501);
        });
    }
}
