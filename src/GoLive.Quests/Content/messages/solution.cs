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
    private const int Attempts = 3;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            var response = await base.SendAsync(request, ct);
            var transient = (int)response.StatusCode is 408 or 429 or >= 500;
            if (!transient || attempt == Attempts) return response;

            response.Dispose();
            await Task.Delay(TimeSpan.FromMilliseconds(100 * Math.Pow(2, attempt - 1)), ct);
        }
    }
}

public class MessagesModule : IBankModule
{
    public void ConfigureServices(IServiceCollection services)
    {
        services.AddTransient<RetryHandler>();
        services.AddHttpClient("crm").AddHttpMessageHandler<RetryHandler>();
    }

    public void Map(IEndpointRouteBuilder app)
    {
        app.MapPost("/messages", async (MessageRequest message, CurrentClient me, IHttpClientFactory http, HttpContext context, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(message.Subject)) return Results.Problem("Add a subject.", statusCode: 400);

            // We choose the id, so a retry repeats the same case instead of creating another.
            var id = Guid.NewGuid();
            var response = await http.CreateClient("crm").PatchAsJsonAsync($"api/data/v9.2/incidents({id})", new Dictionary<string, object?>
            {
                ["title"] = message.Subject,
                ["description"] = message.Body,
                ["customerid_contact@odata.bind"] = $"/contacts({me.CrmContactId})",
            }, ct);

            if (!response.IsSuccessStatusCode)
            {
                context.Response.Headers.RetryAfter = "30";
                return Results.Problem("We could not send your message. Please try again in a moment.", statusCode: 503);
            }
            return Results.Created($"/messages/{id}", new { id });
        }).RequireAuthorization();

        app.MapGet("/messages", async (CurrentClient me, IHttpClientFactory http, CancellationToken ct) =>
        {
            var response = await http.CreateClient("crm").GetAsync($"api/data/v9.2/incidents?$filter=_customerid_value eq {me.CrmContactId}", ct);
            if (!response.IsSuccessStatusCode) return Results.Problem("Messages are not available right now.", statusCode: 503);

            var cases = await response.Content.ReadFromJsonAsync<CrmList<CrmCase>>(ct);
            return Results.Ok(cases!.Value
                .OrderByDescending(c => c.CreatedOn)
                .Select(c => new MessageDto(c.Id, c.Title, c.Description, c.Reply, c.CreatedOn)));
        }).RequireAuthorization();
    }
}
