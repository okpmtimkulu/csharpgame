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
            if (string.IsNullOrWhiteSpace(key))
                return Results.Problem("Send an Idempotency-Key header with every payment.", statusCode: 400);

            var earlier = await db.Payments.FirstOrDefaultAsync(p => p.ClientId == me.Id && p.IdempotencyKey == key, ct);
            if (earlier is not null) return Results.Ok(new { earlier.Id, earlier.Status });

            var rail = request.Rail ?? "eft";
            if (request.Amount <= 0 || decimal.Round(request.Amount, 2) != request.Amount || rail is not ("eft" or "instant"))
                return Results.Problem("Check the amount and the payment type.", statusCode: 400);

            var account = await db.Accounts.FirstOrDefaultAsync(a => a.Id == request.FromAccountId && a.ClientId == me.Id, ct);
            var payee = await db.Beneficiaries.FirstOrDefaultAsync(b => b.Id == request.BeneficiaryId && b.ClientId == me.Id, ct);
            if (account is null || payee is null) return Results.NotFound();

            if (account.Balance + account.OverdraftLimit < request.Amount)
                return Results.Problem("There is not enough money in that account.", statusCode: 422);

            var reference = request.Reference ?? "Payment";
            var response = await http.CreateClient("payments-hub").PostAsJsonAsync("v1/instructions", new
            {
                rail,
                amount = request.Amount,
                creditorName = payee.Name,
                creditorAccount = payee.AccountNumber,
                branchCode = payee.BranchCode,
                reference,
            }, ct);
            if (!response.IsSuccessStatusCode)
                return Results.Problem("We could not send the payment. No money has left your account.", statusCode: 502);

            var hub = await response.Content.ReadFromJsonAsync<HubReply>(ct);
            var now = clock.GetUtcNow().UtcDateTime;
            var payment = new Payment
            {
                Id = Guid.NewGuid(), ClientId = me.Id, FromAccountId = account.Id, BeneficiaryId = payee.Id, Amount = request.Amount,
                Reference = reference, Rail = rail, Status = PaymentStatus.Submitted, IdempotencyKey = key,
                HubInstructionId = hub?.InstructionId, CreatedBy = me.UserId, CreatedAt = now,
            };
            account.Balance -= request.Amount;
            db.Payments.Add(payment);
            db.Transactions.Add(new Transaction { AccountId = account.Id, PostedAt = now, Amount = -request.Amount, Description = $"Payment to {payee.Name}", Category = "Payment", Reference = reference });
            await db.SaveChangesAsync(ct);

            return Results.Created($"/payments/{payment.Id}", new { payment.Id, payment.Status });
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
