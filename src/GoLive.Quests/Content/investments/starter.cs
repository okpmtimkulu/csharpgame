using Kestrel.Bank;
using Microsoft.EntityFrameworkCore;

public record PriceReply(string Symbol, decimal Price);
public record HoldingDto(string Symbol, string Name, decimal Units, decimal? Price, decimal? Value, decimal? Gain, bool Available);

public class InvestmentsModule : IBankModule
{
    public void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/investments", async (BankDb db, CurrentClient me, IHttpClientFactory http, CancellationToken ct) =>
        {
            var holdings = await db.Holdings.Where(h => h.ClientId == me.Id).OrderBy(h => h.Id).ToListAsync(ct);
            var market = http.CreateClient("market-data");

            var result = new List<HoldingDto>();
            foreach (var h in holdings)
            {
                // One at a time, and one failure ruins everything.
                var reply = await market.GetFromJsonAsync<PriceReply>($"v1/prices/{h.Symbol}", ct);
                var value = h.Units * reply!.Price;
                result.Add(new HoldingDto(h.Symbol, h.Name, h.Units, reply.Price, value, value - h.Units * h.CostPrice, true));
            }

            var totalValue = result.Sum(h => h.Value ?? 0);
            var gain = result.Sum(h => h.Gain ?? 0);
            return Results.Ok(new { totalValue, totalCost = totalValue - gain, gain, holdings = result });
        }).RequireAuthorization();
    }
}
