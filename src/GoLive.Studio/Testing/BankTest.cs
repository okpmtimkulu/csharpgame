using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Text.Json;
using GoLive.InternalSystems;
using GoLive.Studio.Hosting;
using Kestrel.Bank;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GoLive.Studio.Testing;

/// <summary>
/// A whole private bank for one test: its own host, database, internal systems and clock.
/// </summary>
public sealed class BankTest : IAsyncDisposable
{
    /// <summary>Wednesday 18 March 2026, 09:30 in Johannesburg.</summary>
    public static readonly DateTimeOffset Start = new(2026, 3, 18, 7, 30, 0, TimeSpan.Zero);

    private static readonly SemaphoreSlim TemplateGate = new(1, 1);
    private static string? _template;

    private readonly ConcurrentQueue<Exchange> _exchanges = new();
    private readonly Dictionary<string, HttpClient> _clients = [];
    private readonly string _database;
    private readonly BankHost _host;
    private long _sqlLatencyTicks;

    private BankTest(BankHost host, string database, Systems systems, ManualClock clock, Telemetry telemetry, IReadOnlyList<LoadedModule> modules)
    {
        (_host, _database, Systems, Clock, Telemetry, Modules) = (host, database, systems, clock, telemetry, modules);
    }

    /// <summary>The compiled code under test.</summary>
    public IReadOnlyList<LoadedModule> Modules { get; }
    public Systems Systems { get; }
    public ManualClock Clock { get; }
    public Telemetry Telemetry { get; }
    public IServiceProvider Services => _host.Services;
    public FunctionsHost Functions => _host.Functions;
    public IReadOnlyList<RouteInfo> Routes => _host.Routes;
    public IReadOnlyList<Exchange> Exchanges => [.. _exchanges];

    /// <summary>Adds a pause to every SQL statement, like a database across a network.</summary>
    public TimeSpan SqlLatency
    {
        get => new(Interlocked.Read(ref _sqlLatencyTicks));
        set => Interlocked.Exchange(ref _sqlLatencyTicks, value.Ticks);
    }

    public static async Task<BankTest> StartAsync(IReadOnlyList<LoadedModule> modules, StatementQuery? statement = null)
    {
        var database = Path.Combine(Path.GetTempPath(), "golive-tests", $"{Guid.NewGuid():N}.db");
        File.Copy(await TemplateAsync(), database);

        var clock = new ManualClock(Start);
        var systems = new Systems(clock);
        var telemetry = new Telemetry();
        BankTest? self = null;
        var host = await BankHost.StartAsync(modules, new BankHostOptions
        {
            ConfigureDatabase = db => db.UseSqlite(ConnectionTo(database)),
            Systems = systems,
            Clock = clock,
            Telemetry = telemetry,
            Statement = statement,
            SqlLatency = () => self?.SqlLatency ?? TimeSpan.Zero,
        });
        return self = new BankTest(host, database, systems, clock, telemetry, modules);
    }

    private static string ConnectionTo(string path) => new SqliteConnectionStringBuilder { DataSource = path, Pooling = false, ForeignKeys = true, DefaultTimeout = 10 }.ToString();

    /// <summary>Seeds one database, then every test starts from a copy of it.</summary>
    private static async Task<string> TemplateAsync()
    {
        if (_template is not null) return _template;
        await TemplateGate.WaitAsync();
        try
        {
            if (_template is not null) return _template;
            var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "golive-tests"));
            foreach (var stale in folder.GetFiles("*.db*").Where(f => f.LastWriteTimeUtc < DateTime.UtcNow.AddHours(-1))) stale.Delete();

            var path = Path.Combine(folder.FullName, $"template-{Guid.NewGuid():N}.db");
            await using (var db = new BankDb(new DbContextOptionsBuilder<BankDb>().UseSqlite(ConnectionTo(path)).Options))
            {
                await db.Database.EnsureCreatedAsync();
                await SeedData.EnsureSeededAsync(db, Start.UtcDateTime);
            }
            return _template = path;
        }
        finally { TemplateGate.Release(); }
    }

    // ---- talking to the bank ----

    public Task<Reply> Get(string path, Persona? As = null, bool anonymous = false) => Send(HttpMethod.Get, path, null, As, null, anonymous);
    public Task<Reply> Post(string path, object? body, Persona? As = null, string? idempotencyKey = null, bool anonymous = false) => Send(HttpMethod.Post, path, body, As, idempotencyKey, anonymous);
    public Task<Reply> Patch(string path, object body, Persona? As = null) => Send(HttpMethod.Patch, path, body, As, null, false);
    public Task<Reply> Delete(string path, Persona? As = null) => Send(HttpMethod.Delete, path, null, As, null, false);

    private async Task<Reply> Send(HttpMethod method, string path, object? body, Persona? persona, string? key, bool anonymous)
    {
        var who = anonymous ? null : persona ?? Persona.Naledi;
        HttpClient client;
        lock (_clients)
        {
            var id = who?.UserId ?? "";
            if (!_clients.TryGetValue(id, out client!)) _clients[id] = client = _host.CreateClient(who);
        }

        using var request = new HttpRequestMessage(method, path);
        string? sent = null;
        if (body is not null)
        {
            sent = body as string ?? JsonSerializer.Serialize(body, JsonSerializerOptions.Web);
            request.Content = new StringContent(sent, System.Text.Encoding.UTF8, "application/json");
        }
        if (key is not null) request.Headers.Add("Idempotency-Key", key);

        using var response = await client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        var exchange = new Exchange(who?.Name ?? "an anonymous caller", method.Method, path, sent, (int)response.StatusCode, text);
        _exchanges.Enqueue(exchange);
        return new Reply(exchange, response);
    }

    /// <summary>Looks straight into the database.</summary>
    public async Task<T> Db<T>(Func<BankDb, Task<T>> query)
    {
        await using var db = new BankDb(new DbContextOptionsBuilder<BankDb>().UseSqlite(ConnectionTo(_database)).Options);
        return await query(db);
    }

    public Task<decimal> BalanceOf(int accountId) => Db(db => db.Accounts.Where(a => a.Id == accountId).Select(a => a.Balance).SingleAsync());

    public T Resolve<T>(string whatIsMissing) where T : notnull =>
        Services.CreateScope().ServiceProvider.GetService<T>() ?? throw new CheckFailedException(whatIsMissing);

    // ---- checks ----

    public void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new CheckFailedException($"{what} should be {Show(expected)}, but it is {Show(actual)}.");
    }

    public void True(bool condition, string message)
    {
        if (!condition) throw new CheckFailedException(message);
    }

    private static string Show<T>(T value) => value switch
    {
        null => "nothing",
        string s => $"\"{s}\"",
        decimal d => d.ToString("0.00##", System.Globalization.CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "",
    };

    public async ValueTask DisposeAsync()
    {
        foreach (var client in _clients.Values) client.Dispose();
        await _host.DisposeAsync();
        SystemsHost.Forget(Systems);
        foreach (var suffix in new[] { "", "-wal", "-shm" })
            if (File.Exists(_database + suffix)) File.Delete(_database + suffix);
    }
}
