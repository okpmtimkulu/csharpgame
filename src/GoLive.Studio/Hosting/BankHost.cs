using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json.Serialization;
using GoLive.InternalSystems;
using GoLive.Studio.Compilation;
using Kestrel.Bank;
using Kestrel.Bank.Runtime;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;

namespace GoLive.Studio.Hosting;

/// <summary>A compiled module loaded into its own unloadable context.</summary>
public sealed class LoadedModule
{
    public string Name { get; }
    public Assembly Assembly { get; }

    public LoadedModule(CompiledModule module)
    {
        Name = module.Name;
        var context = new AssemblyLoadContext($"module:{module.Name}", isCollectible: true);
        Assembly = context.LoadFromStream(new MemoryStream(module.Assembly), new MemoryStream(module.Symbols));
    }

    public IReadOnlyList<IBankModule> CreateModules() =>
        [.. Assembly.GetTypes().Where(t => typeof(IBankModule).IsAssignableFrom(t) && t is { IsClass: true, IsAbstract: false })
            .Select(t => (IBankModule)Activator.CreateInstance(t)!)];
}

public sealed record BankHostOptions
{
    public required Action<DbContextOptionsBuilder> ConfigureDatabase { get; init; }
    public required Systems Systems { get; init; }
    public required TimeProvider Clock { get; init; }
    public required Telemetry Telemetry { get; init; }
    /// <summary>True for the bank clients use. Turns on background work and redelivery.</summary>
    public bool Live { get; init; }
    public StatementQuery? Statement { get; init; }
    /// <summary>Extra delay per SQL statement, to make races and N+1 queries show themselves.</summary>
    public Func<TimeSpan> SqlLatency { get; init; } = () => TimeSpan.Zero;
    public string Version { get; init; } = "1.0.0";
}

public sealed record RouteInfo(string Method, string Pattern, string Module, bool RequiresSignIn);

/// <summary>
/// The bank, running. An ASP.NET Core application built from whichever modules have shipped. Every deployment builds
/// a new one beside the old one and then switches traffic over, the way a rolling deployment does.
/// </summary>
public sealed class BankHost : IAsyncDisposable
{
    /// <summary>The player's scratch module. Its routes live under /lab, so they cannot clash with a ticket.</summary>
    public const string LabName = "lab";

    private static readonly TimeSpan RequestBudget = TimeSpan.FromSeconds(10);
    private readonly WebApplication _app;
    private readonly TestServer _server;

    /// <summary>
    /// SQLite blocks a thread while it waits for a lock. When every thread waits, the request that holds the lock cannot
    /// get one to finish its work, and tests fail that should pass. Waiting threads are cheap, so allow plenty.
    /// </summary>
    static BankHost()
    {
        ThreadPool.GetMinThreads(out var workers, out var io);
        ThreadPool.SetMinThreads(Math.Max(workers, 128), io);
    }

    private BankHost(WebApplication app, IReadOnlyList<RouteInfo> routes, string version)
    {
        _app = app;
        _server = app.GetTestServer();
        Routes = routes;
        Version = version;
    }

    public IServiceProvider Services => _app.Services;
    public IReadOnlyList<RouteInfo> Routes { get; }
    public string Version { get; }
    public FunctionsHost Functions => _app.Services.GetRequiredService<FunctionsHost>();

    public HttpMessageHandler CreateHandler() => _server.CreateHandler();

    public HttpClient CreateClient(Persona? persona = null)
    {
        var client = _server.CreateClient();
        client.BaseAddress = new Uri("http://bank.local/");
        if (persona is not null) client.DefaultRequestHeaders.Authorization = new("Bearer", TokenIssuer.IssueFor(persona));
        return client;
    }

    public static async Task<BankHost> StartAsync(IReadOnlyList<LoadedModule> modules, BankHostOptions options, CancellationToken ct = default)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ApplicationName = "GoLive.Studio", EnvironmentName = Environments.Production });
        builder.WebHost.UseTestServer();
        var services = builder.Services;

        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(new TelemetryLoggerProvider(options.Telemetry, options.Clock));

        services.AddSingleton(options);
        services.AddSingleton(options.Telemetry);
        services.AddSingleton(options.Clock);
        services.AddSingleton<AmlQueue>();
        services.AddSingleton<PaymentWatcher>();
        services.AddSingleton(new SqlRecorder(options.Telemetry, options.SqlLatency));
        services.AddSingleton<FunctionsHost>();
        services.AddSingleton<IEventPublisher, ServiceBusPublisher>();
        services.AddSingleton<IMemoryCache>(new MemoryCache(new MemoryCacheOptions { Clock = new CacheClock(options.Clock) }));
        services.AddDbContext<BankDb>((provider, db) =>
        {
            options.ConfigureDatabase(db);
            db.AddInterceptors(provider.GetRequiredService<SqlRecorder>(), provider.GetRequiredService<PaymentWatcher>(), new SqlServerManners());
        });
        if (options.Live) services.AddHostedService<AmlScreeningWorker>();

        foreach (var system in Systems.Names)
            services.AddHttpClient(system, client =>
            {
                client.BaseAddress = SystemsHost.AddressOf(system);
                client.Timeout = RequestBudget;
            }).ConfigurePrimaryHttpMessageHandler(() => new HttpRecorder(system, SystemsHost.CreateHandler(options.Systems)));

        services.AddProblemDetails();
        services.Configure<RouteHandlerOptions>(o => o.ThrowOnBadRequest = true);
        services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        services.AddAuthorization();
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(jwt =>
        {
            jwt.MapInboundClaims = false;
            jwt.TokenValidationParameters = new TokenValidationParameters
            {
                ValidIssuer = TokenIssuer.Issuer,
                ValidAudience = TokenIssuer.Audience,
                IssuerSigningKey = TokenIssuer.Key,
                ValidateLifetime = options.Live,
                NameClaimType = "name",
            };
        });

        var parts = modules.Select(m => (Loaded: m, Modules: m.CreateModules())).ToList();
        foreach (var module in parts.SelectMany(p => p.Modules)) module.ConfigureServices(services);

        var app = builder.Build();
        try
        {
            app.Use(TraceAsync);
            app.UseRouting();
            app.UseAuthentication();
            app.UseAuthorization();

            var routes = new List<RouteInfo>();
            foreach (var (loaded, instances) in parts)
            {
                var slice = new ModuleRoutes(app);
                IEndpointRouteBuilder target = loaded.Name == LabName ? slice.MapGroup("/lab") : slice;
                foreach (var module in instances) module.Map(target);
                Publish(slice, loaded.Name);
                app.Services.GetRequiredService<FunctionsHost>().Register(loaded.Assembly);
            }

            var platform = new ModuleRoutes(app);
            await using (var scope = app.Services.CreateAsyncScope())
                PlatformModule.Map(platform, options, scope.ServiceProvider.GetService<ICardProgram>() is not null, app.Services.GetRequiredService<FunctionsHost>().Functions.Count > 0);
            Publish(platform, "platform");

            void Publish(ModuleRoutes slice, string name)
            {
                routes.AddRange(slice.DataSources.SelectMany(s => s.Endpoints).OfType<RouteEndpoint>().SelectMany(e => Describe(e, name)));
                foreach (var source in slice.DataSources) ((IEndpointRouteBuilder)app).DataSources.Add(source);
            }

            await app.StartAsync(ct);
            return new BankHost(app, routes, options.Version);
        }
        catch
        {
            await app.DisposeAsync();
            throw;
        }
    }

    /// <summary>Collects one module's endpoints separately, so each route can be traced back to the module that owns it.</summary>
    private sealed class ModuleRoutes(IEndpointRouteBuilder app) : IEndpointRouteBuilder
    {
        public IServiceProvider ServiceProvider => app.ServiceProvider;
        public ICollection<EndpointDataSource> DataSources { get; } = [];
        public IApplicationBuilder CreateApplicationBuilder() => app.CreateApplicationBuilder();
    }

    private static IEnumerable<RouteInfo> Describe(RouteEndpoint endpoint, string module) =>
        (endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["ANY"]).Select(method =>
            new RouteInfo(method, "/" + endpoint.RoutePattern.RawText?.TrimStart('/'), module,
                endpoint.Metadata.GetMetadata<Microsoft.AspNetCore.Authorization.IAuthorizeData>() is not null));

    /// <summary>The outermost middleware: starts the trace, enforces the time budget and explains failures.</summary>
    private static async Task TraceAsync(HttpContext http, RequestDelegate next)
    {
        var telemetry = http.RequestServices.GetRequiredService<Telemetry>();
        var clock = http.RequestServices.GetRequiredService<TimeProvider>();
        var trace = ActiveTrace.Current = new ActiveTrace();
        Guard.Allow(RequestBudget);
        http.Response.Headers["traceparent"] = $"00-{trace.TraceId}-{ActivitySpanId.CreateRandom().ToHexString()}-01";
        try
        {
            await next(http);
        }
        catch (BadHttpRequestException e)
        {
            trace.Error = e.Message;
            await WriteProblemAsync(http, e.StatusCode, "Bad request", e.InnerException is null ? e.Message : $"{e.Message} {e.InnerException.Message}");
        }
        catch (OperationCanceledException) when (http.RequestAborted.IsCancellationRequested)
        {
            trace.Error = "The caller gave up.";
            if (!http.Response.HasStarted) http.Response.StatusCode = StatusCodes.Status499ClientClosedRequest;
        }
        catch (Exception e)
        {
            trace.Error = Explain(e);
            http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Bank").LogError(e, "Unhandled exception in {Method} {Path}", http.Request.Method, http.Request.Path);
            await WriteProblemAsync(http, StatusCodes.Status500InternalServerError, "Unhandled exception", trace.Error);
        }
        finally
        {
            telemetry.Add(new RequestTrace(trace.TraceId, http.Request.Method, http.Request.Path + http.Request.QueryString.ToString(),
                (http.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText, http.Response.StatusCode, trace.Elapsed,
                clock.GetUtcNow().UtcDateTime, http.User.FindFirst("name")?.Value, trace.Spans, trace.Error, http.RequestServices.GetRequiredService<BankHostOptions>().Version));
        }
    }

    private static async Task WriteProblemAsync(HttpContext http, int status, string title, string detail)
    {
        if (http.Response.HasStarted) return;
        http.Response.Clear();
        await Results.Problem(detail, statusCode: status, title: title).ExecuteAsync(http);
    }

    /// <summary>Names the exception and the player's line that threw it.</summary>
    public static string Explain(Exception e)
    {
        var frame = new StackTrace(e, fNeedFileInfo: true).GetFrames().FirstOrDefault(f => f.GetFileName() == "Module.cs" && f.GetFileLineNumber() > 0);
        var text = $"{e.GetType().Name}: {e.Message}";
        if (e.InnerException is { } inner) text += $" ({inner.GetType().Name}: {inner.Message})";
        return frame is null ? text : $"{text} (line {frame.GetFileLineNumber()})";
    }

    public async ValueTask DisposeAsync() => await _app.DisposeAsync();

#pragma warning disable CS0618 // MemoryCacheOptions only accepts the older clock abstraction
    private sealed class CacheClock(TimeProvider clock) : Microsoft.Extensions.Internal.ISystemClock
    {
        public DateTimeOffset UtcNow => clock.GetUtcNow();
    }
#pragma warning restore CS0618
}
