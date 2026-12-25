using System.Collections.Concurrent;
using GoLive.InternalSystems;
using GoLive.Quests;
using GoLive.Studio.Hosting;

namespace GoLive.Api.Live;

public sealed record MetricPoint(DateTime At, int Requests, int Failures, double P95);

public sealed record ServiceHealth(string Id, string Kind, bool Shipped, int Requests, int Failures, double P95, string? Fault);

/// <summary>Turns the stream of requests into the numbers an operations team looks at.</summary>
public sealed class LiveMetrics
{
    private const int Window = 120;
    private readonly record struct Sample(DateTime At, string Service, bool Failed, double Ms, IReadOnlyList<string> Systems, string Version);

    private readonly ConcurrentQueue<Sample> _samples = new();
    private readonly LiveBank _bank;
    private readonly QuestCatalog _catalog;

    public LiveMetrics(LiveBank bank, QuestCatalog catalog)
    {
        (_bank, _catalog) = (bank, catalog);
        bank.Telemetry.RequestCompleted += Record;
    }

    /// <summary>The service that owns a route, going by the ticket it came from.</summary>
    public string ServiceFor(string method, string? route)
    {
        var module = _bank.Host.Routes.FirstOrDefault(r => r.Method == method && r.Pattern.TrimStart('/') == route?.TrimStart('/'))?.Module;
        return module is null ? "gateway" : _catalog.Find(module)?.Service ?? (module == BankHost.LabName ? "lab" : "platform-api");
    }

    public static bool IsFailure(int status) => status >= 500;

    private void Record(RequestTrace trace)
    {
        _samples.Enqueue(new Sample(DateTime.UtcNow, ServiceFor(trace.Method, trace.Route), IsFailure(trace.Status), trace.Ms,
            [.. trace.Spans.Where(s => s.Kind is "http").Select(s => s.Target).Distinct()], trace.Version));
        var limit = DateTime.UtcNow.AddSeconds(-Window);
        while (_samples.TryPeek(out var oldest) && oldest.At < limit) _samples.TryDequeue(out _);
    }

    public IReadOnlyList<MetricPoint> Series(int seconds = 60)
    {
        var now = DateTime.UtcNow;
        var end = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, now.Second, DateTimeKind.Utc);
        var bySecond = _samples.Where(s => s.At >= end.AddSeconds(-seconds)).ToLookup(s => (int)(end - s.At).TotalSeconds);
        return [.. Enumerable.Range(0, seconds).Reverse().Select(age =>
        {
            var group = bySecond[age].ToList();
            return new MetricPoint(end.AddSeconds(-age), group.Count, group.Count(s => s.Failed), Percentile(group.Select(s => s.Ms)));
        })];
    }

    public (int Requests, int Failures, double P95) Summary(string? version = null, int seconds = Window)
    {
        var since = DateTime.UtcNow.AddSeconds(-seconds);
        var samples = _samples.Where(s => s.At >= since && (version is null || s.Version == version)).ToList();
        return (samples.Count, samples.Count(s => s.Failed), Percentile(samples.Select(s => s.Ms)));
    }

    public IReadOnlyList<ServiceHealth> Services()
    {
        var since = DateTime.UtcNow.AddSeconds(-60);
        var samples = _samples.Where(s => s.At >= since).ToList();
        var shipped = _bank.Modules.Keys.Select(id => _catalog.Find(id)?.Service).OfType<string>().ToHashSet();

        var own = _catalog.Quests.Where(q => q.Kind == "csharp" && q.Service is not "quality").Select(q => q.Service).Distinct().Select(service =>
        {
            var mine = samples.Where(s => s.Service == service).ToList();
            return new ServiceHealth(service, "service", shipped.Contains(service), mine.Count, mine.Count(s => s.Failed), Percentile(mine.Select(s => s.Ms)), null);
        });
        var calls = _bank.Systems.Calls.Where(c => c.At >= since).ToLookup(c => c.System);
        var internals = Systems.Names.Select(name =>
        {
            var mine = calls[name].ToList();
            return new ServiceHealth(name, "system", true, mine.Count, mine.Count(c => c.Status >= 500), Percentile(mine.Select(c => c.Ms)), _bank.Systems.FaultFor(name).ToString());
        });
        return [.. own, .. internals];
    }

    public static double Percentile(IEnumerable<double> values, double p = 0.95)
    {
        var sorted = values.Order().ToList();
        return sorted.Count == 0 ? 0 : Math.Round(sorted[Math.Min(sorted.Count - 1, (int)Math.Ceiling(sorted.Count * p) - 1)], 1);
    }
}
