using Kestrel.Bank;
using Microsoft.EntityFrameworkCore;

public record ApprovalRequest(int FromAccountId, int BeneficiaryId, decimal Amount, string? Reference);

public class ApprovalsModule : IBankModule
{
    public void Map(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/approvals").RequireAuthorization();

        group.MapPost("/", async (ApprovalRequest request, BankDb db, CurrentClient me, TimeProvider clock, CancellationToken ct) =>
        {
            if (request.Amount <= 0) return Results.Problem("The amount must be more than zero.", statusCode: 400);

            var isMine = await db.Accounts.AnyAsync(a => a.Id == request.FromAccountId && a.ClientId == me.Id, ct)
                && await db.Beneficiaries.AnyAsync(b => b.Id == request.BeneficiaryId && b.ClientId == me.Id, ct);
            if (!isMine) return Results.NotFound();

            var payment = new Payment
            {
                Id = Guid.NewGuid(), ClientId = me.Id, FromAccountId = request.FromAccountId, BeneficiaryId = request.BeneficiaryId,
                Amount = request.Amount, Reference = request.Reference ?? "Payment", Status = PaymentStatus.PendingApproval,
                CreatedBy = me.UserId, CreatedAt = clock.GetUtcNow().UtcDateTime,
            };
            db.Payments.Add(payment);
            await db.SaveChangesAsync(ct);
            return Results.Accepted($"/approvals/{payment.Id}", new { payment.Id, payment.Status });
        });

        group.MapGet("/", async (BankDb db, CurrentClient me, CancellationToken ct) =>
            await db.Payments
                .Where(p => p.ClientId == me.Id && p.Status == PaymentStatus.PendingApproval)
                .OrderBy(p => p.CreatedAt)
                .Join(db.Beneficiaries, p => p.BeneficiaryId, b => b.Id, (p, b) => new
                {
                    p.Id, beneficiary = b.Name, p.Amount, p.Reference, p.CreatedBy, canApprove = p.CreatedBy != me.UserId,
                })
                .ToListAsync(ct));

        group.MapPost("/{id:guid}/approve", (Guid id, BankDb db, CurrentClient me, TimeProvider clock, CancellationToken ct) =>
            DecideAsync(id, PaymentStatus.Approved, db, me, clock, ct));

        group.MapPost("/{id:guid}/reject", (Guid id, BankDb db, CurrentClient me, TimeProvider clock, CancellationToken ct) =>
            DecideAsync(id, PaymentStatus.Rejected, db, me, clock, ct));
    }

    private static async Task<IResult> DecideAsync(Guid id, PaymentStatus decision, BankDb db, CurrentClient me, TimeProvider clock, CancellationToken ct)
    {
        var payment = await db.Payments.FirstOrDefaultAsync(p => p.Id == id && p.ClientId == me.Id, ct);
        if (payment is null) return Results.NotFound();
        if (payment.Status != PaymentStatus.PendingApproval) return Results.Problem($"This payment is already {payment.Status}.", statusCode: 409);
        if (payment.CreatedBy == me.UserId) return Results.Problem("Someone else has to approve a payment you captured.", statusCode: 403);

        if (decision == PaymentStatus.Approved)
        {
            var account = await db.Accounts.SingleAsync(a => a.Id == payment.FromAccountId, ct);
            if (account.Balance + account.OverdraftLimit < payment.Amount)
                return Results.Problem("There is not enough money in that account.", statusCode: 422);

            account.Balance -= payment.Amount;
            db.Transactions.Add(new Transaction
            {
                AccountId = account.Id, PostedAt = clock.GetUtcNow().UtcDateTime, Amount = -payment.Amount,
                Description = $"Approved payment: {payment.Reference}", Category = "Payment", Reference = payment.Reference,
            });
        }

        payment.Status = decision;
        payment.DecidedBy = me.UserId;
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { payment.Id, payment.Status });
    }
}
