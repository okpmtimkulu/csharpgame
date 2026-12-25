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
            var name = application.FullName?.Trim() ?? "";
            var errors = new Dictionary<string, string[]>();
            if (name.Length == 0) errors["fullName"] = ["Enter your full name."];
            if (!SouthAfricanId.IsValid(application.IdNumber)) errors["idNumber"] = ["That is not a valid ID number."];
            if (errors.Count > 0) return Results.ValidationProblem(errors);

            var idNumber = application.IdNumber!;
            if (await db.Clients.AnyAsync(c => c.IdNumber == idNumber, ct))
                return Results.Problem("You are already a client. Sign in instead.", statusCode: 409);

            var screening = await http.CreateClient("kyc").PostAsJsonAsync("v1/verifications", new { fullName = name, idNumber }, ct);
            if (!screening.IsSuccessStatusCode || await screening.Content.ReadFromJsonAsync<KycResult>(ct) is not { } kyc)
                return Results.Problem("We cannot open accounts right now. Please try again shortly.", statusCode: 503);

            if (kyc.Sanctions == "Hit" || kyc.Identity == "Mismatch")
                return Results.Ok(new { status = "Declined", message = "We cannot open an account for you." });

            var crm = http.CreateClient("crm");
            var contactId = Guid.NewGuid();
            var created = await crm.PatchAsJsonAsync($"api/data/v9.2/contacts({contactId})",
                new { fullname = name, emailaddress1 = application.Email, governmentid = idNumber }, ct);
            if (!created.IsSuccessStatusCode)
                return Results.Problem("We cannot open accounts right now. Please try again shortly.", statusCode: 503);

            if (kyc.Pep || kyc.Risk == "High")
            {
                await crm.PatchAsJsonAsync($"api/data/v9.2/incidents({Guid.NewGuid()})", new Dictionary<string, object>
                {
                    ["title"] = $"Enhanced due diligence: {name}",
                    ["description"] = $"KYC verification {kyc.VerificationId}, risk {kyc.Risk}.",
                    ["customerid_contact@odata.bind"] = $"/contacts({contactId})",
                }, ct);
                return Results.Accepted(value: new { status = "Referred", message = "A private banker will call you within one working day." });
            }

            var client = new Client { CrmContactId = contactId, FullName = name, Email = application.Email ?? "", IdNumber = idNumber, CreatedAt = clock.GetUtcNow().UtcDateTime };
            db.Clients.Add(client);
            await db.SaveChangesAsync(ct);

            var account = new Account { ClientId = client.Id, Number = $"1004{client.Id:D7}", Name = "Private Bank Account", Kind = AccountKind.PrivateBank };
            db.Accounts.Add(account);
            await db.SaveChangesAsync(ct);

            return Results.Created("/accounts", new { status = "Approved", accountNumber = account.Number });
        });
    }
}
