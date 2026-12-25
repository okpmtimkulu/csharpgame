using System.Text.Json.Serialization;
using Kestrel.Bank;

public record ProfileDto(string FullName, string Email, string Mobile, string Segment, BankerDto Banker);
public record BankerDto(string Name, string Email, string Phone);

// How the CRM spells things. Add the columns you need.
public record CrmContact(
    [property: JsonPropertyName("fullname")] string FullName);

public class ProfileModule : IBankModule
{
    public void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/profile", async (CurrentClient me, IHttpClientFactory http, CancellationToken ct) =>
        {
            var crm = http.CreateClient("crm");
            var response = await crm.GetAsync($"api/data/v9.2/contacts({me.CrmContactId})?$select=fullname", ct);
            var contact = await response.Content.ReadFromJsonAsync<CrmContact>(ct);

            return Results.Ok(new { fullName = contact!.FullName });
        }).RequireAuthorization();
    }
}
