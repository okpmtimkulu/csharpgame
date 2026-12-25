using System.Net;
using System.Text.Json.Serialization;
using Kestrel.Bank;

public record ProfileDto(string FullName, string Email, string Mobile, string Segment, BankerDto Banker);
public record BankerDto(string Name, string Email, string Phone);

public record CrmContact(
    [property: JsonPropertyName("fullname")] string FullName,
    [property: JsonPropertyName("emailaddress1")] string Email,
    [property: JsonPropertyName("mobilephone")] string Mobile,
    [property: JsonPropertyName("kpb_segment")] string Segment,
    [property: JsonPropertyName("owninguser")] CrmUser Owner);

public record CrmUser(
    [property: JsonPropertyName("fullname")] string FullName,
    [property: JsonPropertyName("internalemailaddress")] string Email,
    [property: JsonPropertyName("address1_telephone1")] string Phone);

public class ProfileModule : IBankModule
{
    private const string Columns =
        "$select=fullname,emailaddress1,mobilephone,kpb_segment" +
        "&$expand=owninguser($select=fullname,internalemailaddress,address1_telephone1)";

    public void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/profile", async (CurrentClient me, IHttpClientFactory http, CancellationToken ct) =>
        {
            var response = await http.CreateClient("crm").GetAsync($"api/data/v9.2/contacts({me.CrmContactId})?{Columns}", ct);

            if (response.StatusCode == HttpStatusCode.NotFound) return Results.NotFound();
            if (!response.IsSuccessStatusCode)
                return Results.Problem("Your profile is not available right now. Please try again shortly.", statusCode: 502);

            var contact = await response.Content.ReadFromJsonAsync<CrmContact>(ct);
            if (contact is null) return Results.NotFound();

            return Results.Ok(new ProfileDto(contact.FullName, contact.Email, contact.Mobile, contact.Segment,
                new BankerDto(contact.Owner.FullName, contact.Owner.Email, contact.Owner.Phone)));
        }).RequireAuthorization();
    }
}
