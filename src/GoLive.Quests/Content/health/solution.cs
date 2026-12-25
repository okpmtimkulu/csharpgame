using Kestrel.Bank;

public class HealthModule : IBankModule
{
    public void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/health", () => Results.Ok(new { status = "Healthy", service = "kestrel-bank" }));
    }
}
