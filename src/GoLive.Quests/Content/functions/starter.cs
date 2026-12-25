using Kestrel.Bank;
using Microsoft.Azure.Functions.Worker;
using Microsoft.EntityFrameworkCore;

public class BankFunctions(BankDb db, TimeProvider clock, ILogger<BankFunctions> log)
{
    [Function("AwardPoints")]
    public async Task AwardPoints(
        [ServiceBusTrigger("card-transactions", "rewards", Connection = "ServiceBus")] CardSpent purchase, CancellationToken ct)
    {
        // This pays out again when the same message arrives twice.
        db.Rewards.Add(new RewardEntry
        {
            ClientId = purchase.ClientId,
            EventId = purchase.EventId,
            Points = (int)(purchase.Amount / 10),
            Reason = purchase.Merchant,
            EarnedAt = clock.GetUtcNow().UtcDateTime,
        });
        await db.SaveChangesAsync(ct);
        log.LogInformation("Awarded points for {EventId}", purchase.EventId);
    }

    // AccrueInterest: every day at 01:00.
}
