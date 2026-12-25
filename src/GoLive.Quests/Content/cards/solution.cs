using Kestrel.Bank;
using Microsoft.EntityFrameworkCore;

public record CardDto(int Id, string Nickname, string Last4, string Kind, bool IsFrozen, decimal DailyLimit);
public record CardUpdate(bool? IsFrozen, decimal? DailyLimit);

public class CardsModule : IBankModule
{
    private const decimal HighestLimit = 50_000m;

    public void Map(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/cards").RequireAuthorization();

        group.MapGet("/", async (BankDb db, CurrentClient me, CancellationToken ct) =>
            await db.Cards.Where(c => c.ClientId == me.Id).OrderBy(c => c.Id)
                .Select(c => new CardDto(c.Id, c.Nickname, c.Last4, c.Kind, c.IsFrozen, c.DailyLimit))
                .ToListAsync(ct));

        group.MapPatch("/{id:int}", async (int id, CardUpdate update, BankDb db, CurrentClient me, IHttpClientFactory http, CancellationToken ct) =>
        {
            if (update.DailyLimit is < 0 or > HighestLimit)
                return Results.Problem($"The daily limit must be between R0 and R{HighestLimit:0}.", statusCode: 400);

            var card = await db.Cards.FirstOrDefaultAsync(c => c.Id == id && c.ClientId == me.Id, ct);
            if (card is null) return Results.NotFound();

            var frozen = update.IsFrozen ?? card.IsFrozen;
            var limit = update.DailyLimit ?? card.DailyLimit;

            var response = await http.CreateClient("card-management").PutAsJsonAsync($"v1/cards/{id}",
                new { status = frozen ? "BLOCKED" : "ACTIVE", dailyLimit = limit }, ct);
            if (!response.IsSuccessStatusCode)
                return Results.Problem("We could not reach the card system. Your card has not changed. Call us if it is urgent.", statusCode: 502);

            card.IsFrozen = frozen;
            card.DailyLimit = limit;
            await db.SaveChangesAsync(ct);
            return Results.Ok(new CardDto(card.Id, card.Nickname, card.Last4, card.Kind, card.IsFrozen, card.DailyLimit));
        });
    }
}
