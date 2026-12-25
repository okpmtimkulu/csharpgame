using Kestrel.Bank;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

public record QuoteRequest(string? Currency, decimal RandAmount);
public record TreasuryRate(string Pair, decimal Mid, DateTime AsOf);
public record Quote(Guid Id, int ClientId, string Currency, decimal Rate, decimal RandAmount, decimal ForeignAmount, DateTimeOffset ExpiresAt, bool Used);

public class ForexModule : IBankModule
{
    private const decimal Margin = 1.005m;

    public void Map(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/fx/quotes").RequireAuthorization();

        group.MapPost("/", async (QuoteRequest request, CurrentClient me, IHttpClientFactory http, IMemoryCache cache, TimeProvider clock, CancellationToken ct) =>
        {
            var currency = request.Currency?.Trim().ToUpperInvariant() ?? "";
            if (request.RandAmount <= 0 || currency.Length != 3 || !currency.All(char.IsAsciiLetter))
                return Results.Problem("Choose a currency and an amount above zero.", statusCode: 400);

            if (!cache.TryGetValue($"rate:{currency}", out decimal mid))
            {
                var response = await http.CreateClient("treasury").GetAsync($"v1/rates/{currency}ZAR", ct);
                if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                    return Results.Problem($"We do not trade {currency}.", statusCode: 400);
                if (!response.IsSuccessStatusCode)
                    return Results.Problem("Rates are not available right now.", statusCode: 503);

                mid = (await response.Content.ReadFromJsonAsync<TreasuryRate>(ct))!.Mid;
                cache.Set($"rate:{currency}", mid, TimeSpan.FromSeconds(30));
            }

            var rate = decimal.Round(mid * Margin, 4);
            var quote = new Quote(Guid.NewGuid(), me.Id, currency, rate, request.RandAmount,
                decimal.Round(request.RandAmount / rate, 2), clock.GetUtcNow().AddSeconds(60), Used: false);
            Remember(cache, quote);

            return Results.Ok(new { quoteId = quote.Id, quote.Currency, quote.Rate, quote.ForeignAmount, quote.ExpiresAt });
        });

        group.MapPost("/{id:guid}/accept", async (Guid id, BankDb db, CurrentClient me, IMemoryCache cache, TimeProvider clock, CancellationToken ct) =>
        {
            if (!cache.TryGetValue($"quote:{id}", out Quote? quote) || quote is null || quote.ClientId != me.Id) return Results.NotFound();
            if (quote.Used) return Results.Problem("You already used this quote.", statusCode: 409);

            var now = clock.GetUtcNow();
            if (now > quote.ExpiresAt) return Results.Problem("This quote has expired. Ask for a new one.", statusCode: 410);

            var account = await db.Accounts.FirstAsync(a => a.ClientId == me.Id && a.Kind == AccountKind.PrivateBank, ct);
            if (account.Balance + account.OverdraftLimit < quote.RandAmount)
                return Results.Problem("There is not enough money in your account.", statusCode: 422);

            account.Balance -= quote.RandAmount;
            db.Transactions.Add(new Transaction
            {
                AccountId = account.Id, PostedAt = now.UtcDateTime, Amount = -quote.RandAmount,
                Description = $"Bought {quote.Currency} {quote.ForeignAmount:0.00}", Category = "Travel", Reference = "FOREX",
            });
            await db.SaveChangesAsync(ct);
            Remember(cache, quote with { Used = true });

            return Results.Ok(new { quote.Currency, quote.Rate, quote.ForeignAmount, balance = account.Balance });
        });
    }

    private static void Remember(IMemoryCache cache, Quote quote) => cache.Set($"quote:{quote.Id}", quote, TimeSpan.FromMinutes(10));
}
