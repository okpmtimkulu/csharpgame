using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace GoLive.InternalSystems;

/// <summary>
/// Serves every internal system over HTTP from one in-process server. Each request carries the id of the
/// <see cref="Systems"/> environment it belongs to, so the live bank and hundreds of tests can share the server.
/// </summary>
public static class SystemsHost
{
    private const string EnvironmentHeader = "X-Golive-Environment";
    private static readonly ConcurrentDictionary<string, Systems> Environments = new();
    private static readonly Lazy<TestServer> Server = new(Start);

    private static readonly Dictionary<string, int> TypicalLatencyMs = new()
    {
        ["crm"] = 45, ["kyc"] = 90, ["payments-hub"] = 35, ["card-management"] = 30, ["treasury"] = 25, ["credit-bureau"] = 80, ["aml"] = 15,
    };

    /// <summary>The address the bank uses for a system, for example <c>https://crm.internal/</c>.</summary>
    public static Uri AddressOf(string system) => new($"https://{system}.internal/");

    /// <summary>A message handler that routes <c>https://{system}.internal/...</c> to the given environment.</summary>
    public static HttpMessageHandler CreateHandler(Systems systems)
    {
        Environments[systems.Id] = systems;
        return new EnvironmentHandler(systems.Id, Server.Value.CreateHandler());
    }

    public static void Forget(Systems systems) => Environments.TryRemove(systems.Id, out _);

    internal static Systems Current(HttpContext http) => (Systems)http.Items[EnvironmentHeader]!;

    private static TestServer Start()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseTestServer();
        var app = builder.Build();

        app.Use(HandleAsync);
        app.UseRouting();
        CrmSystem.Map(app.MapGroup("/crm"));
        KycSystem.Map(app.MapGroup("/kyc"));
        AmlSystem.Map(app.MapGroup("/aml"));
        PaymentsHub.Map(app.MapGroup("/payments-hub"));
        CardSystem.Map(app.MapGroup("/card-management"));
        TreasurySystem.Map(app.MapGroup("/treasury"));
        MarketDataSystem.Map(app.MapGroup("/market-data"));
        CreditBureau.Map(app.MapGroup("/credit-bureau"));

        app.Start();
        return app.GetTestServer();
    }

    private static async Task HandleAsync(HttpContext http, RequestDelegate next)
    {
        var system = http.Request.Path.Value!.Split('/', 3)[1];
        if (!Environments.TryGetValue(http.Request.Headers[EnvironmentHeader].ToString(), out var systems))
        {
            http.Response.StatusCode = StatusCodes.Status421MisdirectedRequest;
            return;
        }
        http.Items[EnvironmentHeader] = systems;

        string? body = null;
        if (http.Request.ContentLength > 0 || http.Request.Headers.TransferEncoding.Count > 0)
        {
            http.Request.EnableBuffering();
            using var reader = new StreamReader(http.Request.Body, Encoding.UTF8, leaveOpen: true);
            body = await reader.ReadToEndAsync(http.RequestAborted);
            http.Request.Body.Position = 0;
        }

        var watch = Stopwatch.StartNew();
        try
        {
            if (systems.SimulateLatency) await Task.Delay(TypicalLatencyMs.GetValueOrDefault(system, 0), http.RequestAborted);
            if (systems.FaultFor(system) == FaultMode.Slow) await Task.Delay(1500, http.RequestAborted);

            var fault = systems.NextFault(system);
            if (fault is { AfterCommit: false })
            {
                await FailAsync(http, fault.Status);
            }
            else if (fault is not null)
            {
                // Do the work, then throw the answer away.
                var original = http.Response.Body;
                http.Response.Body = Stream.Null;
                await next(http);
                http.Response.Body = original;
                http.Response.Headers.Clear();
                await FailAsync(http, fault.Status);
            }
            else
            {
                await next(http);
            }
        }
        catch (OperationCanceledException) when (http.RequestAborted.IsCancellationRequested)
        {
            http.Response.StatusCode = StatusCodes.Status499ClientClosedRequest;
        }
        finally
        {
            var path = http.Request.Path.Value![(system.Length + 1)..] + http.Request.QueryString;
            systems.Record(new SystemCall(system, http.Request.Method, path, http.Response.StatusCode, watch.Elapsed.TotalMilliseconds, systems.Now, body));
        }
    }

    private static Task FailAsync(HttpContext http, int status)
    {
        http.Response.StatusCode = status;
        return http.Response.WriteAsJsonAsync(new { error = status == 429 ? "too many requests" : "service unavailable" });
    }

    private sealed class EnvironmentHandler(string id, HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var uri = request.RequestUri ?? throw new InvalidOperationException("The request has no address.");
            var system = uri.Host.EndsWith(".internal", StringComparison.Ordinal) ? uri.Host[..^".internal".Length] : null;
            if (system is null || !Systems.Names.Contains(system))
                throw new HttpRequestException($"No such host is known: {uri.Host}. Internal systems live at https://<name>.internal/.");

            request.Headers.Remove(EnvironmentHeader);
            request.Headers.Add(EnvironmentHeader, id);
            request.RequestUri = new Uri($"http://localhost/{system}{uri.PathAndQuery}");
            return SendAndRestoreAsync(request, uri, ct);
        }

        private async Task<HttpResponseMessage> SendAndRestoreAsync(HttpRequestMessage request, Uri original, CancellationToken ct)
        {
            try { return await base.SendAsync(request, ct); }
            finally { request.RequestUri = original; } // retries must see the address they asked for
        }
    }
}
