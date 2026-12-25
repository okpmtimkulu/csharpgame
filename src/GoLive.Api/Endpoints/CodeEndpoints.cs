using GoLive.Studio.Compilation;
using GoLive.Studio.Hosting;

namespace GoLive.Api.Endpoints;

/// <summary>What the editor asks for while the player types.</summary>
public static class CodeEndpoints
{
    public sealed record CodeAt(string Code, int Position);

    public static void Map(IEndpointRouteBuilder app)
    {
        var code = app.MapGroup("/api/code");
        code.MapPost("/analyze", (GameEndpoints.CodeRequest request, CodeCompiler compiler, CancellationToken ct) => compiler.Analyze(request.Code, ct));
        code.MapPost("/complete", (CodeAt request, CodeCompiler compiler, CancellationToken ct) => compiler.Complete(request.Code, Math.Clamp(request.Position, 0, request.Code.Length), ct));
        code.MapPost("/hover", (CodeAt request, CodeCompiler compiler, CancellationToken ct) =>
            compiler.Hover(request.Code, Math.Clamp(request.Position, 0, request.Code.Length), ct) is { } info ? Results.Ok(info) : Results.NoContent());
        code.MapGet("/rules", () => QualityGate.Rules);
    }
}

/// <summary>The identity provider. In a real bank this is Microsoft Entra ID, and it asks for more than a name.</summary>
public static class IdentityEndpoints
{
    public sealed record SignIn(string UserId);

    public static void Map(IEndpointRouteBuilder app) => app.MapPost("/api/identity/token", (SignIn request) =>
        Persona.Find(request.UserId) is { } persona ? Results.Ok(new { token = TokenIssuer.IssueFor(persona), persona.UserId, persona.Name }) : Results.NotFound());
}
