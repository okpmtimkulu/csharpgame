using GoLive.InternalSystems;
using Kestrel.Bank;
using Microsoft.EntityFrameworkCore;

namespace GoLive.Api.Live;

/// <summary>
/// The bank's other clients. They call the real endpoints, so the graphs show what the player's code actually does.
/// Rests while nobody has the game open.
/// </summary>
public sealed class Traffic(LiveBank bank, Audience audience, ILogger<Traffic> log) : BackgroundService
{
    private int _paused;

    /// <summary>Stops the background traffic for as long as the result is held.</summary>
    public IDisposable Pause()
    {
        Interlocked.Increment(ref _paused);
        return new Resume(this);
    }

    private sealed class Resume(Traffic traffic) : IDisposable
    {
        public void Dispose() => Interlocked.Decrement(ref traffic._paused);
    }

    private bool Resting => _paused > 0 || !audience.IsWatching;

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.WhenAll(
        // Two lanes with different clients in each, so nobody races themselves.
        BrowseAsync(0, stoppingToken), BrowseAsync(1, stoppingToken),
        EveryAsync(TimeSpan.FromSeconds(20), PayDayAsync, stoppingToken),
        EveryAsync(TimeSpan.FromSeconds(38), OccasionAsync, stoppingToken),
        EveryAsync(TimeSpan.FromSeconds(10), _ => { bank.SaveSystems(); return Task.CompletedTask; }, stoppingToken));

    private async Task BrowseAsync(int lane, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            await Task.Delay(Random.Shared.Next(250, 1100), ct);
            if (Resting || ClientActions.Choose(bank.Modules) is not { } action) continue;
            var client = new SimulatedClient(Random.Shared.Next(SeedData.CrowdSize / 2) * 2 + lane);
            await TryAsync(async () =>
            {
                using var http = bank.CreateClient(client.Persona);
                using var response = await action.Send(http, client, ct);
            });
        }
    }

    /// <summary>Clients would run out of money within the hour, so now and then somebody gets paid.</summary>
    private async Task PayDayAsync(CancellationToken ct) => await bank.QueryAsync(async db =>
    {
        var broke = await db.Accounts.Where(a => a.Id >= 200 && a.Kind == AccountKind.PrivateBank && a.Balance < 5_000m).Select(a => a.Id).Take(5).ToListAsync(ct);
        foreach (var id in broke) await DepositAsync(db, id, 38_500m, "Salary", ct);

        // The newest few thousand rows are plenty for the simulated clients.
        var old = DateTime.UtcNow.AddHours(-6);
        if (await db.Transactions.CountAsync(t => t.AccountId >= 200, ct) > 8_000) await db.Transactions.Where(t => t.AccountId >= 200 && t.PostedAt < old).ExecuteDeleteAsync(ct);
        return true;
    });

    private static async Task DepositAsync(BankDb db, int account, decimal amount, string description, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Accounts.Where(a => a.Id == account).ExecuteUpdateAsync(set => set.SetProperty(a => a.Balance, a => a.Balance + amount), ct);
        db.Transactions.Add(new Transaction { AccountId = account, PostedAt = DateTime.UtcNow, Amount = amount, Description = description, Category = "Income", Reference = "INCOME" });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>Things that happen less often, and give the back office something to do.</summary>
    private async Task OccasionAsync(CancellationToken ct)
    {
        var modules = bank.Modules;
        if (modules.ContainsKey("onboarding") && bank.Systems.Kyc.All.Count < 60)
        {
            using var http = bank.CreateClient(null);
            using var response = await ClientActions.ApplyAsync(http, ct);
        }
        if (modules.ContainsKey("messages") && bank.Systems.Crm.Cases.Count(c => c.Reply is null) < 6 && Random.Shared.Next(3) == 0)
        {
            using var http = bank.CreateClient(new SimulatedClient(Random.Shared.Next(SeedData.CrowdSize)).Persona);
            using var response = await ClientActions.WriteAsync(http, ct);
        }
        // The first case comes at once, so that somebody who has just written the rule sees it work.
        var cases = bank.Systems.Aml.Alerts.Count(a => a is { Status: "Open", RuleCode: "STRUCTURING" });
        if (modules.ContainsKey("payments") && modules.ContainsKey("aml-rules") && (cases == 0 || (cases < 5 && Random.Shared.Next(3) == 0)))
        {
            // Somebody splits one large amount into three that just miss the reporting threshold.
            var client = new SimulatedClient(Random.Shared.Next(SeedData.CrowdSize));
            await bank.QueryAsync(async db => { await DepositAsync(db, client.Private, 145_000m, "Cash deposit", ct); return true; });
            using var http = bank.CreateClient(client.Persona);
            for (var i = 0; i < 3; i++)
            {
                using var response = await ClientActions.PayAsync(http, client, Random.Shared.Next(45_000, 49_900), ct, "instant");
                await Task.Delay(700, ct);
            }
        }
    }

    private async Task EveryAsync(TimeSpan interval, Func<CancellationToken, Task> work, CancellationToken ct)
    {
        using var timer = new PeriodicTimer(interval);
        while (await timer.WaitForNextTickAsync(ct))
            if (!Resting) await TryAsync(() => work(ct));
    }

    private async Task TryAsync(Func<Task> work)
    {
        try { await work(); }
        catch (OperationCanceledException) { /* shutting down, or a client that gave up */ }
        catch (Exception e) { log.LogDebug(e, "A simulated client ran into trouble"); }
    }
}

/// <summary>Counts the browsers that are watching.</summary>
public sealed class Audience
{
    private int _count;
    public bool IsWatching => _count > 0;
    public void Join() => Interlocked.Increment(ref _count);
    public void Leave() => Interlocked.Decrement(ref _count);
}

/// <summary>Breaks an internal system on request, and repairs it again after a minute.</summary>
public sealed class ChaosMonkey(LiveBank bank)
{
    private readonly Dictionary<string, CancellationTokenSource> _repairs = [];
    private readonly Lock _gate = new();
    public static readonly TimeSpan Duration = TimeSpan.FromSeconds(60);

    public event Action? Changed;

    public void Set(string system, FaultMode mode, TimeSpan? duration = null)
    {
        lock (_gate)
        {
            if (_repairs.Remove(system, out var pending)) pending.Cancel();
            bank.Systems.SetFault(system, mode);
            if (mode != FaultMode.Healthy)
            {
                var repair = _repairs[system] = new CancellationTokenSource();
                _ = Task.Delay(duration ?? Duration, repair.Token).ContinueWith(_ => Set(system, FaultMode.Healthy), repair.Token, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
            }
        }
        Changed?.Invoke();
    }
}
