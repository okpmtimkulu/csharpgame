using Kestrel.Bank;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

public record PaymentRequest(int FromAccountId, int BeneficiaryId, decimal Amount, string? Reference, string? Rail);
public record HubReply(string InstructionId, string Status);

public class PaymentsModule : IBankModule
{
    public void Map(IEndpointRouteBuilder app)
    {
        app.MapPost("/payments", async (
            PaymentRequest request, [FromHeader(Name = "Idempotency-Key")] string? key,
            BankDb db, CurrentClient me, IHttpClientFactory http, TimeProvider clock, CancellationToken ct) =>
        {
            // No key, no payment.

            // Seen this key before? Return the original answer.

            // Validate, load the account and the beneficiary, check the funds.

            // Tell the payments hub. Only then debit the account and save.
            await Task.CompletedTask;
            return Results.StatusCode(501);
        }).RequireAuthorization();

        app.MapGet("/payments", async (BankDb db, CurrentClient me, CancellationToken ct) =>
            await db.Payments
                .Where(p => p.ClientId == me.Id)
                .OrderByDescending(p => p.CreatedAt)
                .Take(50)
                .Join(db.Beneficiaries, p => p.BeneficiaryId, b => b.Id, (p, b) => new { p.Id, beneficiary = b.Name, p.Amount, p.Reference, p.Rail, p.Status, p.CreatedAt })
                .ToListAsync(ct)).RequireAuthorization();
    }
}
