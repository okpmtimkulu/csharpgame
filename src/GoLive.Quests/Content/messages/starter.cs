using System.Text.Json.Serialization;
using Kestrel.Bank;

public record MessageRequest(string? Subject, string? Body);
public record MessageDto(Guid Id, string Subject, string Body, string? Reply, DateTime CreatedAt);

public record CrmCase(
    [property: JsonPropertyName("incidentid")] Guid Id,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("kpb_reply")] string? Reply,
    [property: JsonPropertyName("createdon")] DateTime CreatedOn);
public record CrmList<T>([property: JsonPropertyName("value")] List<T> Value);

/// Tries again when the CRM is briefly unavailable.
public class RetryHandler : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        return await base.SendAsync(request, ct);
    }
}

public class MessagesModule : IBankModule
{
    public void ConfigureServices(IServiceCollection services)
    {
        // Put RetryHandler in front of the "crm" client.
    }

    public void Map(IEndpointRouteBuilder app)
    {
        app.MapPost("/messages", async (MessageRequest message, CurrentClient me, IHttpClientFactory http, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(message.Subject)) return Results.Problem("Add a subject.", statusCode: 400);

            var response = await http.CreateClient("crm").PostAsJsonAsync("api/data/v9.2/incidents", new Dictionary<string, object?>
            {
                ["title"] = message.Subject,
                ["description"] = message.Body,
                ["customerid_contact@odata.bind"] = $"/contacts({me.CrmContactId})",
            }, ct);

            response.EnsureSuccessStatusCode();
            return Results.Created("/messages", new { id = Guid.Empty });
        }).RequireAuthorization();

        app.MapGet("/messages", async (CurrentClient me, IHttpClientFactory http, CancellationToken ct) =>
        {
            var cases = await http.CreateClient("crm").GetFromJsonAsync<CrmList<CrmCase>>(
                $"api/data/v9.2/incidents?$filter=_customerid_value eq {me.CrmContactId}", ct);
            return Results.Ok(cases!.Value.Select(c => new MessageDto(c.Id, c.Title, c.Description, c.Reply, c.CreatedOn)));
        }).RequireAuthorization();
    }
}
