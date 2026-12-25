using System.Net.Http.Json;
using System.Threading.Channels;
using Kestrel.Bank;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace GoLive.Studio.Hosting;

/// <summary>Notices every payment that reaches the database, whichever endpoint made it.</summary>
internal sealed class PaymentWatcher(AmlQueue queue) : SaveChangesInterceptor
{
    private readonly AsyncLocal<List<Payment>?> _pending = new();

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        _pending.Value = eventData.Context?.ChangeTracker.Entries<Payment>().Where(e => e.State == EntityState.Added).Select(e => e.Entity).ToList();
        return new(result);
    }

    public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        foreach (var payment in _pending.Value ?? []) queue.Channel.Writer.TryWrite(payment.Id);
        _pending.Value = null;
        return new(result);
    }
}

internal sealed class AmlQueue
{
    public Channel<Guid> Channel { get; } = System.Threading.Channels.Channel.CreateBounded<Guid>(new BoundedChannelOptions(500) { FullMode = BoundedChannelFullMode.DropOldest });
}

/// <summary>Runs the player's AML rules over live payments and opens an alert for each finding.</summary>
internal sealed class AmlScreeningWorker(BankHostOptions options, AmlQueue queue, IServiceScopeFactory scopes, IHttpClientFactory http, ILogger<AmlScreeningWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var id in queue.Channel.Reader.ReadAllAsync(stoppingToken))
        {
            try { await ScreenAsync(id, stoppingToken); }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Screening payment {PaymentId} failed", id); }
        }
    }

    private async Task ScreenAsync(Guid id, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var rules = scope.ServiceProvider.GetServices<IAmlRule>().ToList();
        if (rules.Count == 0) return;

        var db = scope.ServiceProvider.GetRequiredService<BankDb>();
        var payment = await db.Payments.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct);
        for (var i = 0; payment is null && i < 5; i++)
        {
            // It was saved inside a transaction that has not been committed yet.
            await Task.Delay(100, ct);
            payment = await db.Payments.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct);
        }
        var aml = options.Systems.Aml;
        if (payment is null || aml.IsDrill(payment.CreatedAt)) return;
        var since = payment.CreatedAt.AddDays(-7);
        var history = await db.Payments.AsNoTracking()
            .Where(p => p.ClientId == payment.ClientId && p.Id != id && p.CreatedAt >= since && p.CreatedAt <= payment.CreatedAt)
            .OrderByDescending(p => p.CreatedAt).Take(200)
            .Select(p => new AmlPayment(p.Id, p.ClientId, p.Amount, "ZA", p.CreatedAt)).ToListAsync(ct);

        history.RemoveAll(p => aml.IsDrill(p.At));
        var context = new AmlContext(new AmlPayment(payment.Id, payment.ClientId, payment.Amount, "ZA", payment.CreatedAt), history);
        Kestrel.Bank.Runtime.Guard.Allow(TimeSpan.FromSeconds(5));
        foreach (var finding in rules.Select(r => r.Evaluate(context)).OfType<AmlFinding>())
        {
            var response = await http.CreateClient("aml").PostAsJsonAsync("v1/alerts",
                new { paymentId = payment.Id, clientId = payment.ClientId, finding.RuleCode, finding.Score, finding.Reason, payment.Amount }, ct);
            response.EnsureSuccessStatusCode();
        }
    }
}
