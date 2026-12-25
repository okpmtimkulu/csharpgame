using GoLive.Api.Game;
using GoLive.Api.Live;

namespace GoLive.Api.Endpoints;

/// <summary>Passes requests from the phone and the API console on to the bank, like a gateway in front of a cluster.</summary>
public static class BankProxy
{
    private static readonly HashSet<string> NotForwarded = new(StringComparer.OrdinalIgnoreCase) { "Host", "Connection", "Transfer-Encoding", "Cookie", "Origin", "Referer", "Accept-Encoding" };

    public static void Map(IEndpointRouteBuilder app)
    {
        app.Map("/bank/{**path}", ForwardAsync);

        // The page from the responsive design ticket. It is the player's HTML, so it runs without scripts and in an origin of its own.
        app.MapGet("/site", (GameStore store, HttpContext http) =>
        {
            if (store.Read(g => g.Quests.GetValueOrDefault("responsive")?.Shipped) is not { } html) return Results.NotFound();
            http.Response.Headers.ContentSecurityPolicy = "sandbox; default-src 'none'; style-src 'unsafe-inline'; img-src 'self' data:";
            return Results.Text(html, "text/html");
        });
    }

    private static async Task ForwardAsync(HttpContext http, LiveBank bank, string? path)
    {
        using var request = new HttpRequestMessage(new HttpMethod(http.Request.Method), new Uri($"http://bank.local/{path}{http.Request.QueryString}"));
        if (http.Request.ContentLength > 0 || http.Request.Headers.TransferEncoding.Count > 0) request.Content = new StreamContent(http.Request.Body);
        foreach (var header in http.Request.Headers)
        {
            if (NotForwarded.Contains(header.Key)) continue;
            if (!request.Headers.TryAddWithoutValidation(header.Key, (IEnumerable<string>)header.Value!)) request.Content?.Headers.TryAddWithoutValidation(header.Key, (IEnumerable<string>)header.Value!);
        }

        using var bankClient = new HttpMessageInvoker(bank.Pick().CreateHandler());
        using var response = await bankClient.SendAsync(request, http.RequestAborted);

        http.Response.StatusCode = (int)response.StatusCode;
        foreach (var header in response.Headers.Concat(response.Content.Headers))
            if (!NotForwarded.Contains(header.Key)) http.Response.Headers[header.Key] = header.Value.ToArray();
        await response.Content.CopyToAsync(http.Response.Body, http.RequestAborted);
    }
}
