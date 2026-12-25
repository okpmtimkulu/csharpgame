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

            var prices = await Task.WhenAll(holdings.Select(h => PriceAsync(market, h.Symbol, ct)));
            var result = holdings.Zip(prices, Describe).ToList();

            var totalValue = result.Sum(h => h.Value ?? 0);
            var gain = result.Sum(h => h.Gain ?? 0);
            return Results.Ok(new { totalValue, totalCost = totalValue - gain, gain, holdings = result });
        }).RequireAuthorization();
    }

    private static HoldingDto Describe(Holding h, decimal? price)
    {
        var value = price * h.Units;
        return new HoldingDto(h.Symbol, h.Name, h.Units, price, value, value - h.Units * h.CostPrice, price is not null);
    }

    private static async Task<decimal?> PriceAsync(HttpClient market, string symbol, CancellationToken ct)
    {
        try
        {
            var response = await market.GetAsync($"v1/prices/{symbol}", ct);
            if (!response.IsSuccessStatusCode) return null;
            return (await response.Content.ReadFromJsonAsync<PriceReply>(ct))?.Price;
        }
        catch (HttpRequestException)
        {
            return null; // the feed is unreachable, so treat the price as missing
        }
    }
}
