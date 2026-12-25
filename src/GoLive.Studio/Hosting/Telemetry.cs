using System.Collections.Concurrent;
using System.Data.Common;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;

namespace GoLive.Studio.Hosting;

/// <param name="Kind">sql, http, event or handler.</param>
public sealed record TraceSpan(string Kind, string Name, string Target, double StartMs, double DurationMs, bool Failed, string? Detail);

public sealed record RequestTrace(string TraceId, string Method, string Path, string? Route, int Status, double Ms, DateTime At, string? Caller, IReadOnlyList<TraceSpan> Spans, string? Error, string Version);

/// <param name="Properties">The named values of a structured log message.</param>
public sealed record LogEntry(DateTime At, string Level, string Category, string Message, string? Template, IReadOnlyDictionary<string, string?> Properties, string? Exception, string? TraceId);

public sealed record BusMessage(string Topic, string Json, DateTime At, IReadOnlyList<string> DeliveredTo, string? Error);

/// <summary>Collects everything the bank does. Tests assert on it, and the operations room displays it.</summary>
public sealed class Telemetry
{
    private readonly ConcurrentQueue<RequestTrace> _requests = new();
    private readonly ConcurrentQueue<LogEntry> _logs = new();
    private readonly ConcurrentQueue<string> _sql = new();
    private readonly ConcurrentQueue<BusMessage> _bus = new();
    private readonly int _capacity;

    public Telemetry(int capacity = 1000) => _capacity = capacity;

    public event Action<RequestTrace>? RequestCompleted;
    public event Action<LogEntry>? Logged;
    public event Action<BusMessage>? MessageHandled;

    public IReadOnlyList<RequestTrace> Requests => [.. _requests];
    public IReadOnlyList<LogEntry> Logs => [.. _logs];
    public IReadOnlyList<string> Sql => [.. _sql];
    public IReadOnlyList<BusMessage> Bus => [.. _bus];

    public void ClearSql() => _sql.Clear();

    internal void Add(RequestTrace trace) { Push(_requests, trace); RequestCompleted?.Invoke(trace); }
    internal void Add(LogEntry entry) { Push(_logs, entry); Logged?.Invoke(entry); }
    internal void Add(BusMessage message) { Push(_bus, message); MessageHandled?.Invoke(message); }
    internal void AddSql(string sql) => Push(_sql, sql);

    private void Push<T>(ConcurrentQueue<T> queue, T item)
    {
        queue.Enqueue(item);
        while (queue.Count > _capacity) queue.TryDequeue(out _);
    }
}

/// <summary>The trace being recorded for the current request.</summary>
internal sealed class ActiveTrace
{
    private static readonly AsyncLocal<ActiveTrace?> Local = new();
    private readonly ConcurrentQueue<TraceSpan> _spans = new();
    private readonly long _start = Stopwatch.GetTimestamp();

    public static ActiveTrace? Current { get => Local.Value; set => Local.Value = value; }

    public string TraceId { get; } = ActivityTraceId.CreateRandom().ToHexString();
    public string? Error { get; set; }
    public double Elapsed => Stopwatch.GetElapsedTime(_start).TotalMilliseconds;
    public IReadOnlyList<TraceSpan> Spans => [.. _spans.OrderBy(s => s.StartMs)];

    public void Add(string kind, string name, string target, double startMs, bool failed = false, string? detail = null) =>
        _spans.Enqueue(new TraceSpan(kind, name, target, startMs, Elapsed - startMs, failed, detail));
}

/// <summary>Records each SQL statement, and in tests adds the round-trip delay a real network would.</summary>
internal sealed class SqlRecorder(Telemetry telemetry, Func<TimeSpan> latency) : DbCommandInterceptor
{
    private static bool IsNoise(DbCommand command) => command.CommandText.StartsWith("PRAGMA", StringComparison.Ordinal);

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        await DelayAsync(cancellationToken);
        return result;
    }

    public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        await DelayAsync(cancellationToken);
        return result;
    }

    public override DbDataReader ReaderExecuted(DbCommand command, CommandExecutedEventData eventData, DbDataReader result) { Record(command, eventData); return result; }
    public override ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData, DbDataReader result, CancellationToken cancellationToken = default) { Record(command, eventData); return new(result); }
    public override int NonQueryExecuted(DbCommand command, CommandExecutedEventData eventData, int result) { Record(command, eventData); return result; }
    public override ValueTask<int> NonQueryExecutedAsync(DbCommand command, CommandExecutedEventData eventData, int result, CancellationToken cancellationToken = default) { Record(command, eventData); return new(result); }
    public override object? ScalarExecuted(DbCommand command, CommandExecutedEventData eventData, object? result) { Record(command, eventData); return result; }
    public override ValueTask<object?> ScalarExecutedAsync(DbCommand command, CommandExecutedEventData eventData, object? result, CancellationToken cancellationToken = default) { Record(command, eventData); return new(result); }

    private Task DelayAsync(CancellationToken ct)
    {
        var delay = latency();
        return delay > TimeSpan.Zero ? Task.Delay(delay, ct) : Task.CompletedTask;
    }

    private void Record(DbCommand command, CommandExecutedEventData data)
    {
        if (IsNoise(command)) return;
        telemetry.AddSql(command.CommandText);
        if (ActiveTrace.Current is { } trace)
        {
            var verb = command.CommandText.TrimStart().Split([' ', '\n', '\r'], 2)[0].ToUpperInvariant();
            trace.Add("sql", verb, "bank-db", Math.Max(0, trace.Elapsed - data.Duration.TotalMilliseconds), detail: command.CommandText);
        }
    }
}

/// <summary>Adds outgoing calls to the trace.</summary>
internal sealed class HttpRecorder(string system, HttpMessageHandler inner) : DelegatingHandler(inner)
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var trace = ActiveTrace.Current;
        var start = trace?.Elapsed ?? 0;
        try
        {
            var response = await base.SendAsync(request, ct);
            trace?.Add("http", $"{request.Method} {request.RequestUri?.AbsolutePath}", system, start, !response.IsSuccessStatusCode, $"{(int)response.StatusCode} {response.ReasonPhrase}");
            return response;
        }
        catch (Exception e)
        {
            trace?.Add("http", $"{request.Method} {request.RequestUri?.AbsolutePath}", system, start, true, e.Message);
            throw;
        }
    }
}

/// <summary>Captures logs with their structure intact.</summary>
internal sealed class TelemetryLoggerProvider(Telemetry telemetry, TimeProvider clock) : ILoggerProvider, ISupportExternalScope
{
    private IExternalScopeProvider _scopes = new LoggerExternalScopeProvider();

    public void SetScopeProvider(IExternalScopeProvider scopeProvider) => _scopes = scopeProvider;

    public ILogger CreateLogger(string categoryName) => new Logger(categoryName, telemetry, clock, () => _scopes);

    public void Dispose() { }

    private sealed class Logger(string category, Telemetry telemetry, TimeProvider clock, Func<IExternalScopeProvider> scopes) : ILogger
    {
        // Framework chatter would bury the player's own messages.
        private readonly bool _quiet = category.StartsWith("Microsoft.", StringComparison.Ordinal) || category.StartsWith("System.", StringComparison.Ordinal);

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => scopes().Push(state);

        public bool IsEnabled(LogLevel logLevel) => !_quiet && logLevel >= LogLevel.Information;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            var properties = new Dictionary<string, string?>();
            string? template = null;
            scopes().ForEachScope((scope, bag) =>
            {
                if (scope is IEnumerable<KeyValuePair<string, object?>> pairs)
                    foreach (var (key, value) in pairs)
                        if (key != "{OriginalFormat}") bag[key] = value?.ToString();
            }, properties);
            if (state is IEnumerable<KeyValuePair<string, object?>> values)
                foreach (var (key, value) in values)
                    if (key == "{OriginalFormat}") template = value?.ToString(); else properties[key] = value?.ToString();

            telemetry.Add(new LogEntry(clock.GetUtcNow().UtcDateTime, logLevel.ToString(), category[(category.LastIndexOf('.') + 1)..],
                formatter(state, exception), template, properties, exception is null ? null : $"{exception.GetType().Name}: {exception.Message}", ActiveTrace.Current?.TraceId));
        }
    }
}
