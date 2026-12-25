using Kestrel.Bank;
using Microsoft.EntityFrameworkCore;

public record LoanRequest(decimal Amount, int TermMonths, decimal NetIncome);
public record CreditReport(int Score, decimal MonthlyObligations, int Defaults);
public record LoanQuote(string Decision, string? Reason, decimal Rate, decimal Instalment, decimal TotalRepayable);

public class LoansModule : IBankModule
{
    public void Map(IEndpointRouteBuilder app)
    {
        app.MapPost("/loans/quote", async (LoanRequest request, BankDb db, CurrentClient me, IHttpClientFactory http, CancellationToken ct) =>
        {
            // Validate, fetch the credit report, choose a rate, work out the instalment, decide.
            await Task.CompletedTask;
            return Results.StatusCode(501);
        }).RequireAuthorization();
    }
}
