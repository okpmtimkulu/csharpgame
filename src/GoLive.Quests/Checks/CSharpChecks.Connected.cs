using System.Text.Json;
using GoLive.Studio.Hosting;
using GoLive.Studio.Testing;
using Kestrel.Bank;
using Microsoft.EntityFrameworkCore;
using static Kestrel.Bank.SeedData;

namespace GoLive.Quests.Checks;

/// <summary>Tickets that connect the bank to its internal platforms.</summary>
public static partial class CSharpChecks
{
    private static List<BankTestCase> CrmProfile() =>
    [
        It("Naledi sees her own details", async bank =>
        {
            var reply = (await bank.Get("/profile")).MustBe(200);
            bank.Equal("Naledi Dlamini", reply.Text("fullName"), "fullName");
            bank.Equal("naledi@fynbosfoods.example", reply.Text("email"), "email");
            bank.Equal("+27 82 555 0110", reply.Text("mobile"), "mobile");
            bank.Equal("Private + Business", reply.Text("segment"), "segment");
        }),
        It("And the banker who looks after her", async bank =>
        {
            var reply = (await bank.Get("/profile")).MustBe(200);
            bank.Equal("Thandi Mokoena", reply.Text("banker.name"), "banker.name");
            bank.Equal("thandi.mokoena@kestrel.example", reply.Text("banker.email"), "banker.email");
            bank.Equal("+27 21 555 0142", reply.Text("banker.phone"), "banker.phone");
        }),
        It("Tariq gets his own banker", async bank =>
            bank.Equal("Johan Steyn", (await bank.Get("/profile", Persona.Tariq)).MustBe(200).Text("banker.name"), "Tariq's banker")),
        It("One call to the CRM does it", async bank =>
        {
            (await bank.Get("/profile")).MustBe(200);
            bank.Equal(1, bank.Systems.CallsTo("crm").Count, "The number of calls to the CRM");
        }),
        It("The ID number never leaves the CRM", async bank =>
        {
            (await bank.Get("/profile")).MustBe(200);
            var path = Uri.UnescapeDataString(bank.Systems.CallsTo("crm")[0].Path);
            bank.True(path.Contains("$select=") && !path.Contains("governmentid"), "The request to the CRM should use $select to name the columns it needs, and governmentid is not one of them.");
        }),
        It("A contact the CRM does not know answers 404", async bank =>
            (await bank.Get("/profile", new Persona("ghost", "A ghost", 999, Guid.NewGuid()))).MustBe(404)),
        It("A CRM outage is not a crash", async bank =>
        {
            bank.Systems.FailNext("crm", 10);
            MustBeUnavailable(await bank.Get("/profile"), "The CRM");
        }),
    ];

    private static readonly string Applicant = SouthAfricanId.Create(1995, 6, 15, 1234);
    private static object Apply(string name = "Ayesha Patel", string? id = null) => new { fullName = name, idNumber = id ?? Applicant, email = "ayesha@example.com" };

    private static List<BankTestCase> Onboarding() =>
    [
        It("A clean applicant becomes a client", async bank =>
        {
            var reply = (await bank.Post("/onboarding", Apply(), anonymous: true)).MustBe(201);
            bank.Equal("Approved", reply.Text("status"), "status");
            var number = reply.Text("accountNumber");
            var account = await bank.Db(db => db.Accounts.FirstOrDefaultAsync(a => a.Number == number));
            bank.True(account is not null, $"accountNumber is {number}, but there is no such account in the database.");
            bank.Equal(AccountKind.PrivateBank, account!.Kind, "The kind of account");
            var client = await bank.Db(db => db.Clients.SingleAsync(c => c.Id == account.ClientId));
            bank.Equal("Ayesha Patel", client.FullName, "The name on the new client");
        }),
        It("The CRM knows the new client by the same id", async bank =>
        {
            (await bank.Post("/onboarding", Apply(), anonymous: true)).MustBe(201);
            var contact = bank.Systems.Crm.Contacts.FirstOrDefault(c => c.FullName == "Ayesha Patel");
            bank.True(contact is not null, "There is no contact called Ayesha Patel in the CRM.");
            bank.True(await bank.Db(db => db.Clients.AnyAsync(c => c.CrmContactId == contact!.Id)), "Client.CrmContactId should be the id of the CRM contact.");
        }),
        It("Everyone is screened", async bank =>
        {
            (await bank.Post("/onboarding", Apply(), anonymous: true)).MustBe(201);
            bank.Equal(1, bank.Systems.Kyc.All.Count, "The number of KYC screenings");
        }),
        It("A sanctions hit is declined, without saying why", async bank =>
        {
            var reply = (await bank.Post("/onboarding", Apply("Casper Phantom"), anonymous: true)).MustBe(200);
            bank.Equal("Declined", reply.Text("status"), "status");
            foreach (var word in new[] { "sanction", "kyc", "risk" }) reply.MustNotContain(word, "Telling the applicant why is tipping off.");
            bank.True(bank.Systems.Crm.Contacts.All(c => c.FullName != "Casper Phantom"), "A declined applicant should not be in the CRM.");
        }),
        It("An identity mismatch is declined", async bank =>
            bank.Equal("Declined", (await bank.Post("/onboarding", Apply("John Doe"), anonymous: true)).MustBe(200).Text("status"), "status")),
        It("A politically exposed person goes to a banker", async bank =>
        {
            var reply = (await bank.Post("/onboarding", Apply("Hon. Grace Molefe"), anonymous: true)).MustBe(202);
            bank.Equal("Referred", reply.Text("status"), "status");
            bank.True(bank.Systems.Crm.Contacts.Any(c => c.FullName == "Hon. Grace Molefe"), "The applicant should be a contact in the CRM.");
            bank.Equal(1, bank.Systems.Crm.Cases.Count, "The number of CRM cases");
            bank.True(!await bank.Db(db => db.Clients.AnyAsync(c => c.FullName == "Hon. Grace Molefe")), "No client should exist until a banker has decided.");
        }),
        It("A bad ID number answers 400 before anyone else is asked", async bank =>
        {
            (await bank.Post("/onboarding", Apply(id: "9506151234089"), anonymous: true)).MustBe(400, "The check digit is wrong");
            (await bank.Post("/onboarding", Apply(name: " "), anonymous: true)).MustBe(400, "The name is blank");
            bank.Equal(0, bank.Systems.Calls.Count, "The number of calls to internal systems");
        }),
        It("An existing client answers 409", async bank =>
        {
            (await bank.Post("/onboarding", Apply(), anonymous: true)).MustBe(201);
            (await bank.Post("/onboarding", Apply(), anonymous: true)).MustBe(409);
        }),
        It("Two new clients get different account numbers", async bank =>
        {
            var one = (await bank.Post("/onboarding", Apply(), anonymous: true)).MustBe(201).Text("accountNumber");
            var two = (await bank.Post("/onboarding", Apply("Luca Ferreira", SouthAfricanId.Create(1990, 2, 3, 7001)), anonymous: true)).MustBe(201).Text("accountNumber");
            bank.True(one != two, $"Both clients got account number {one}.");
        }),
    ];

    private static readonly DateTime Noon = new(2026, 3, 18, 12, 0, 0, DateTimeKind.Utc);
    private static AmlPayment Sent(decimal amount, double hoursAgo) => new(Guid.NewGuid(), 1, amount, "ZA", Noon.AddHours(-hoursAgo));

    private static List<BankTestCase> AmlRules()
    {
        return
        [
            Unit("Both rules are registered", bank =>
            {
                var codes = Rules(bank).Select(r => r.Code).Order().ToList();
                bank.Equal("STRUCTURING, VELOCITY", string.Join(", ", codes), "The registered rule codes");
                return Task.CompletedTask;
            }),
            Unit("Three payments just under R50 000 in a day are structuring", bank =>
            {
                var finding = Structuring(bank, Sent(49_000m, 0), Sent(48_500m, 3), Sent(47_000m, 9));
                bank.True(finding is not null, "R49 000, R48 500 and R47 000 within nine hours should raise a finding.");
                bank.Equal("STRUCTURING", finding!.RuleCode, "RuleCode");
                bank.True(finding.Score is >= 1 and <= 100, $"Score should be from 1 to 100, but it is {finding.Score}.");
                bank.True(!string.IsNullOrWhiteSpace(finding.Reason), "The finding needs a reason.");
                return Task.CompletedTask;
            }),
            Unit("Two are not enough", bank => Silent(bank, Structuring(bank, Sent(49_000m, 0), Sent(48_500m, 3)), "two large payments")),
            Unit("The edges of the range are exact", bank =>
            {
                bank.True(Structuring(bank, Sent(40_000m, 0), Sent(40_000m, 1), Sent(49_999.99m, 2)) is not null, "R40 000 and R49 999.99 are both inside the range.");
                bank.True(Structuring(bank, Sent(50_000m, 0), Sent(50_000m, 1), Sent(50_000m, 2)) is null, "R50 000 is reported automatically, so it is not structuring.");
                return Silent(bank, Structuring(bank, Sent(39_999.99m, 0), Sent(45_000m, 1), Sent(45_000m, 2)), "a payment of R39 999.99");
            }),
            Unit("Payments older than 24 hours do not count", bank => Silent(bank, Structuring(bank, Sent(49_000m, 0), Sent(49_000m, 2), Sent(49_000m, 25)), "a payment from 25 hours ago")),
            Unit("Buying coffee after three large payments is fine", bank => Silent(bank, Structuring(bank, Sent(42m, 0), Sent(49_000m, 1), Sent(49_000m, 2), Sent(49_000m, 3)), "a R42 payment")),
            Unit("Eleven payments in an hour is too fast", bank =>
            {
                var ten = Enumerable.Range(1, 10).Select(i => Sent(100m, i * 0.05)).ToArray();
                bank.True(Velocity(bank, Sent(100m, 0), ten) is { RuleCode: "VELOCITY" }, "Eleven payments within half an hour should raise a VELOCITY finding.");
                return Silent(bank, Velocity(bank, Sent(100m, 0), ten[..9]), "exactly ten payments");
            }),
            Unit("Eleven payments over a day are normal", bank =>
                Silent(bank, Velocity(bank, Sent(100m, 0), [.. Enumerable.Range(1, 10).Select(i => Sent(100m, i * 2))]), "eleven payments spread over twenty hours")),
        ];

        static List<IAmlRule> Rules(BankTest bank) => [.. bank.Resolve<IEnumerable<IAmlRule>>("No rules are registered.")];
        static IAmlRule Rule(BankTest bank, string code) => Rules(bank).FirstOrDefault(r => r.Code == code) ?? throw new CheckFailedException($"No registered rule has the code {code}. Register it in ConfigureServices.");
        static AmlFinding? Structuring(BankTest bank, AmlPayment payment, params AmlPayment[] history) => Rule(bank, "STRUCTURING").Evaluate(new AmlContext(payment, history));
        static AmlFinding? Velocity(BankTest bank, AmlPayment payment, params AmlPayment[] history) => Rule(bank, "VELOCITY").Evaluate(new AmlContext(payment, history));
        static Task Silent(BankTest bank, AmlFinding? finding, string what)
        {
            bank.True(finding is null, $"There should be no finding for {what}, but the rule said: {finding?.Reason}");
            return Task.CompletedTask;
        }
    }

    private static List<BankTestCase> Messages() =>
    [
        It("A message becomes a CRM case", async bank =>
        {
            var reply = (await bank.Post("/messages", new { subject = "Bond statement", body = "Please send my 2025 statement." })).MustBe(201);
            var found = bank.Systems.Crm.Cases;
            bank.Equal(1, found.Count, "The number of cases in the CRM");
            bank.Equal("Bond statement", found[0].Title, "The case title");
            bank.Equal(NalediCrm, found[0].CustomerId, "The contact on the case");
            bank.Equal(found[0].Id.ToString(), reply.Text("id"), "The id in the response");
        }),
        It("GET /messages shows the banker's reply", async bank =>
        {
            (await bank.Post("/messages", new { subject = "First", body = "1" })).MustBe(201);
            bank.Clock.Advance(TimeSpan.FromMinutes(5));
            (await bank.Post("/messages", new { subject = "Second", body = "2" })).MustBe(201);
            bank.Systems.Crm.ReplyToCase(bank.Systems.Crm.Cases[0].Id, "On its way", resolve: true);
            var reply = (await bank.Get("/messages")).MustBe(200);
            bank.Equal("Second, First", string.Join(", ", reply.Items().Select(i => reply.At(i, "subject").ToString())), "The subjects, newest first,");
            bank.Equal("On its way", reply.Text("1.reply"), "reply");
            bank.Equal(0, (await bank.Get("/messages", Persona.Tariq)).MustBe(200).Items().Count, "The number of messages Tariq sees");
        }),
        It("Two hiccups are survived", async bank =>
        {
            bank.Systems.FailNext("crm", 2);
            (await bank.Post("/messages", new { subject = "Hi", body = "" })).MustBe(201, "The CRM failed twice and then recovered");
            bank.Equal(3, bank.Systems.CallsTo("crm").Count, "The number of attempts");
        }),
        It("429 Too Many Requests is retried", async bank =>
        {
            bank.Systems.FailNext("crm", 1, status: 429);
            (await bank.Post("/messages", new { subject = "Hi", body = "" })).MustBe(201);
        }),
        It("A lost answer does not create a second case", async bank =>
        {
            bank.Systems.FailNext("crm", 1, afterCommit: true);
            (await bank.Post("/messages", new { subject = "Only once", body = "" })).MustBe(201);
            bank.Equal(1, bank.Systems.Crm.Cases.Count, "The CRM saved the case, then its answer got lost and the call was retried. The number of cases");
        }),
        It("It gives up after three attempts with 503 and Retry-After", async bank =>
        {
            bank.Systems.FailNext("crm", 20);
            var reply = (await bank.Post("/messages", new { subject = "Hi", body = "" })).MustBe(503);
            bank.True(reply.HasRetryAfter, "The 503 should carry a Retry-After header.");
            bank.Equal(3, bank.Systems.CallsTo("crm").Count, "The number of attempts");
        }),
        It("A mistake on our side is not retried", async bank =>
        {
            bank.Systems.FailNext("crm", 1, status: 400);
            await bank.Post("/messages", new { subject = "Hi", body = "" });
            bank.Equal(1, bank.Systems.CallsTo("crm").Count, "Asking again will not fix a 400. The number of attempts");
        }),
        It("The wait grows between attempts", async bank =>
        {
            bank.Systems.FailNext("crm", 2);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            (await bank.Post("/messages", new { subject = "Hi", body = "" })).MustBe(201);
            bank.True(watch.ElapsedMilliseconds >= 60, "The retries came straight after each other. Give a struggling system time to recover.");
        }),
    ];

    private static List<BankTestCase> Cards() =>
    [
        It("Naledi sees her three cards", async bank =>
        {
            var reply = (await bank.Get("/cards")).MustBe(200);
            bank.Equal("Everyday, Travel, Subscriptions", string.Join(", ", reply.Items().Select(i => reply.At(i, "nickname").ToString())), "The nicknames");
        }),
        It("Freezing blocks the plastic and shows it", async bank =>
        {
            var reply = (await bank.Patch("/cards/1", new { isFrozen = true })).MustBe(200);
            bank.True(reply.At("isFrozen").ValueKind == JsonValueKind.True, "isFrozen should be true in the response.");
            bank.Equal("BLOCKED", bank.Systems.Cards.Find(1)?.Status, "The status in card management");
            bank.True((await bank.Get("/cards")).MustBe(200).At("0.isFrozen").ValueKind == JsonValueKind.True, "The card should still be frozen when the list is loaded again.");
        }),
        It("Freezing leaves the limit alone", async bank =>
        {
            var reply = (await bank.Patch("/cards/1", new { isFrozen = true })).MustBe(200);
            bank.Equal(25_000m, reply.Number("dailyLimit"), "dailyLimit");
            bank.Equal(25_000m, bank.Systems.Cards.Find(1)!.DailyLimit, "The limit in card management");
        }),
        It("Changing the limit leaves the card frozen", async bank =>
        {
            (await bank.Patch("/cards/1", new { isFrozen = true })).MustBe(200);
            var reply = (await bank.Patch("/cards/1", new { dailyLimit = 3_000 })).MustBe(200);
            bank.Equal(3_000m, reply.Number("dailyLimit"), "dailyLimit");
            bank.Equal("BLOCKED", bank.Systems.Cards.Find(1)!.Status, "The status in card management");
        }),
        It("Silly limits answer 400", async bank =>
        {
            (await bank.Patch("/cards/1", new { dailyLimit = -1 })).MustBe(400);
            (await bank.Patch("/cards/1", new { dailyLimit = 50_001 })).MustBe(400);
            bank.Equal(0, bank.Systems.CallsTo("card-management").Count, "The number of calls to card management");
        }),
        It("Someone else's card answers 404", async bank =>
        {
            (await bank.Patch("/cards/4", new { isFrozen = true })).MustBe(404);
            bank.Equal(0, bank.Systems.CallsTo("card-management").Count, "The number of calls to card management");
        }),
        It("We never claim a card is frozen when it is not", async bank =>
        {
            bank.Systems.FailNext("card-management", 10);
            MustBeUnavailable(await bank.Patch("/cards/1", new { isFrozen = true }), "Card management");
            bank.True(!await bank.Db(db => db.Cards.Where(c => c.Id == 1).Select(c => c.IsFrozen).SingleAsync()), "The card system was down, so the card is not blocked. Our database says it is.");
        }),
    ];

    private static List<BankTestCase> ProgrammableCard()
    {
        var calm = new CardContext(0m, 25_000m, false);
        return
        [
            Unit("Groceries are approved", bank => Decide(bank, Swipe(), calm, true)),
            Unit("Gambling is declined, with a reason", bank => Decide(bank, Swipe(mcc: "7995", amount: 50m), calm, false)),
            Unit("Lisbon needs travel mode", async bank =>
            {
                await Decide(bank, Swipe(country: "PT", currency: "EUR"), calm, false);
                await Decide(bank, Swipe(country: "PT", currency: "EUR"), calm with { TravelMode = true }, true);
            }),
            Unit("The daily limit counts what was already spent", async bank =>
            {
                await Decide(bank, Swipe(amount: 1_000m), new CardContext(24_000m, 25_000m, false), true);
                await Decide(bank, Swipe(amount: 1_000.01m), new CardContext(24_000m, 25_000m, false), false);
            }),
            Unit("Night is judged in Johannesburg, not in UTC", async bank =>
            {
                await Decide(bank, Swipe(amount: 1_500m, utcHour: 21), calm, false, "21:00 UTC is 23:00 in Johannesburg.");
                await Decide(bank, Swipe(amount: 1_500m, utcHour: 2), calm, false, "02:00 UTC is 04:00 in Johannesburg.");
                await Decide(bank, Swipe(amount: 1_500m, utcHour: 3), calm, true, "03:00 UTC is 05:00 in Johannesburg.");
                await Decide(bank, Swipe(amount: 1_500m, utcHour: 20), calm, true, "20:00 UTC is 22:00 in Johannesburg.");
            }),
            Unit("Small purchases at night are fine", bank => Decide(bank, Swipe(amount: 1_000m, utcHour: 23), calm, true)),
            Unit("Round-ups go to the next R10", bank =>
            {
                var program = Program(bank);
                bank.Equal(5.50m, program.AfterTransaction(Swipe(amount: 84.50m)), "The round-up on R84.50");
                bank.Equal(0m, program.AfterTransaction(Swipe(amount: 90m)), "The round-up on R90.00");
                bank.Equal(9.99m, program.AfterTransaction(Swipe(amount: 100.01m)), "The round-up on R100.01");
                bank.Equal(0m, program.AfterTransaction(Swipe(amount: 84.50m, currency: "EUR")), "The round-up on a purchase in euros");
                return Task.CompletedTask;
            }),
            It("A real tap runs the program and saves the change", async bank =>
            {
                var reply = (await bank.Post("/cards/1/tap", new { merchant = "Truth Coffee", mcc = "5814", amount = 84.50m })).MustBe(200);
                bank.True(reply.At("approved").ValueKind == JsonValueKind.True, $"The coffee should be approved, but the card said: {reply.Text("reason")}");
                bank.Equal(312_005.50m, await bank.BalanceOf(NalediSavings), "The savings balance after the round-up");
            }),
        ];

        static ICardProgram Program(BankTest bank) => bank.Resolve<ICardProgram>("No ICardProgram is registered. Add it in ConfigureServices.");
        static CardSwipe Swipe(string mcc = "5411", decimal amount = 350m, string country = "ZA", string currency = "ZAR", int utcHour = 10) =>
            new("Test merchant", mcc, amount, currency, country, new DateTime(2026, 3, 18, utcHour, 0, 0, DateTimeKind.Utc));

        static Task Decide(BankTest bank, CardSwipe swipe, CardContext context, bool approved, string note = "")
        {
            var decision = Program(bank).BeforeTransaction(swipe, context);
            bank.True(decision.Approved == approved, $"{swipe.Currency} {swipe.Amount} at category {swipe.Mcc} in {swipe.CountryCode} should be {(approved ? "approved" : "declined")}, but it was {(decision.Approved ? "approved" : $"declined: {decision.Reason}")}. {note}".TrimEnd());
            bank.True(!string.IsNullOrWhiteSpace(decision.Reason), "Every decision needs a reason.");
            return Task.CompletedTask;
        }
    }

    private static List<BankTestCase> Forex() =>
    [
        It("R10 000 buys dollars at mid plus half a percent", async bank =>
        {
            var reply = (await bank.Post("/fx/quotes", new { currency = "USD", randAmount = 10_000 })).MustBe(200);
            bank.Equal(18.3362m, reply.Number("rate"), "rate (18.2450 × 1.005)");
            bank.Equal(545.37m, reply.Number("foreignAmount"), "foreignAmount");
            reply.At("quoteId");
            var expires = reply.At("expiresAt").GetDateTimeOffset();
            bank.Equal(60, (int)(expires - bank.Clock.GetUtcNow()).TotalSeconds, "The number of seconds the quote is valid");
        }),
        It("Treasury is asked once per 30 seconds", async bank =>
        {
            for (var i = 0; i < 4; i++) (await bank.Post("/fx/quotes", new { currency = "EUR", randAmount = 500 + i })).MustBe(200);
            bank.Equal(1, bank.Systems.CallsTo("treasury").Count, "The number of calls to Treasury for four quick quotes");
            bank.Clock.Advance(TimeSpan.FromSeconds(31));
            (await bank.Post("/fx/quotes", new { currency = "EUR", randAmount = 500 })).MustBe(200);
            bank.Equal(2, bank.Systems.CallsTo("treasury").Count, "The number of calls to Treasury 31 seconds later");
        }),
        It("Each currency has its own rate", async bank =>
        {
            var usd = (await bank.Post("/fx/quotes", new { currency = "USD", randAmount = 1000 })).MustBe(200).Number("rate");
            var gbp = (await bank.Post("/fx/quotes", new { currency = "GBP", randAmount = 1000 })).MustBe(200).Number("rate");
            bank.True(usd != gbp, $"Dollars and pounds have the same rate, {usd}. Is the cache key the same for both?");
        }),
        It("Accepting in time debits the account", async bank =>
        {
            var id = (await bank.Post("/fx/quotes", new { currency = "EUR", randAmount = 10_000 })).MustBe(200).Text("quoteId");
            bank.Clock.Advance(TimeSpan.FromSeconds(45));
            (await bank.Post($"/fx/quotes/{id}/accept", null)).MustBe(200);
            bank.Equal(74_310.55m, await bank.BalanceOf(NalediPrivate), "The private bank account balance");
        }),
        It("After 60 seconds the quote is gone", async bank =>
        {
            var id = (await bank.Post("/fx/quotes", new { currency = "EUR", randAmount = 10_000 })).MustBe(200).Text("quoteId");
            bank.Clock.Advance(TimeSpan.FromSeconds(61));
            (await bank.Post($"/fx/quotes/{id}/accept", null)).MustBe(410);
            bank.Equal(84_310.55m, await bank.BalanceOf(NalediPrivate), "The balance");
        }),
        It("A quote works once, and only for its owner", async bank =>
        {
            var id = (await bank.Post("/fx/quotes", new { currency = "EUR", randAmount = 10_000 })).MustBe(200).Text("quoteId");
            (await bank.Post($"/fx/quotes/{id}/accept", null, Persona.Tariq)).MustBe(404);
            (await bank.Post($"/fx/quotes/{id}/accept", null)).MustBe(200);
            (await bank.Post($"/fx/quotes/{id}/accept", null)).MustBe(409, "The quote was already used");
            bank.Equal(74_310.55m, await bank.BalanceOf(NalediPrivate), "The balance");
        }),
        It("Unknown quotes answer 404", async bank => (await bank.Post($"/fx/quotes/{Guid.NewGuid()}/accept", null)).MustBe(404)),
        It("Bad requests answer 400", async bank =>
        {
            (await bank.Post("/fx/quotes", new { currency = "XYZ", randAmount = 100 })).MustBe(400, "Treasury does not trade XYZ");
            (await bank.Post("/fx/quotes", new { currency = "USD", randAmount = 0 })).MustBe(400);
        }),
    ];

    private static List<BankTestCase> Investments() =>
    [
        It("The portfolio adds up", async bank =>
        {
            var reply = (await bank.Get("/investments")).MustBe(200);
            bank.Equal(6, reply.Items("holdings").Count, "The number of holdings");
            bank.Equal(200_736.00m, reply.Number("totalValue"), "totalValue");
            bank.Equal(174_439.00m, reply.Number("totalCost"), "totalCost");
            bank.Equal(26_297.00m, reply.Number("gain"), "gain");
        }),
        It("Each holding shows its price, value and gain", async bank =>
        {
            var reply = (await bank.Get("/investments")).MustBe(200);
            bank.Equal("KARO", reply.Text("holdings.0.symbol"), "symbol");
            bank.Equal(104.60m, reply.Number("holdings.0.price"), "price");
            bank.Equal(43_932.00m, reply.Number("holdings.0.value"), "value");
            bank.Equal(6_930.00m, reply.Number("holdings.0.gain"), "gain");
        }),
        It("Six prices take no longer than one", async bank =>
        {
            await bank.Get("/health", anonymous: true); // warm up
            var watch = System.Diagnostics.Stopwatch.StartNew();
            (await bank.Get("/investments")).MustBe(200);
            bank.True(watch.ElapsedMilliseconds < 520, $"It took {watch.ElapsedMilliseconds} ms. Six calls of 120 ms, one after the other, take at least 720. Start them together.");
        }),
        It("One suspended share does not blank the screen", async bank =>
        {
            bank.Systems.Market.Suspended.Add("GLDR");
            var reply = (await bank.Get("/investments")).MustBe(200, "Trading in GLDR is suspended");
            var gold = reply.Items("holdings").First(h => h.GetProperty("symbol").GetString() == "GLDR");
            bank.True(reply.At(gold, "available").ValueKind == JsonValueKind.False, "available should be false for GLDR.");
            bank.True(reply.At(gold, "price").ValueKind == JsonValueKind.Null, "price should be null for GLDR.");
            bank.Equal(159_456.00m, reply.Number("totalValue"), "totalValue without GLDR");
            bank.Equal(142_039.00m, reply.Number("totalCost"), "totalCost without GLDR");
        }),
        It("Everybody sees their own portfolio", async bank =>
            bank.Equal(1, (await bank.Get("/investments", Persona.Tariq)).MustBe(200).Items("holdings").Count, "The number of holdings Tariq has")),
    ];

    private static List<BankTestCase> Loans() =>
    [
        It("Naledi can afford R200 000 over four years", async bank =>
        {
            var reply = (await bank.Post("/loans/quote", new { amount = 200_000, termMonths = 48, netIncome = 68_500 })).MustBe(200);
            bank.Equal("Approved", reply.Text("decision"), "decision");
            bank.Equal(10.5m, reply.Number("rate"), "rate for a score of 712");
            bank.Equal(5_120.68m, reply.Number("instalment"), "instalment");
            bank.Equal(245_792.64m, reply.Number("totalRepayable"), "totalRepayable");
        }),
        It("The same maths says no to R150 000 over one year", async bank =>
        {
            var reply = (await bank.Post("/loans/quote", new { amount = 150_000, termMonths = 12, netIncome = 68_500 })).MustBe(200);
            bank.Equal("Declined", reply.Text("decision"), "decision. R13 222.29 plus R19 840 of obligations is more than 45% of R68 500, so the decision");
            bank.Equal("affordability", reply.Text("reason"), "reason");
        }),
        It("A weak credit record is declined", async bank =>
        {
            var reply = (await bank.Post("/loans/quote", new { amount = 20_000, termMonths = 24, netIncome = 90_000 }, Persona.Tariq)).MustBe(200);
            bank.Equal("Declined", reply.Text("decision"), "decision for a score of 588 with one default");
            bank.Equal("credit record", reply.Text("reason"), "reason");
        }),
        It("The bureau gets the ID number in the body, never the URL", async bank =>
        {
            (await bank.Post("/loans/quote", new { amount = 20_000, termMonths = 24, netIncome = 68_500 })).MustBe(200);
            var call = bank.Systems.CallsTo("credit-bureau").Single();
            var id = SouthAfricanId.Create(1988, 4, 12, 5047);
            bank.True(!call.Path.Contains(id), "The ID number is in the URL, where every log and proxy will see it.");
            bank.True(call.Body?.Contains(id) == true, "The bureau did not receive Naledi's ID number.");
        }),
        It("Out of range requests answer 400", async bank =>
        {
            (await bank.Post("/loans/quote", new { amount = 4_999, termMonths = 24, netIncome = 68_500 })).MustBe(400);
            (await bank.Post("/loans/quote", new { amount = 500_001, termMonths = 24, netIncome = 68_500 })).MustBe(400);
            (await bank.Post("/loans/quote", new { amount = 20_000, termMonths = 73, netIncome = 68_500 })).MustBe(400);
        }),
        It("No bureau, no decision", async bank =>
        {
            bank.Systems.FailNext("credit-bureau", 10);
            MustBeUnavailable(await bank.Post("/loans/quote", new { amount = 20_000, termMonths = 24, netIncome = 68_500 }), "The credit bureau");
        }),
    ];
}
