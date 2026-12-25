using Kestrel.Bank;
using Microsoft.EntityFrameworkCore;

public record Application(string? FullName, string? IdNumber, string? Email);
public record KycResult(string VerificationId, string Identity, string Sanctions, bool Pep, string Risk);

public class OnboardingModule : IBankModule
{
    public void Map(IEndpointRouteBuilder app)
    {
        app.MapPost("/onboarding", async (Application application, BankDb db, IHttpClientFactory http, TimeProvider clock, CancellationToken ct) =>
        {
            // Validate.

            // Screen with KYC.

            // Decide: Declined, Referred or Approved.
            await Task.CompletedTask;
            return Results.StatusCode(501);
        });
    }
}
