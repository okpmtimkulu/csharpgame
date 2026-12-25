using Kestrel.Bank;
using Microsoft.EntityFrameworkCore;

public record BeneficiaryRequest(string? Name, string? BankName, string? BranchCode, string? AccountNumber);
public record BeneficiaryDto(int Id, string Name, string BankName, string BranchCode, string AccountNumber);

public class BeneficiariesModule : IBankModule
{
    public void Map(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/beneficiaries").RequireAuthorization();

        group.MapGet("/", async (BankDb db, CurrentClient me, CancellationToken ct) =>
            await db.Beneficiaries
                .Where(b => b.ClientId == me.Id)
                .OrderBy(b => b.Name)
                .Select(b => new BeneficiaryDto(b.Id, b.Name, b.BankName, b.BranchCode, b.AccountNumber))
                .ToListAsync(ct));

        // POST / creates one, after checking every field.

        // DELETE /{id:int} removes one.
    }
}
