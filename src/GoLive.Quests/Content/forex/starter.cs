using Kestrel.Bank;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

public record QuoteRequest(string? Currency, decimal RandAmount);
public record TreasuryRate(string Pair, decimal Mid, DateTime AsOf);

public class ForexModule : IBankModule
{
    private const decimal Margin = 1.005m;

    public void Map(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/fx/quotes").RequireAuthorization();

        group.MapPost("/", async (QuoteRequest request, CurrentClient me, IHttpClientFactory http, IMemoryCache cache, TimeProvider clock, CancellationToken ct) =>
        {
            // This asks Treasury every single time, and nothing remembers the quote.
            var rate = await http.CreateClient("treasury").GetFromJsonAsync<TreasuryRate>($"v1/rates/{request.Currency}ZAR", ct);
            return Results.Ok(new { rate = rate!.Mid });
        });

        // POST /{id:guid}/accept
    }
}
