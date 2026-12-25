using Kestrel.Bank;
using Microsoft.EntityFrameworkCore;

public record LoanRequest(decimal Amount, int TermMonths, decimal NetIncome);
public record CreditReport(int Score, decimal MonthlyObligations, int Defaults);
public record LoanQuote(string Decision, string? Reason, decimal Rate, decimal Instalment, decimal TotalRepayable);

public class LoansModule : IBankModule
{
    private const decimal ShareOfIncome = 0.45m;

    public void Map(IEndpointRouteBuilder app)
    {
        app.MapPost("/loans/quote", async (LoanRequest request, BankDb db, CurrentClient me, IHttpClientFactory http, CancellationToken ct) =>
        {
            if (request.Amount is < 5_000 or > 500_000 || request.TermMonths is < 6 or > 72 || request.NetIncome <= 0)
                return Results.Problem("Choose R5 000 to R500 000 over 6 to 72 months, and enter your income.", statusCode: 400);

            var idNumber = await db.Clients.Where(c => c.Id == me.Id).Select(c => c.IdNumber).SingleAsync(ct);
            var response = await http.CreateClient("credit-bureau").PostAsJsonAsync("v1/reports", new { idNumber }, ct);
            if (!response.IsSuccessStatusCode || await response.Content.ReadFromJsonAsync<CreditReport>(ct) is not { } report)
                return Results.Problem("We cannot assess loans right now. Please try again shortly.", statusCode: 503);

            if (report.Score < 600 || report.Defaults > 0)
                return Results.Ok(new LoanQuote("Declined", "credit record", 0, 0, 0));

            var rate = report.Score switch { >= 700 => 10.5m, >= 650 => 13m, _ => 17m };
            var instalment = Instalment(request.Amount, rate, request.TermMonths);
            var affordable = instalment + report.MonthlyObligations <= request.NetIncome * ShareOfIncome;

            return Results.Ok(new LoanQuote(
                affordable ? "Approved" : "Declined", affordable ? null : "affordability",
                rate, instalment, instalment * request.TermMonths));
        }).RequireAuthorization();
    }

    private static decimal Instalment(decimal amount, decimal yearlyRate, int months)
    {
        var monthly = yearlyRate / 100 / 12;
        var growth = 1m;
        for (var i = 0; i < months; i++) growth *= 1 + monthly;
        return decimal.Round(amount * monthly / (1 - 1 / growth), 2);
    }
}
