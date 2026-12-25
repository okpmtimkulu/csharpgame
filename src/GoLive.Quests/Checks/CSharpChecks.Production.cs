using System.Diagnostics;
using System.Text.Json;
using GoLive.Studio.Hosting;
using GoLive.Studio.Testing;
using Kestrel.Bank;
using Microsoft.EntityFrameworkCore;
using static Kestrel.Bank.SeedData;

namespace GoLive.Quests.Checks;

/// <summary>Tickets about background work, incidents and being on call.</summary>
public static partial class CSharpChecks
{
    private static List<BankTestCase> Functions()
    {
        return
        [
            It("AwardPoints listens to card-transactions, subscription rewards", bank =>
            {
                var function = Find(bank, "AwardPoints");
                bank.Equal("serviceBus", function.Trigger, "The trigger on AwardPoints");
                bank.Equal("card-transactions", function.Source, "The topic");
                bank.Equal("rewards", function.Subscription, "The subscription");
                return Task.CompletedTask;
            }),
            It("R84.50 earns 8 points", async bank =>
            {
                await Spend(bank, "e1", 84.50m);
                bank.Equal(8, await Points(bank), "Naledi's points");
            }),
            It("The same message twice earns once", async bank =>
            {
                await Spend(bank, "e1", 500m);
                await Spend(bank, "e1", 500m);
                await Spend(bank, "e2", 500m);
                bank.Equal(100, await Points(bank), "Naledi's points after three messages, two of them identical");
            }),
            It("Under R10 stores nothing", async bank =>
            {
                await Spend(bank, "small", 9.99m);
                bank.Equal(0, await bank.Db(db => db.Rewards.CountAsync()), "The number of reward entries");
            }),
            It("AccrueInterest runs daily at 01:00", bank =>
            {
                var function = Find(bank, "AccrueInterest");
                bank.Equal("timer", function.Trigger, "The trigger on AccrueInterest");
                bank.Equal("0 0 1 * * *", string.Join(' ', function.Source.Split(' ', StringSplitOptions.RemoveEmptyEntries)), "The schedule");
                return Task.CompletedTask;
            }),
            It("Savings earn a day of interest", async bank =>
            {
                Find(bank, "AccrueInterest");
                await bank.Functions.RunTimerAsync("AccrueInterest");
                bank.Equal(312_061.97m, await bank.BalanceOf(NalediSavings), "Naledi's savings after one day (R312 000 × 7.25% ÷ 365 is R61.97)");
                var row = await bank.Db(db => db.Transactions.FirstOrDefaultAsync(t => t.AccountId == NalediSavings && t.Category == "Interest"));
                bank.Equal(61.97m, row?.Amount, "The interest transaction");
                bank.Equal(84_310.55m, await bank.BalanceOf(NalediPrivate), "The private bank account, which earns no interest,");
            }),
            It("Running twice in a day pays once, and the next day pays again", async bank =>
            {
                Find(bank, "AccrueInterest");
                await bank.Functions.RunTimerAsync("AccrueInterest");
                await bank.Functions.RunTimerAsync("AccrueInterest");
                bank.Equal(312_061.97m, await bank.BalanceOf(NalediSavings), "The savings balance after two runs on one day");
                bank.Clock.Advance(TimeSpan.FromDays(1));
                await bank.Functions.RunTimerAsync("AccrueInterest");
                bank.Equal(312_123.95m, await bank.BalanceOf(NalediSavings), "The savings balance after the second day");
            }),
        ];

        static FunctionInfo Find(BankTest bank, string name) => bank.Functions.Functions.FirstOrDefault(f => f.Name == name) ?? throw new CheckFailedException($"There is no function called {name}. Add [Function(\"{name}\")] and a trigger attribute.");
        static Task Spend(BankTest bank, string id, decimal amount) =>
            bank.Functions.DeliverAsync("card-transactions", JsonSerializer.Serialize(new CardSpent(id, NalediId, 1, "Truth Coffee", amount), JsonSerializerOptions.Web));
        static Task<int> Points(BankTest bank) => bank.Db(db => db.Rewards.Where(r => r.ClientId == NalediId).SumAsync(r => r.Points));
    }

    private static List<BankTestCase> Insights() =>
    [
        It("The numbers are still right", async bank =>
        {
            var reply = (await bank.Get("/insights?days=30")).MustBe(200);
            var since = BankTest.Start.UtcDateTime.AddDays(-30);
            var expected = await bank.Db(async db =>
            {
                var mine = await db.Accounts.Where(a => a.ClientId == NalediId).Select(a => a.Id).ToListAsync();
                var all = await db.Transactions.Where(t => mine.Contains(t.AccountId)).ToListAsync();
                return all.Where(t => t.PostedAt >= since && t.Amount < 0 && t.Category != "Transfer").GroupBy(t => t.Category)
                    .Select(g => (Category: g.Key, Spent: -g.Sum(t => t.Amount), Count: g.Count())).OrderByDescending(c => c.Spent).ToList();
            });
            bank.Equal(string.Join(", ", expected.Select(c => c.Category)), string.Join(", ", reply.Items("categories").Select(c => reply.At(c, "category").ToString())), "The categories, highest spend first,");
            bank.Equal(expected.Sum(c => c.Spent), reply.Number("totalSpent"), "totalSpent");
            bank.Equal(expected[0].Spent, reply.Number("categories.0.spent"), "The highest spend");
            bank.Equal(expected[0].Count, reply.At("categories.0.count").GetInt32(), "The count for the highest spend");
        }),
        It("At most two SQL statements", async bank =>
        {
            bank.Telemetry.ClearSql();
            (await bank.Get("/insights?days=30")).MustBe(200);
            var count = bank.Telemetry.Sql.Count;
            bank.True(count is > 0 and <= 2, $"One request sent {count} SQL statements to the database. Ask one question that covers every account and category.");
        }),
        It("Fast, even with a database across the network", async bank =>
        {
            await bank.Get("/insights?days=1"); // warm up
            bank.SqlLatency = TimeSpan.FromMilliseconds(20);
            var watch = Stopwatch.StartNew();
            (await bank.Get("/insights?days=30")).MustBe(200);
            bank.True(watch.ElapsedMilliseconds < 200, $"It took {watch.ElapsedMilliseconds} ms with a 20 ms trip to the database.");
        }),
        It("days changes the period", async bank =>
        {
            var week = (await bank.Get("/insights?days=7")).MustBe(200).Number("totalSpent");
            var quarter = (await bank.Get("/insights?days=90")).MustBe(200).Number("totalSpent");
            bank.True(quarter > week, "Ninety days should include more spending than seven.");
        }),
        It("Naledi only sees her own spending", async bank =>
        {
            var tariq = (await bank.Get("/insights?days=30", Persona.Tariq)).MustBe(200);
            bank.Equal("Health", string.Join(", ", tariq.Items("categories").Select(c => tariq.At(c, "category").ToString())), "Tariq's categories");
        }),
    ];

    private static List<BankTestCase> Vouchers() =>
    [
        It("A voucher takes the money and gives a code", async bank =>
        {
            var reply = (await bank.Post("/vouchers", new { accountId = NalediPrivate, amount = 500 })).MustBe(201);
            bank.True(reply.Text("code").Length >= 8, "The code should be hard to guess. Use at least 8 characters.");
            reply.At("expiresAt");
            bank.Equal(83_810.55m, await bank.BalanceOf(NalediPrivate), "The balance");
        }),
        It("Ten at once: three win, seven are refused", async bank =>
        {
            bank.SqlLatency = TimeSpan.FromMilliseconds(15);
            var replies = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => bank.Post("/vouchers", new { accountId = NalediSavings, amount = 100_000 })));
            var issued = replies.Count(r => r.Status == 201);
            bank.Equal(3, issued, "R312 000 pays for three vouchers of R100 000. The number issued");
            bank.Equal(7, replies.Count(r => r.Status == 422), "The number refused with 422");
            bank.Equal(12_000m, await bank.BalanceOf(NalediSavings), "The balance afterwards");
        }),
        It("One transaction per voucher, none for a refusal", async bank =>
        {
            bank.SqlLatency = TimeSpan.FromMilliseconds(10);
            var replies = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => bank.Post("/vouchers", new { accountId = NalediSavings, amount = 150_000 })));
            var rows = await bank.Db(db => db.Transactions.CountAsync(t => t.AccountId == NalediSavings && t.Amount == -150_000m));
            bank.Equal(replies.Count(r => r.Status == 201), rows, "The number of transactions");
            bank.Equal(2, rows, "The number of vouchers of R150 000 that R312 000 can pay for");
        }),
        It("The UPDATE itself checks the balance", async bank =>
        {
            bank.Telemetry.ClearSql();
            (await bank.Post("/vouchers", new { accountId = NalediPrivate, amount = 500 })).MustBe(201);
            var update = bank.Telemetry.Sql.FirstOrDefault(s => s.Contains("UPDATE \"Accounts\"")) ?? "";
            var where = update.IndexOf("WHERE", StringComparison.Ordinal);
            bank.True(where > 0 && update[where..].Contains("\"Balance\""), "The UPDATE on Accounts has no balance check in its WHERE clause, so another request, or another server, can get in between.");
        }),
        It("The usual checks still hold", async bank =>
        {
            (await bank.Post("/vouchers", new { accountId = NalediPrivate, amount = -5 })).MustBe(400);
            (await bank.Post("/vouchers", new { accountId = TariqPrivate, amount = 5 })).MustBe(404);
            (await bank.Post("/vouchers", new { accountId = NalediPrivate, amount = 134_310.56m })).MustBe(422);
            (await bank.Post("/vouchers", new { accountId = NalediPrivate, amount = 134_310.55m })).MustBe(201, "The overdraft may be used to the last cent");
        }),
    ];

    private static readonly string NalediIdNumber = SouthAfricanId.Create(1988, 4, 12, 5047);

    private static void NothingPersonal(BankTest bank)
    {
        foreach (var entry in bank.Telemetry.Logs)
        {
            var text = entry.Message + string.Join(' ', entry.Properties.Values);
            foreach (var (secret, what) in new[] { (NalediIdNumber, "an ID number"), ("8804121111111", "an ID number"), ("0825550110", "a phone number"), ("Naledi", "the client's name") })
                bank.True(!text.Contains(secret), $"This log contains {what}: \"{entry.Message}\"");
        }
    }

    private static LogEntry OnlyLog(BankTest bank, string level)
    {
        var entries = bank.Telemetry.Logs.Where(l => l.Level == level).ToList();
        if (entries.Count != 1) throw new CheckFailedException($"There should be exactly one {level} log, but there are {entries.Count}.");
        return entries[0];
    }

    private static List<BankTestCase> AuditLog() =>
    [
        It("A callback becomes a CRM case and a reference", async bank =>
        {
            var reply = (await bank.Post("/support/callback", new { idNumber = NalediIdNumber, phone = "0825550110", topic = "Bond" })).MustBe(202);
            bank.True(reply.Text("reference").Length > 3, "The response needs a reference.");
            bank.Equal(1, bank.Systems.Crm.Cases.Count, "The number of CRM cases");
        }),
        It("Success is one searchable log line", async bank =>
        {
            var reference = (await bank.Post("/support/callback", new { idNumber = NalediIdNumber, phone = "0825550110", topic = "Bond" })).MustBe(202).Text("reference");
            var entry = OnlyLog(bank, "Information");
            bank.Equal(reference, entry.Properties.GetValueOrDefault("Reference"), "The Reference property");
            bank.Equal("1", entry.Properties.GetValueOrDefault("ClientId"), "The ClientId property");
            bank.Equal("Bond", entry.Properties.GetValueOrDefault("Topic"), "The Topic property");
        }),
        It("Nothing personal is logged on success", async bank =>
        {
            (await bank.Post("/support/callback", new { idNumber = NalediIdNumber, phone = "0825550110", topic = "Bond" })).MustBe(202);
            NothingPersonal(bank);
        }),
        It("A wrong ID number is a warning, without the number", async bank =>
        {
            (await bank.Post("/support/callback", new { idNumber = "8804121111111", phone = "0825550110", topic = "Bond" })).MustBe(403);
            bank.Equal("1", OnlyLog(bank, "Warning").Properties.GetValueOrDefault("ClientId"), "The ClientId property");
            NothingPersonal(bank);
        }),
        It("A CRM failure is an error that says what happened", async bank =>
        {
            bank.Systems.FailNext("crm", 10);
            MustBeUnavailable(await bank.Post("/support/callback", new { idNumber = NalediIdNumber, phone = "0825550110", topic = "Bond" }), "The CRM");
            var entry = OnlyLog(bank, "Error");
            bank.True(entry.Properties.GetValueOrDefault("StatusCode") is "503" or "ServiceUnavailable", "The StatusCode property should hold the CRM's answer, 503.");
            bank.True(entry.Properties.ContainsKey("Reference"), "The Error log needs the Reference property.");
            NothingPersonal(bank);
        }),
    ];
}
