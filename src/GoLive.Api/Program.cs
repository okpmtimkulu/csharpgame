using System.Globalization;
using System.Text.Json.Serialization;
using GoLive.Api.Endpoints;
using GoLive.Api.Game;
using GoLive.Api.Live;
using GoLive.Quests;
using GoLive.Studio.Compilation;
using GoLive.Studio.Hosting;

// The same numbers and dates on every computer, whatever its language is.
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;

var builder = WebApplication.CreateBuilder(args);
var services = builder.Services;

var folder = Path.GetFullPath(builder.Configuration["GoLive:Data"] ?? "App_Data", builder.Environment.ContentRootPath);
Directory.CreateDirectory(folder);

services.AddSingleton(new GamePaths(folder));
services.AddSingleton(QuestCatalog.Load());
services.AddSingleton<CodeCompiler>();
services.AddSingleton<GameStore>();
services.AddSingleton<GameService>();
services.AddSingleton<LiveBank>();
services.AddSingleton<LiveMetrics>();
services.AddSingleton<Audience>();
services.AddSingleton<ChaosMonkey>();
services.AddSingleton<Release>();
services.AddSingleton<LoadTest>();
services.AddSingleton<Traffic>();
services.AddHostedService(p => p.GetRequiredService<Traffic>());
services.AddHostedService<Broadcaster>();
services.AddProblemDetails();
services.AddHealthChecks();
services.AddSignalR().AddJsonProtocol(o => o.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

var app = builder.Build();

app.UseExceptionHandler();
app.UseMiddleware<LocalOnly>();
app.UseDefaultFiles();
app.UseStaticFiles();

app.MapHealthChecks("/healthz");
app.MapHub<GameHub>("/hub");
GameEndpoints.Map(app);
CodeEndpoints.Map(app);
IdentityEndpoints.Map(app);
OfficeEndpoints.Map(app);
OpsEndpoints.Map(app);
BankProxy.Map(app);
app.Map("/api/{**path}", () => Results.NotFound());
app.MapFallbackToFile("index.html");

// Open the bank before the doors, so the first visitor finds a running system.
var bank = app.Services.GetRequiredService<LiveBank>();
var catalog = app.Services.GetRequiredService<QuestCatalog>();
var (shipped, statement, build) = app.Services.GetRequiredService<GameStore>().Read(game =>
{
    var code = catalog.Quests.Where(q => q.Kind == "csharp" && game.Quests.GetValueOrDefault(q.Id)?.Shipped is not null).Select(q => (q.Id, game.Quests[q.Id].Shipped!)).ToList();
    if (game is { LabDeployed: true, Lab: { } lab }) code.Add((BankHost.LabName, lab));
    return (code, game.Quests.GetValueOrDefault("sql-statement")?.Shipped, game.Builds);
});
await bank.StartAsync(shipped, statement, app.Services.GetRequiredService<CodeCompiler>(), build, CancellationToken.None);
app.Logger.LogInformation("The bank is open with {Count} modules on {Database}", shipped.Count.ToString(CultureInfo.InvariantCulture), bank.DatabaseName);

// Warm the compiler in the background, so the first keystroke does not have to wait for it.
_ = Task.Run(() => app.Services.GetRequiredService<CodeCompiler>().Analyze("public class Warm { }"));

app.Run();
