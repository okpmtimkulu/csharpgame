using Kestrel.Bank;
using Microsoft.Azure.Functions.Worker;
using Microsoft.EntityFrameworkCore;

public class BankFunctions(BankDb db, TimeProvider clock, ILogger<BankFunctions> log)
{
    private const decimal YearlyRate = 0.0725m;

    [Function("AwardPoints")]
    public async Task AwardPoints(
        [ServiceBusTrigger("card-transactions", "rewards", Connection = "ServiceBus")] CardSpent purchase, CancellationToken ct)
    {
        var points = (int)(purchase.Amount / 10);
        if (points == 0) return;

        if (await db.Rewards.AnyAsync(r => r.EventId == purchase.EventId, ct))
        {
            log.LogInformation("Skipped {EventId}, already handled", purchase.EventId);
            return;
        }

        db.Rewards.Add(new RewardEntry
        {
            ClientId = purchase.ClientId,
            EventId = purchase.EventId,
            Points = points,
            Reason = purchase.Merchant,
            EarnedAt = clock.GetUtcNow().UtcDateTime,
        });
        await db.SaveChangesAsync(ct);
        log.LogInformation("Awarded {Points} points for {EventId}", points, purchase.EventId);
    }

    [Function("AccrueInterest")]
    public async Task AccrueInterest([TimerTrigger("0 0 1 * * *")] TimerInfo timer, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var reference = $"INT{now:yyyyMMdd}";

        var accounts = await db.Accounts
            .Where(a => a.Kind == AccountKind.Savings && a.Balance > 0)
            .Where(a => !db.Transactions.Any(t => t.AccountId == a.Id && t.Reference == reference))
            .ToListAsync(ct);

        foreach (var account in accounts)
        {
            var interest = decimal.Round(account.Balance * YearlyRate / 365, 2);
            account.Balance += interest;
            db.Transactions.Add(new Transaction
            {
                AccountId = account.Id, PostedAt = now, Amount = interest, Description = "Daily interest", Category = "Interest", Reference = reference,
            });
        }
        await db.SaveChangesAsync(ct);
        log.LogInformation("Paid interest on {Count} accounts", accounts.Count);
    }
}
