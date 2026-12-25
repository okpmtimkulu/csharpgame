using System.Text.Json;
using GoLive.Api.Game;
using GoLive.InternalSystems;
using GoLive.Studio.Compilation;
using GoLive.Studio.Hosting;
using GoLive.Studio.Sql;
using Kestrel.Bank;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace GoLive.Api.Live;

/// <summary>
/// The bank that is in production right now. Holds the running host, and during a release also the new one, with a
/// weight that decides how much traffic it gets.
/// </summary>
public sealed class LiveBank : IAsyncDisposable
{
    private readonly GamePaths _paths;
    private readonly ILogger<LiveBank> _log;
    private readonly string? _sqlServer;
    // Replaced as a whole, never changed, because the traffic reads it all the time.
    private volatile IReadOnlyDictionary<string, LoadedModule> _modules = new Dictionary<string, LoadedModule>();
    private StatementQuery? _statement;
    private BankHost? _stable;
    private BankHost? _canary;
    private int _weight;

    public LiveBank(GamePaths paths, IConfiguration configuration, ILogger<LiveBank> log)
    {
        (_paths, _log) = (paths, log);
        _sqlServer = configuration.GetConnectionString("Bank") is { Length: > 0 } text ? text : null;
        Systems = new Systems(TimeProvider.System, simulateLatency: true);
        if (File.Exists(paths.Systems) && JsonSerializer.Deserialize<SystemsSnapshot>(File.ReadAllText(paths.Systems), JsonSerializerOptions.Web) is { } snapshot) Systems.Import(snapshot);
    }

    public Systems Systems { get; }
    public Telemetry Telemetry { get; } = new(capacity: 600);
    public DateTime StartedAt { get; private set; } = DateTime.UtcNow;
    public BankHost Host => _stable ?? throw new InvalidOperationException("The bank has not started yet.");
    public string Version => _stable?.Version ?? "0";
    public string? CanaryVersion => _canary?.Version;
    public int CanaryWeight => _weight;
    public string DatabaseName => _sqlServer is null ? "SQLite" : "SQL Server";
    public IReadOnlyDictionary<string, LoadedModule> Modules => _modules;
    public StatementQuery? Statement => _statement;

    public void ConfigureDatabase(DbContextOptionsBuilder options)
    {
        if (_sqlServer is null) options.UseSqlite($"Data Source={_paths.Database};Foreign Keys=True");
        else options.UseSqlServer(_sqlServer);
    }

    private BankDb OpenDatabase()
    {
        var options = new DbContextOptionsBuilder<BankDb>();
        ConfigureDatabase(options);
        return new BankDb(options.Options);
    }

    public async Task<T> QueryAsync<T>(Func<BankDb, Task<T>> query)
    {
        await using var db = OpenDatabase();
        return await query(db);
    }

    /// <summary>Creates the database, compiles what has shipped before, and opens the doors.</summary>
    public async Task StartAsync(IEnumerable<(string Name, string Code)> shipped, string? statement, CodeCompiler compiler, int build, CancellationToken ct)
    {
        await PrepareDatabaseAsync(ct);
        var modules = new Dictionary<string, LoadedModule>();
        foreach (var (name, outcome) in shipped.AsParallel().AsOrdered().WithCancellation(ct).Select(m => (m.Name, compiler.Compile(m.Code, m.Name, ct))).ToList())
        {
            if (outcome.Module is null) _log.LogWarning("The saved code for {Ticket} no longer compiles and was left out: {Issue}", name, outcome.Issues.FirstOrDefault(i => i.Severity == "error")?.Message);
            else modules[name] = new LoadedModule(outcome.Module);
        }
        _modules = modules;
        _statement = statement is null ? null : SqlLab.ToStatement(statement);
        _stable = await BuildAsync(_modules.Values, _statement, build.ToString(System.Globalization.CultureInfo.InvariantCulture), ct);
        StartedAt = DateTime.UtcNow;
    }

    private async Task PrepareDatabaseAsync(CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await using var db = OpenDatabase();
                await db.Database.EnsureCreatedAsync(ct);
                if (_sqlServer is null) await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL", ct);
                await SeedData.EnsureSeededAsync(db, DateTime.UtcNow, ct);
                return;
            }
            catch (Microsoft.Data.SqlClient.SqlException) when (attempt < 30)
            {
                if (attempt == 1) _log.LogInformation("Waiting for SQL Server to accept connections.");
                await Task.Delay(2000, ct);
            }
        }
    }

    public Task<BankHost> BuildAsync(IEnumerable<LoadedModule> modules, StatementQuery? statement, string version, CancellationToken ct) =>
        BankHost.StartAsync([.. modules], new BankHostOptions
        {
            ConfigureDatabase = ConfigureDatabase,
            Systems = Systems,
            Clock = TimeProvider.System,
            Telemetry = Telemetry,
            Live = true,
            Statement = statement,
            Version = version,
        }, ct);

    /// <summary>Starts sending a share of the traffic to a new version.</summary>
    public void StartCanary(BankHost next, int percent) => (_canary, _weight) = (next, percent);

    /// <summary>Makes the new version the only one, and retires the old one once its last requests have finished.</summary>
    public void Promote(BankHost next, IReadOnlyDictionary<string, LoadedModule> modules, StatementQuery? statement)
    {
        var old = _stable;
        _stable = next;
        (_canary, _weight) = (null, 0);
        _statement = statement;
        _modules = new Dictionary<string, LoadedModule>(modules);
        StartedAt = DateTime.UtcNow;
        if (old is not null) Retire(old);
    }

    /// <summary>Stops a release. Everybody goes back to the version that worked.</summary>
    public void Abandon(BankHost next)
    {
        (_canary, _weight) = (null, 0);
        Retire(next);
    }

    private void Retire(BankHost host) => _ = Task.Run(async () =>
    {
        await Task.Delay(TimeSpan.FromSeconds(12));
        try { await host.DisposeAsync(); }
        catch (Exception e) { _log.LogWarning(e, "Version {Version} did not shut down cleanly", host.Version); }
    });

    /// <summary>The version the next request goes to.</summary>
    public BankHost Pick() => _canary is { } canary && Random.Shared.Next(100) < _weight ? canary : Host;

    public HttpClient CreateClient(Persona? persona) => Pick().CreateClient(persona);

    /// <summary>Runs the player's table and index scripts against the live database.</summary>
    public async Task MigrateAsync(string script, CancellationToken ct)
    {
        await using var db = OpenDatabase();
        var parsed = SqlLab.Parse(script);
        for (var i = 0; i < parsed.Statements.Count; i++)
        {
            var (kind, name, table) = parsed.Statements[i] switch
            {
                Microsoft.SqlServer.TransactSql.ScriptDom.CreateTableStatement t => ("TABLE", t.SchemaObjectName.BaseIdentifier.Value, ""),
                Microsoft.SqlServer.TransactSql.ScriptDom.CreateIndexStatement x => ("INDEX", x.Name.Value, x.OnName.BaseIdentifier.Value),
                _ => throw new InvalidOperationException("Only CREATE TABLE and CREATE INDEX can be migrated."),
            };
            // A ticket can ship again, so replace what an earlier release created. The names were read by the parser.
            var drop = (kind, _sqlServer) switch
            {
                ("INDEX", null) => $"DROP INDEX IF EXISTS \"{name}\"",
                ("INDEX", _) => $"DROP INDEX IF EXISTS [{name}] ON dbo.[{table}]",
                (_, null) => $"DROP TABLE IF EXISTS \"{name}\"",
                _ => $"DROP TABLE IF EXISTS dbo.[{name}]",
            };
            var statement = parsed.Statements[i];
            var create = _sqlServer is null ? parsed.Translate(i) : script.Substring(statement.StartOffset, statement.FragmentLength);
#pragma warning disable EF1002 // This is the point of the ticket: the player writes the SQL
            await db.Database.ExecuteSqlRawAsync(Escape(drop), ct);
            await db.Database.ExecuteSqlRawAsync(Escape(create), ct);
#pragma warning restore EF1002
        }

        // ExecuteSqlRaw treats braces as placeholders.
        static string Escape(string sql) => sql.Replace("{", "{{").Replace("}", "}}");
    }

    public void SaveSystems()
    {
        var temporary = _paths.Systems + ".new";
        File.WriteAllText(temporary, JsonSerializer.Serialize(Systems.Export(), JsonSerializerOptions.Web));
        File.Move(temporary, _paths.Systems, overwrite: true);
    }

    /// <summary>Empties the bank and starts again with the original clients.</summary>
    public async Task ResetAsync(CancellationToken ct)
    {
        var next = await BuildAsync([], null, "1000", ct);
        Promote(next, new Dictionary<string, LoadedModule>(), null);
        await using (var db = OpenDatabase())
        {
            if (_sqlServer is null) SqliteConnection.ClearAllPools();
            await db.Database.EnsureDeletedAsync(ct);
        }
        await PrepareDatabaseAsync(ct);
        var fresh = new Systems(TimeProvider.System);
        Systems.Import(fresh.Export());
        foreach (var system in Systems.Names) Systems.SetFault(system, FaultMode.Healthy);
        SaveSystems();
    }

    public async ValueTask DisposeAsync()
    {
        if (_canary is not null) await _canary.DisposeAsync();
        if (_stable is not null) await _stable.DisposeAsync();
    }
}
