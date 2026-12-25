using System.Collections.Concurrent;
using GoLive.Api.Game;
using GoLive.InternalSystems;
using GoLive.Studio.Hosting;
using Microsoft.AspNetCore.SignalR;

namespace GoLive.Api.Live;

/// <summary>The live connection to the browser. The server talks, the browser listens.</summary>
public sealed class GameHub(Audience audience) : Hub
{
    public override Task OnConnectedAsync() { audience.Join(); return base.OnConnectedAsync(); }
    public override Task OnDisconnectedAsync(Exception? exception) { audience.Leave(); return base.OnDisconnectedAsync(exception); }
}

public sealed record Pulse(string Id, DateTime At, string Service, string Method, string Path, int Status, double Ms, string? Caller, IReadOnlyList<string> Targets, string Version);

public sealed record Heartbeat(IReadOnlyList<Pulse> Pulses, IReadOnlyList<SystemEvent> Events, MetricPoint Metric, int Requests, int Failures, double P95, string Version, string? Canary, int CanaryWeight);

/// <summary>Sends what happened in the last half second, in one message, so a busy bank does not flood the browser.</summary>
public sealed class Broadcaster : BackgroundService
{
    private readonly ConcurrentQueue<Pulse> _pulses = new();
    private readonly ConcurrentQueue<SystemEvent> _events = new();
    private readonly LiveBank _bank;
    private readonly LiveMetrics _metrics;
    private readonly Audience _audience;
    private readonly IHubContext<GameHub> _hub;

    public Broadcaster(LiveBank bank, LiveMetrics metrics, Audience audience, GameStore store, ChaosMonkey chaos, IHubContext<GameHub> hub)
    {
        (_bank, _metrics, _audience, _hub) = (bank, metrics, audience, hub);
        bank.Telemetry.RequestCompleted += trace => _pulses.Enqueue(new Pulse(trace.TraceId, trace.At, metrics.ServiceFor(trace.Method, trace.Route), trace.Method, trace.Path,
            trace.Status, Math.Round(trace.Ms, 1), trace.Caller, [.. trace.Spans.Select(s => s.Target).Distinct()], trace.Version));
        bank.Systems.Happened += _events.Enqueue;
        store.Changed += () => _ = hub.Clients.All.SendAsync("changed");
        chaos.Changed += () => _ = hub.Clients.All.SendAsync("chaos");
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(500));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            var pulses = Drain(_pulses);
            var events = Drain(_events);
            if (!_audience.IsWatching) continue;
            var (requests, failures, p95) = _metrics.Summary(seconds: 60);
            await _hub.Clients.All.SendAsync("heartbeat", new Heartbeat([.. pulses.TakeLast(24)], events, _metrics.Series(2)[0],
                requests, failures, p95, _bank.Version, _bank.CanaryVersion, _bank.CanaryWeight), stoppingToken);
        }
    }

    private static List<T> Drain<T>(ConcurrentQueue<T> queue)
    {
        var list = new List<T>();
        while (queue.TryDequeue(out var item)) list.Add(item);
        return list;
    }
}
