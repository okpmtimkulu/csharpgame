namespace GoLive.Api.Endpoints;

/// <summary>
/// The studio compiles and runs whatever it is sent. That is its job, so it must only listen to the person at the
/// keyboard. This refuses requests that a website in another tab, or another machine, could send.
/// </summary>
public sealed class LocalOnly(RequestDelegate next, IConfiguration configuration, IHostEnvironment environment)
{
    private readonly HashSet<string> _hosts = new(StringComparer.OrdinalIgnoreCase) { "localhost", "127.0.0.1", "[::1]" };
    private readonly HashSet<string> _origins = new(StringComparer.OrdinalIgnoreCase)
    {
        // Addresses that were set up on purpose, for example by a dev container.
    };

    public Task InvokeAsync(HttpContext http)
    {
        if (_origins.Count == 0)
            lock (_origins)
            {
                foreach (var origin in configuration.GetSection("GoLive:TrustedOrigins").Get<string[]>() ?? []) _origins.Add(origin.TrimEnd('/'));
                if (configuration["CODESPACE_NAME"] is { Length: > 0 } space && configuration["GITHUB_CODESPACES_PORT_FORWARDING_DOMAIN"] is { Length: > 0 } domain)
                    _origins.Add($"https://{space}-{http.Request.Host.Port ?? http.Connection.LocalPort}.{domain}");
                if (environment.IsDevelopment()) _origins.Add("http://localhost:4200");
                foreach (var origin in _origins) _hosts.Add(new Uri(origin).Host);
                _origins.Add("");
            }

        // A foreign host name that resolves to this machine is a DNS rebinding attack.
        if (!_hosts.Contains(http.Request.Host.Host)) return RefuseAsync(http, "This studio only answers on localhost.");

        var from = http.Request.Headers.Origin.ToString();
        if (from.Length > 0 && !from.Equals($"{http.Request.Scheme}://{http.Request.Host}", StringComparison.OrdinalIgnoreCase) && !_origins.Contains(from))
            return RefuseAsync(http, "Another website may not use this studio.");

        return next(http);
    }

    private static Task RefuseAsync(HttpContext http, string reason)
    {
        http.Response.StatusCode = StatusCodes.Status403Forbidden;
        return http.Response.WriteAsJsonAsync(new { title = "Refused", detail = reason });
    }
}
