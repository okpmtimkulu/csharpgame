using System.Text.Json;
using GoLive.Studio.Hosting;
using GoLive.Studio.Testing;
using Kestrel.Bank;
using Microsoft.EntityFrameworkCore;
using static Kestrel.Bank.SeedData;

namespace GoLive.Quests.Checks;

public static partial class CSharpChecks
{
    private static List<BankTestCase> Health() =>
    [
        It("GET /health answers 200 without signing in", async bank => (await bank.Get("/health", anonymous: true)).MustBe(200)),
        It("It reports a healthy kestrel-bank", async bank =>
        {
            var reply = (await bank.Get("/health", anonymous: true)).MustBe(200);
            bank.Equal("Healthy", reply.Text("status"), "status");
            bank.Equal("kestrel-bank", reply.Text("service"), "service");
        }),
    ];

    private static List<BankTestCase> Accounts() =>
    [
        It("Naledi sees her five accounts in order", async bank =>
        {
            var items = (await bank.Get("/accounts")).MustBe(200).Items();
            bank.Equal(5, items.Count, "The number of accounts Naledi gets back");
            bank.Equal("1, 2, 3, 4, 5", string.Join(", ", items.Select(i => i.GetProperty("id").GetInt32())), "The account ids, in order,");
        }),
        It("Each account shows its name, number, kind, currency and balance", async bank =>
        {
            var reply = (await bank.Get("/accounts")).MustBe(200);
            var first = reply.Items().FirstOrDefault();
            bank.True(first.ValueKind == JsonValueKind.Object, "The list is empty.");
            bank.Equal("Private Bank Account", reply.At(first, "name").ToString(), "name");
            bank.Equal("10012904821", reply.At(first, "number").ToString(), "number");
            bank.Equal("PrivateBank", reply.At(first, "kind").ToString(), "kind");
            bank.Equal("ZAR", reply.At(first, "currency").ToString(), "currency");
            bank.Equal(84_310.55m, reply.At(first, "balance").GetDecimal(), "balance");
        }),
        It("available includes the overdraft", async bank =>
        {
            var reply = (await bank.Get("/accounts")).MustBe(200);
            bank.Equal(134_310.55m, reply.Number("0.available"), "available on the private bank account");
        }),
        It("Nobody sees another client's accounts", async bank =>
        {
            var naledi = (await bank.Get("/accounts")).MustBe(200);
            naledi.MustNotContain("10012911206", "Naledi can see Tariq's account.");
            var tariq = (await bank.Get("/accounts", Persona.Tariq)).MustBe(200);
            bank.Equal(1, tariq.Items().Count, "The number of accounts Tariq gets back");
        }),
        It("Without a token the answer is 401", async bank => (await bank.Get("/accounts", anonymous: true)).MustBe(401)),
        It("Internal fields stay internal", async bank =>
        {
            var reply = (await bank.Get("/accounts")).MustBe(200);
            reply.MustNotContain("clientId", "The response should not expose database fields.");
            reply.MustNotContain("overdraftLimit", "The response should not expose database fields.");
        }),
    ];

    private static List<BankTestCase> Transactions() =>
    [
        It("The newest transaction comes first", async bank =>
        {
            var reply = (await bank.Get($"/accounts/{NalediPrivate}/transactions")).MustBe(200);
            var dates = reply.Items("items").Select(i => reply.At(i, "postedAt").GetDateTime()).ToList();
            bank.Equal(20, dates.Count, "The number of items on the first page");
            bank.True(dates.SequenceEqual(dates.OrderDescending()), "The items are not sorted from newest to oldest.");
        }),
        It("Page 2 carries on where page 1 stopped", async bank =>
        {
            var one = (await bank.Get($"/accounts/{NalediPrivate}/transactions?page=1&pageSize=15")).MustBe(200);
            var two = (await bank.Get($"/accounts/{NalediPrivate}/transactions?page=2&pageSize=15")).MustBe(200);
            var ids = one.Items("items").Concat(two.Items("items")).Select(i => i.GetProperty("id").GetInt64()).ToList();
            bank.Equal(30, ids.Distinct().Count(), "The number of different transactions across two pages of 15");
        }),
        It("total, page and pageSize describe the result", async bank =>
        {
            var reply = (await bank.Get($"/accounts/{NalediPrivate}/transactions")).MustBe(200);
            bank.Equal(67m, reply.Number("total"), "total");
            bank.Equal(1m, reply.Number("page"), "page");
            bank.Equal(20m, reply.Number("pageSize"), "pageSize");
        }),
        It("search filters on the description", async bank =>
        {
            var reply = (await bank.Get($"/accounts/{NalediPrivate}/transactions?search=Coffee&pageSize=100")).MustBe(200);
            var items = reply.Items("items");
            bank.True(items.Count > 0, "Searching for \"Coffee\" found nothing.");
            bank.True(items.All(i => reply.At(i, "description").ToString().Contains("Coffee")), "Searching for \"Coffee\" also returned other transactions.");
            bank.Equal((decimal)items.Count, reply.Number("total"), "total for a search");
        }),
        It("Another client's account does not exist, as far as you know", async bank =>
            (await bank.Get($"/accounts/{TariqPrivate}/transactions")).MustBe(404)),
        It("pageSize never goes above 100", async bank =>
            bank.Equal(100m, (await bank.Get($"/accounts/{NalediPrivate}/transactions?pageSize=50000")).MustBe(200).Number("pageSize"), "pageSize when the caller asks for 50000")),
        It("The database does the paging", async bank =>
        {
            (await bank.Get($"/accounts/{NalediPrivate}/transactions")).MustBe(200);
            var query = bank.Telemetry.Sql.LastOrDefault(s => s.Contains("\"Transactions\"") && !s.Contains("COUNT(")) ?? "";
            bank.True(query.Contains("LIMIT"), "Every transaction was read from the database and cut down in memory. Put Skip and Take before ToListAsync.");
        }),
    ];

    private static object Transfer(int from, int to, decimal amount, string reference = "Payday") => new { fromAccountId = from, toAccountId = to, amount, reference };

    private static List<BankTestCase> Transfers() =>
    [
        It("R5 000 moves from one account to the other", async bank =>
        {
            var reply = (await bank.Post("/transfers", Transfer(NalediPrivate, NalediSavings, 5_000m))).MustBe(200);
            bank.Equal(79_310.55m, reply.Number("fromBalance"), "fromBalance");
            bank.Equal(317_000m, reply.Number("toBalance"), "toBalance");
            bank.Equal(79_310.55m, await bank.BalanceOf(NalediPrivate), "The source balance in the database");
            bank.Equal(317_000m, await bank.BalanceOf(NalediSavings), "The destination balance in the database");
        }),
        It("Both sides are recorded with the reference", async bank =>
        {
            (await bank.Post("/transfers", Transfer(NalediPrivate, NalediSavings, 250.50m, "Holiday fund"))).MustBe(200);
            var rows = await bank.Db(db => db.Transactions.Where(t => t.Reference == "Holiday fund").OrderBy(t => t.AccountId).ToListAsync());
            bank.Equal(2, rows.Count, "The number of transactions with the reference \"Holiday fund\"");
            bank.Equal(-250.50m, rows[0].Amount, "The amount on the source account");
            bank.Equal(250.50m, rows[1].Amount, "The amount on the destination account");
        }),
        It("A negative or zero amount answers 400", async bank =>
        {
            (await bank.Post("/transfers", Transfer(NalediPrivate, NalediSavings, -5_000m))).MustBe(400, "A negative transfer would pull money out of the other account");
            (await bank.Post("/transfers", Transfer(NalediPrivate, NalediSavings, 0m))).MustBe(400);
            bank.Equal(312_000m, await bank.BalanceOf(NalediSavings), "The savings balance after two rejected transfers");
        }),
        It("Half a cent answers 400", async bank => (await bank.Post("/transfers", Transfer(NalediPrivate, NalediSavings, 10.005m))).MustBe(400)),
        It("Transferring to the same account answers 400", async bank => (await bank.Post("/transfers", Transfer(NalediPrivate, NalediPrivate, 10m))).MustBe(400)),
        It("Another client's account answers 404, in both directions", async bank =>
        {
            (await bank.Post("/transfers", Transfer(TariqPrivate, NalediSavings, 10m))).MustBe(404, "Naledi tried to take money from Tariq");
            (await bank.Post("/transfers", Transfer(NalediPrivate, TariqPrivate, 10m))).MustBe(404);
            bank.Equal(45_120m, await bank.BalanceOf(TariqPrivate), "Tariq's balance");
        }),
        It("Too little money answers 422 and changes nothing", async bank =>
        {
            (await bank.Post("/transfers", Transfer(NalediPrivate, NalediSavings, 134_310.56m))).MustBe(422, "That is one cent more than balance plus overdraft");
            bank.Equal(84_310.55m, await bank.BalanceOf(NalediPrivate), "The source balance");
            (await bank.Post("/transfers", Transfer(NalediPrivate, NalediSavings, 134_310.55m))).MustBe(200, "The overdraft may be used to the last cent");
        }),
        It("The bank's total never changes", async bank =>
        {
            var before = await bank.Db(async db => (await db.Accounts.Select(a => a.Balance).ToListAsync()).Sum());
            foreach (var amount in new[] { 1m, 99.99m, 5_000m }) await bank.Post("/transfers", Transfer(NalediPrivate, NalediSavings, amount));
            var after = await bank.Db(async db => (await db.Accounts.Select(a => a.Balance).ToListAsync()).Sum());
            bank.Equal(before, after, "The sum of every balance in the bank");
        }),
    ];

    private static List<BankTestCase> Beneficiaries() =>
    [
        It("The list is Naledi's own, sorted by name", async bank =>
        {
            var reply = (await bank.Get("/beneficiaries")).MustBe(200);
            bank.Equal("City of Cape Town, Oak & Ash Joinery, Sipho Mabaso", string.Join(", ", reply.Items().Select(i => reply.At(i, "name").ToString())), "The names");
        }),
        It("Adding one answers 201 with a Location", async bank =>
        {
            var reply = (await bank.Post("/beneficiaries", new { name = "Mama Joy's Bakery", bankName = "Absa", branchCode = "632005", accountNumber = "4091234567" })).MustBe(201);
            var id = reply.At("id").GetInt32();
            bank.True(reply.Location?.EndsWith($"/beneficiaries/{id}") == true, $"The Location header should be /beneficiaries/{id}, but it is {reply.Location ?? "missing"}.");
            bank.Equal(4, (await bank.Get("/beneficiaries")).MustBe(200).Items().Count, "The number of beneficiaries after adding one");
        }),
        It("Every bad field is reported at once", async bank =>
        {
            var reply = (await bank.Post("/beneficiaries", new { name = "  ", bankName = "Absa", branchCode = "6320", accountNumber = "40-91" })).MustBe(400);
            foreach (var field in new[] { "name", "branchCode", "accountNumber" }) reply.At($"errors.{field}");
        }),
        It("Letters in an account number answer 400", async bank =>
            (await bank.Post("/beneficiaries", new { name = "Bad", bankName = "Absa", branchCode = "632005", accountNumber = "4091O34567" })).MustBe(400, "The account number contains the letter O")),
        It("The same account twice answers 409", async bank =>
            (await bank.Post("/beneficiaries", new { name = "Sipho again", bankName = "Capitec", branchCode = "470010", accountNumber = "1284459021" })).MustBe(409)),
        It("Two clients may save the same account", async bank =>
            (await bank.Post("/beneficiaries", new { name = "Sipho", bankName = "Capitec", branchCode = "470010", accountNumber = "1284459021" }, Persona.Tariq)).MustBe(201)),
        It("Delete answers 204, and 404 for someone else's", async bank =>
        {
            (await bank.Delete("/beneficiaries/4")).MustBe(404, "Beneficiary 4 belongs to Tariq");
            (await bank.Delete("/beneficiaries/2")).MustBe(204);
            (await bank.Delete("/beneficiaries/2")).MustBe(404, "It was already deleted");
            bank.Equal(1, await bank.Db(db => db.Beneficiaries.CountAsync(b => b.ClientId == TariqId)), "The number of beneficiaries Tariq has left");
        }),
    ];

    private static object Pay(decimal amount = 1_450m, int from = NalediPrivate, int to = 3, string rail = "eft") =>
        new { fromAccountId = from, beneficiaryId = to, amount, reference = "Bookshelf", rail };

    private static List<BankTestCase> Payments() =>
    [
        It("A payment reaches the hub, debits the account and answers 201", async bank =>
        {
            var reply = (await bank.Post("/payments", Pay(), idempotencyKey: "k1")).MustBe(201);
            reply.At("id");
            bank.Equal("Submitted", reply.Text("status"), "status");
            var sent = bank.Systems.Hub.Instructions;
            bank.Equal(1, sent.Count, "The number of instructions the hub received");
            bank.Equal(1_450m, sent[0].Amount, "The amount the hub received");
            bank.Equal("62817349905", sent[0].CreditorAccount, "The account the hub will pay");
            bank.Equal(82_860.55m, await bank.BalanceOf(NalediPrivate), "The balance afterwards");
            bank.Equal(1, await bank.Db(db => db.Transactions.CountAsync(t => t.Amount == -1_450m && t.AccountId == NalediPrivate)), "The number of transactions for the payment");
        }),
        It("The rail is passed on", async bank =>
        {
            (await bank.Post("/payments", Pay(rail: "instant"), idempotencyKey: "k1")).MustBe(201);
            bank.Equal("instant", bank.Systems.Hub.Instructions[0].Rail, "The rail the hub received");
        }),
        It("No Idempotency-Key answers 400", async bank =>
        {
            (await bank.Post("/payments", Pay())).MustBe(400);
            bank.Equal(0, bank.Systems.Hub.Instructions.Count, "The number of instructions the hub received");
        }),
        It("The same key twice pays once", async bank =>
        {
            var first = (await bank.Post("/payments", Pay(), idempotencyKey: "garage")).MustBe(201);
            var second = await bank.Post("/payments", Pay(), idempotencyKey: "garage");
            bank.True(second.Status is 200 or 201, $"The retry should succeed, but it answered {Reply.Describe(second.Status)}.");
            bank.Equal(first.Text("id"), second.Text("id"), "The id returned for the retry");
            bank.Equal(1, bank.Systems.Hub.Instructions.Count, "The number of instructions the hub received");
            bank.Equal(82_860.55m, await bank.BalanceOf(NalediPrivate), "The balance after paying and retrying");
        }),
        It("A new key is a new payment", async bank =>
        {
            (await bank.Post("/payments", Pay(100m), idempotencyKey: "a")).MustBe(201);
            (await bank.Post("/payments", Pay(100m), idempotencyKey: "b")).MustBe(201);
            bank.Equal(2, bank.Systems.Hub.Instructions.Count, "The number of instructions the hub received");
        }),
        It("Other people's accounts and beneficiaries answer 404", async bank =>
        {
            (await bank.Post("/payments", Pay(from: TariqPrivate), idempotencyKey: "a")).MustBe(404);
            (await bank.Post("/payments", Pay(to: 4), idempotencyKey: "b")).MustBe(404);
        }),
        It("Not enough money answers 422 and never reaches the hub", async bank =>
        {
            (await bank.Post("/payments", Pay(500_000m), idempotencyKey: "a")).MustBe(422);
            bank.Equal(0, bank.Systems.Hub.Instructions.Count, "The number of instructions the hub received");
        }),
        It("A negative amount answers 400", async bank => (await bank.Post("/payments", Pay(-10m), idempotencyKey: "a")).MustBe(400)),
        It("When the hub is down, no money leaves", async bank =>
        {
            bank.Systems.FailNext("payments-hub", 10);
            var reply = await bank.Post("/payments", Pay(), idempotencyKey: "a");
            bank.True(reply.Status is 502 or 503, $"The hub answered 503, so the client should get 502 or 503. They got {Reply.Describe(reply.Status)}.");
            bank.Equal(84_310.55m, await bank.BalanceOf(NalediPrivate), "The balance");
            bank.Equal(0, await bank.Db(db => db.Payments.CountAsync()), "The number of payments on record");
        }),
        It("GET /payments shows who was paid", async bank =>
        {
            (await bank.Post("/payments", Pay(), idempotencyKey: "a")).MustBe(201);
            var reply = (await bank.Get("/payments")).MustBe(200);
            bank.Equal("Oak & Ash Joinery", reply.Text("0.beneficiary"), "beneficiary");
            foreach (var field in new[] { "id", "amount", "reference", "rail", "status", "createdAt" }) reply.At($"0.{field}");
            bank.Equal(0, (await bank.Get("/payments", Persona.Tariq)).MustBe(200).Items().Count, "The number of payments Tariq sees");
        }),
    ];

    private static object Capture(decimal amount = 185_000m) => new { fromAccountId = NalediBusiness, beneficiaryId = 3, amount, reference = "Shop fitting" };

    private static List<BankTestCase> Approvals() =>
    [
        It("Capturing a payment answers 202 and moves nothing", async bank =>
        {
            var reply = (await bank.Post("/approvals", Capture())).MustBe(202);
            bank.Equal("PendingApproval", reply.Text("status"), "status");
            bank.Equal(1_260_750m, await bank.BalanceOf(NalediBusiness), "The business balance");
        }),
        It("The list shows who may approve", async bank =>
        {
            (await bank.Post("/approvals", Capture())).MustBe(202);
            var maker = (await bank.Get("/approvals")).MustBe(200);
            bank.Equal(1, maker.Items().Count, "The number of pending payments");
            bank.True(maker.At("0.canApprove").ValueKind == JsonValueKind.False, "Naledi captured this payment, so canApprove should be false for her.");
            var checker = (await bank.Get("/approvals", Persona.Sizwe)).MustBe(200);
            bank.True(checker.At("0.canApprove").ValueKind == JsonValueKind.True, "Sizwe did not capture this payment, so canApprove should be true for him.");
            bank.Equal("naledi", checker.Text("0.createdBy"), "createdBy");
        }),
        It("A colleague approves and the money moves", async bank =>
        {
            var id = (await bank.Post("/approvals", Capture())).MustBe(202).Text("id");
            var reply = (await bank.Post($"/approvals/{id}/approve", null, Persona.Sizwe)).MustBe(200);
            bank.Equal("Approved", reply.Text("status"), "status");
            bank.Equal(1_075_750m, await bank.BalanceOf(NalediBusiness), "The business balance after approval");
            bank.Equal(0, (await bank.Get("/approvals")).MustBe(200).Items().Count, "The number of payments still pending");
        }),
        It("Nobody approves their own payment", async bank =>
        {
            var id = (await bank.Post("/approvals", Capture())).MustBe(202).Text("id");
            (await bank.Post($"/approvals/{id}/approve", null)).MustBe(403, "Naledi captured this payment herself");
            bank.Equal(1_260_750m, await bank.BalanceOf(NalediBusiness), "The business balance");
        }),
        It("Rejecting moves nothing", async bank =>
        {
            var id = (await bank.Post("/approvals", Capture())).MustBe(202).Text("id");
            bank.Equal("Rejected", (await bank.Post($"/approvals/{id}/reject", null, Persona.Sizwe)).MustBe(200).Text("status"), "status");
            bank.Equal(1_260_750m, await bank.BalanceOf(NalediBusiness), "The business balance");
        }),
        It("A payment is decided once", async bank =>
        {
            var id = (await bank.Post("/approvals", Capture())).MustBe(202).Text("id");
            (await bank.Post($"/approvals/{id}/approve", null, Persona.Sizwe)).MustBe(200);
            (await bank.Post($"/approvals/{id}/approve", null, Persona.Sizwe)).MustBe(409, "It was already approved");
            bank.Equal(1_075_750m, await bank.BalanceOf(NalediBusiness), "The business balance after approving twice");
        }),
        It("Another client cannot see or decide it", async bank =>
        {
            var id = (await bank.Post("/approvals", Capture())).MustBe(202).Text("id");
            (await bank.Post($"/approvals/{id}/approve", null, Persona.Tariq)).MustBe(404);
            bank.Equal(0, (await bank.Get("/approvals", Persona.Tariq)).MustBe(200).Items().Count, "The number of pending payments Tariq sees");
        }),
    ];
}
