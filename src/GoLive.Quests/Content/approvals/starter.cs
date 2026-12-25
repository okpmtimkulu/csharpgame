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
            // Store the payment as PendingApproval. Remember who captured it.
            await Task.CompletedTask;
            return Results.StatusCode(501);
        });

        group.MapGet("/", async (BankDb db, CurrentClient me, CancellationToken ct) =>
        {
            // List what is waiting.
            await Task.CompletedTask;
            return Results.StatusCode(501);
        });

        // POST /{id:guid}/approve and POST /{id:guid}/reject
    }
}
