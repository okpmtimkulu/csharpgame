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

        group.MapPost("/", async (BeneficiaryRequest request, BankDb db, CurrentClient me, CancellationToken ct) =>
        {
            var name = request.Name?.Trim() ?? "";
            var branch = request.BranchCode?.Trim() ?? "";
            var number = request.AccountNumber?.Trim() ?? "";

            var errors = new Dictionary<string, string[]>();
            if (name.Length == 0) errors["name"] = ["Enter a name."];
            if (!IsDigits(branch, 6, 6)) errors["branchCode"] = ["A branch code has 6 digits."];
            if (!IsDigits(number, 7, 11)) errors["accountNumber"] = ["An account number has 7 to 11 digits."];
            if (errors.Count > 0) return Results.ValidationProblem(errors);

            var exists = await db.Beneficiaries.AnyAsync(b => b.ClientId == me.Id && b.BranchCode == branch && b.AccountNumber == number, ct);
            if (exists) return Results.Problem("You already saved this account.", statusCode: 409);

            var beneficiary = new Beneficiary { ClientId = me.Id, Name = name, BankName = request.BankName ?? "", BranchCode = branch, AccountNumber = number };
            db.Beneficiaries.Add(beneficiary);
            await db.SaveChangesAsync(ct);

            return Results.Created($"/beneficiaries/{beneficiary.Id}",
                new BeneficiaryDto(beneficiary.Id, beneficiary.Name, beneficiary.BankName, beneficiary.BranchCode, beneficiary.AccountNumber));
        });

        group.MapDelete("/{id:int}", async (int id, BankDb db, CurrentClient me, CancellationToken ct) =>
        {
            var deleted = await db.Beneficiaries.Where(b => b.Id == id && b.ClientId == me.Id).ExecuteDeleteAsync(ct);
            return deleted == 1 ? Results.NoContent() : Results.NotFound();
        });
    }

    private static bool IsDigits(string text, int min, int max) =>
        text.Length >= min && text.Length <= max && text.All(char.IsAsciiDigit);
}
