using Kestrel.Bank;
using Microsoft.EntityFrameworkCore;

public record CallbackRequest(string? IdNumber, string? Phone, string? Topic);

public class CallbackModule : IBankModule
{
    public void Map(IEndpointRouteBuilder app)
    {
        app.MapPost("/support/callback", async (CallbackRequest request, BankDb db, CurrentClient me, IHttpClientFactory http, ILogger<CallbackModule> log, CancellationToken ct) =>
        {
            var matches = await db.Clients.AnyAsync(c => c.Id == me.Id && c.IdNumber == request.IdNumber, ct);
            if (!matches)
            {
                log.LogWarning("Identity check failed on a callback request from client {ClientId}", me.Id);
                return Results.Problem("Those details do not match.", statusCode: 403);
            }

            var reference = $"CB-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";
            var response = await http.CreateClient("crm").PatchAsJsonAsync($"api/data/v9.2/incidents({Guid.NewGuid()})", new Dictionary<string, object?>
            {
                ["title"] = $"Call back: {request.Topic} ({reference})",
                ["description"] = $"Phone {request.Phone}",
                ["customerid_contact@odata.bind"] = $"/contacts({me.CrmContactId})",
            }, ct);

            if (!response.IsSuccessStatusCode)
            {
                log.LogError("The CRM refused callback {Reference} for client {ClientId} with {StatusCode}", reference, me.Id, (int)response.StatusCode);
                return Results.Problem("We could not book your call. Please try again.", statusCode: 503);
            }

            log.LogInformation("Callback {Reference} booked for client {ClientId} about {Topic}", reference, me.Id, request.Topic);
            return Results.Accepted(value: new { reference });
        }).RequireAuthorization();
    }
}
