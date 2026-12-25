using System.Collections.Concurrent;
using System.Diagnostics;
using GoLive.InternalSystems;
using GoLive.Quests.Checks;
using GoLive.Studio.Testing;
using Kestrel.Bank;
using Microsoft.EntityFrameworkCore;

namespace GoLive.Api.Live;

public sealed record LoadPoint(int Second, int Requests, int Failures, int Polite, double P95, string Phase);

public sealed record LoadReport(bool Passed, IReadOnlyList<TestOutcome> Tests, IReadOnlyList<Fact> Facts, IReadOnlyList<LoadPoint> Points);

/// <summary>Black Friday: every simulated client at once, for half a minute, with a broken CRM in the middle.</summary>
public sealed class LoadTest(LiveBank bank, Traffic traffic, ChaosMonkey chaos)
{
    private static readonly TimeSpan Length = TimeSpan.FromSeconds(30);
    private static readonly (int From, int To) Outage = (12, 20);

    private sealed record Shot(double At, string Action, int Status, double Ms);

    public async Task<LoadReport> RunAsync(Func<LoadPoint, Task> progress, CancellationToken ct)
    {
        using var pause = traffic.Pause();
        using var drill = bank.Systems.Aml.BeginDrill();
        var before = await LedgerAsync(ct);
        var shots = new ConcurrentQueue<Shot>();
        var watch = Stopwatch.StartNew();

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var clients = Enumerable.Range(0, SeedData.CrowdSize).Select(i => Task.Run(() => ShopAsync(new SimulatedClient(i)), ct)).ToList();

        var points = new List<LoadPoint>();
        for (var second = 1; second <= Length.TotalSeconds; second++)
        {
            await Task.Delay(TimeSpan.FromSeconds(second) - watch.Elapsed is { Ticks: > 0 } wait ? wait : TimeSpan.Zero, ct);
            if (second == Outage.From) chaos.Set("crm", FaultMode.Down, TimeSpan.FromSeconds(Outage.To - Outage.From));
            var slice = shots.Where(s => s.At >= second - 1 && s.At < second).ToList();
            var point = new LoadPoint(second, slice.Count, slice.Count(IsFailure), slice.Count(IsPolite), LiveMetrics.Percentile(slice.Select(s => s.Ms)),
                second < Outage.From ? "Doors open" : second < Outage.To ? "The CRM is down" : "Recovering");
            points.Add(point);
            await progress(point);
        }
        await stop.CancelAsync();
        await Task.WhenAll(clients);

        return Report([.. shots], points, before, await LedgerAsync(ct));

        async Task ShopAsync(SimulatedClient client)
        {
            while (!stop.IsCancellationRequested)
            {
                if (ClientActions.Choose(bank.Modules) is not { } action) return;
                var start = watch.Elapsed;
                int status;
                try
                {
                    using var http = bank.CreateClient(client.Persona);
                    // A request that has started may finish, or the ledger would be read in the middle of a payment.
                    using var response = await action.Send(http, client, ct);
                    status = (int)response.StatusCode;
                }
                catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested) { status = 599; }
                shots.Enqueue(new Shot(start.TotalSeconds, action.Quest, status, (watch.Elapsed - start).TotalMilliseconds));
                try { await Task.Delay(Random.Shared.Next(30, 130), stop.Token); }
                catch (OperationCanceledException) { return; }
            }
        }
    }

    // A clear "not now" while the CRM is down is good behaviour. The same answer at any other time is a failure.
    private static bool IsPolite(Shot s) => s.Status is 502 or 503 && s.Action is "crm-profile" or "messages" && s.At >= Outage.From - 1 && s.At <= Outage.To + 1;
    private static bool IsFailure(Shot s) => s.Status >= 500 && !IsPolite(s);

    private Task<Dictionary<int, (decimal Balance, decimal Posted)>> LedgerAsync(CancellationToken ct) => bank.QueryAsync(async db =>
    {
        var posted = await db.Transactions.GroupBy(t => t.AccountId).Select(g => new { g.Key, Sum = g.Sum(t => t.Amount) }).ToDictionaryAsync(g => g.Key, g => g.Sum, ct);
        var balances = await db.Accounts.Select(a => new { a.Id, a.Balance }).ToListAsync(ct);
        return balances.ToDictionary(a => a.Id, a => (a.Balance, posted.GetValueOrDefault(a.Id)));
    });

    private static LoadReport Report(List<Shot> shots, List<LoadPoint> points, Dictionary<int, (decimal Balance, decimal Posted)> before, Dictionary<int, (decimal Balance, decimal Posted)> after)
    {
        var failures = shots.Where(IsFailure).ToList();
        var p95 = LiveMetrics.Percentile(shots.Select(s => s.Ms));
        var slowest = shots.GroupBy(s => s.Action).Select(g => (Action: g.Key, P95: LiveMetrics.Percentile(g.Select(s => s.Ms)))).OrderByDescending(g => g.P95).FirstOrDefault();
        var success = shots.Count == 0 ? 0 : 100.0 * (shots.Count - failures.Count) / shots.Count;
        var crashes = shots.Where(s => s.Status is 500 or 599).ToList();
        var off = after.Where(a => before.ContainsKey(a.Key)).Select(a => (Account: a.Key, Gap: decimal.Round(a.Value.Balance - before[a.Key].Balance - (a.Value.Posted - before[a.Key].Posted), 2))).Where(x => x.Gap != 0).ToList();

        var tests = new List<TestOutcome>
        {
            Check("99% of requests succeed", shots.Count < 200 ? "Hardly any requests ran. Ship some more endpoints, so there is a bank to test."
                : success >= 99 ? null : $"{success:0.0}% succeeded. Most failures came from '{failures.GroupBy(f => f.Action).MaxBy(g => g.Count())!.Key}'."),
            Check("95 out of 100 requests finish within 500 ms", p95 <= 500 ? null : $"The 95th percentile is {p95:0} ms. The slowest is '{slowest.Action}', at {slowest.P95:0} ms."),
            Check("Not one unhandled exception", crashes.Count == 0 ? null : $"{crashes.Count} requests ended in a crash, starting with '{crashes[0].Action}'."),
            Check("The books balance to the cent", off.Count == 0 ? null : $"{off.Count} accounts changed by a different amount than their transactions say. Account {off[0].Account} is off by R{off[0].Gap}."),
            Check("Extra: 95 out of 100 finish within 250 ms", p95 <= 250 ? null : $"The 95th percentile is {p95:0} ms. The slowest is '{slowest.Action}', at {slowest.P95:0} ms.", bonus: true),
        };
        return new LoadReport(tests.All(t => t.Passed || t.Bonus), tests,
        [
            new Fact("Requests", shots.Count.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)),
            new Fact("Success", $"{success:0.00}%"),
            new Fact("95th percentile", $"{p95:0} ms"),
            new Fact("Polite refusals", shots.Count(IsPolite).ToString(System.Globalization.CultureInfo.InvariantCulture)),
        ], points);

        static TestOutcome Check(string name, string? problem, bool bonus = false) => new(name, "Load", problem is null, bonus, problem, 0, [], []);
    }
}
