using Microsoft.EntityFrameworkCore;

namespace Kestrel.Bank;

/// <summary>The people and accounts the bank starts with. Deterministic, so tests can rely on it.</summary>
public static class SeedData
{
    public const int NalediId = 1;
    public const int TariqId = 2;

    public const int NalediPrivate = 1;
    public const int NalediSavings = 2;
    public const int NalediCredit = 3;
    public const int NalediHomeLoan = 4;
    public const int NalediBusiness = 5;
    public const int TariqPrivate = 6;

    public static readonly Guid NalediCrm = Guid.Parse("7c1b3f0e-2a54-4d8e-9f10-000000000001");
    public static readonly Guid TariqCrm = Guid.Parse("7c1b3f0e-2a54-4d8e-9f10-000000000002");

    /// <summary>Client ids from here up belong to the simulated public, not to story characters.</summary>
    public const int FirstCrowdClient = 100;
    public const int CrowdSize = 24;

    public static Guid CrowdCrm(int clientId) => Guid.Parse($"7c1b3f0e-2a54-4d8e-9f10-{clientId:D12}");

    public static async Task EnsureSeededAsync(BankDb db, DateTime nowUtc, CancellationToken ct = default)
    {
        if (await db.Clients.AnyAsync(ct)) return;

        // Explicit ids keep the story data predictable, so identity columns are bypassed for the inserts.
        db.Clients.AddRange(BuildClients(nowUtc));
        await SaveWithIdsAsync(db, "Clients", ct);
        db.Accounts.AddRange(BuildAccounts());
        await SaveWithIdsAsync(db, "Accounts", ct);

        db.Transactions.AddRange(BuildTransactions(nowUtc));
        await db.SaveChangesAsync(ct);

        db.Beneficiaries.AddRange(
            new Beneficiary { Id = 1, ClientId = NalediId, Name = "City of Cape Town", BankName = "Nedbank", BranchCode = "198765", AccountNumber = "1158667180" },
            new Beneficiary { Id = 2, ClientId = NalediId, Name = "Sipho Mabaso", BankName = "Capitec", BranchCode = "470010", AccountNumber = "1284459021" },
            new Beneficiary { Id = 3, ClientId = NalediId, Name = "Oak & Ash Joinery", BankName = "FNB", BranchCode = "250655", AccountNumber = "62817349905" },
            new Beneficiary { Id = 4, ClientId = TariqId, Name = "Rondebosch Tennis Club", BankName = "Standard Bank", BranchCode = "051001", AccountNumber = "071234567" });
        for (var i = 0; i < CrowdSize; i++)
            db.Beneficiaries.Add(new Beneficiary { Id = 100 + i, ClientId = FirstCrowdClient + i, Name = CrowdName((i + 7) % CrowdSize), BankName = "Capitec", BranchCode = "470010", AccountNumber = $"12{i:D2}44590{i:D2}" });
        await SaveWithIdsAsync(db, "Beneficiaries", ct);

        db.Cards.AddRange(
            new Card { Id = 1, ClientId = NalediId, AccountId = NalediPrivate, Nickname = "Everyday", Last4 = "4417", DailyLimit = 25_000m },
            new Card { Id = 2, ClientId = NalediId, AccountId = NalediCredit, Nickname = "Travel", Last4 = "9032", DailyLimit = 40_000m },
            new Card { Id = 3, ClientId = NalediId, AccountId = NalediPrivate, Nickname = "Subscriptions", Last4 = "1186", Kind = "Virtual", DailyLimit = 2_000m },
            new Card { Id = 4, ClientId = TariqId, AccountId = TariqPrivate, Nickname = "Main", Last4 = "7741", DailyLimit = 15_000m });
        await SaveWithIdsAsync(db, "Cards", ct);

        db.Holdings.AddRange(
            new Holding { Id = 1, ClientId = NalediId, Symbol = "KARO", Name = "Karoo Solar", Units = 420m, CostPrice = 88.10m },
            new Holding { Id = 2, ClientId = NalediId, Symbol = "TBLB", Name = "Table Bay Shipping", Units = 150m, CostPrice = 212.00m },
            new Holding { Id = 3, ClientId = NalediId, Symbol = "FYNB", Name = "Fynbos Foods", Units = 900m, CostPrice = 31.75m },
            new Holding { Id = 4, ClientId = NalediId, Symbol = "GLDR", Name = "Reef Gold", Units = 60m, CostPrice = 540.00m },
            new Holding { Id = 5, ClientId = NalediId, Symbol = "WTRB", Name = "Waterberg Rail", Units = 310m, CostPrice = 74.20m },
            new Holding { Id = 6, ClientId = NalediId, Symbol = "PRTA", Name = "Protea Property Fund", Units = 1200m, CostPrice = 18.05m },
            new Holding { Id = 7, ClientId = TariqId, Symbol = "KARO", Name = "Karoo Solar", Units = 10m, CostPrice = 90.00m });
        await SaveWithIdsAsync(db, "Holdings", ct);
    }

    private static async Task SaveWithIdsAsync(BankDb db, string table, CancellationToken ct)
    {
        if (!db.Database.IsSqlServer())
        {
            await db.SaveChangesAsync(ct);
            return;
        }

        // Table names come from the fixed list above, never from input.
        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
#pragma warning disable EF1002
            await db.Database.ExecuteSqlRawAsync($"SET IDENTITY_INSERT dbo.[{table}] ON", ct);
            await db.SaveChangesAsync(ct);
            await db.Database.ExecuteSqlRawAsync($"SET IDENTITY_INSERT dbo.[{table}] OFF", ct);
#pragma warning restore EF1002
            await tx.CommitAsync(ct);
        });
    }

    private static IEnumerable<Client> BuildClients(DateTime now)
    {
        yield return new Client { Id = NalediId, CrmContactId = NalediCrm, FullName = "Naledi Dlamini", Email = "naledi@fynbosfoods.example", IdNumber = SouthAfricanId.Create(1988, 4, 12, 5047), CreatedAt = now.AddYears(-6) };
        yield return new Client { Id = TariqId, CrmContactId = TariqCrm, FullName = "Tariq Naidoo", Email = "tariq@naidoo.example", IdNumber = SouthAfricanId.Create(1991, 7, 23, 5123), CreatedAt = now.AddYears(-3) };
        for (var i = 0; i < CrowdSize; i++)
        {
            var id = FirstCrowdClient + i;
            yield return new Client
            {
                Id = id,
                CrmContactId = CrowdCrm(id),
                FullName = CrowdName(i),
                Email = $"client{id}@kestrel.example",
                IdNumber = SouthAfricanId.Create(1960 + (i * 7 % 42), 1 + (i * 5 % 12), 1 + (i * 11 % 28), 1000 + i * 337),
                CreatedAt = now.AddDays(-30 * (i + 1)),
            };
        }
    }

    public static string CrowdName(int i)
    {
        string[] first = ["Ayanda", "Pieter", "Zanele", "Imraan", "Chloe", "Bongani", "Leila", "Ruan", "Nomsa", "David", "Kavitha", "Thabo"];
        string[] last = ["Khumalo", "van Wyk", "Pillay", "Molefe", "Jacobs", "Botha", "Mkhize", "Adams", "Venter", "Sithole", "Meyer", "Govender", "Radebe"];
        return $"{first[i % first.Length]} {last[(i * 5 + 3) % last.Length]}";
    }

    private static IEnumerable<Account> BuildAccounts()
    {
        yield return new Account { Id = NalediPrivate, ClientId = NalediId, Number = "10012904821", Name = "Private Bank Account", Kind = AccountKind.PrivateBank, Balance = 84_310.55m, OverdraftLimit = 50_000m };
        yield return new Account { Id = NalediSavings, ClientId = NalediId, Number = "10012904839", Name = "PrimeSaver", Kind = AccountKind.Savings, Balance = 312_000.00m };
        yield return new Account { Id = NalediCredit, ClientId = NalediId, Number = "10012904847", Name = "Credit Card", Kind = AccountKind.CreditCard, Balance = -18_422.90m, OverdraftLimit = 120_000m };
        yield return new Account { Id = NalediHomeLoan, ClientId = NalediId, Number = "10012904855", Name = "Home Loan", Kind = AccountKind.HomeLoan, Balance = -1_845_200.00m, OverdraftLimit = 1_900_000m };
        yield return new Account { Id = NalediBusiness, ClientId = NalediId, Number = "10077310064", Name = "Fynbos Foods (Pty) Ltd", Kind = AccountKind.Business, Balance = 1_260_750.00m };
        yield return new Account { Id = TariqPrivate, ClientId = TariqId, Number = "10012911206", Name = "Private Bank Account", Kind = AccountKind.PrivateBank, Balance = 45_120.00m, OverdraftLimit = 20_000m };
        for (var i = 0; i < CrowdSize; i++)
        {
            var client = FirstCrowdClient + i;
            yield return new Account { Id = 200 + i * 2, ClientId = client, Number = $"1002{client:D7}", Name = "Private Bank Account", Kind = AccountKind.PrivateBank, Balance = 20_000m + i * 3_150m, OverdraftLimit = 25_000m };
            yield return new Account { Id = 201 + i * 2, ClientId = client, Number = $"1003{client:D7}", Name = "PrimeSaver", Kind = AccountKind.Savings, Balance = 60_000m + i * 7_900m };
        }
    }

    private static List<Transaction> BuildTransactions(DateTime now)
    {
        (string Description, string Category, decimal Amount)[] habits =
        [
            ("Woolworths Food, Gardens", "Groceries", -842.35m),
            ("Truth Coffee", "Eating out", -96.00m),
            ("Engen Orange Street", "Transport", -1_050.00m),
            ("Checkers Sixty60", "Groceries", -417.80m),
            ("Uber trip", "Transport", -138.50m),
            ("Showmax", "Subscriptions", -99.00m),
            ("Kloof Street House", "Eating out", -1_240.00m),
            ("Dis-Chem Pharmacy", "Health", -312.45m),
            ("Exclusive Books", "Shopping", -455.00m),
            ("City of Cape Town rates", "Home", -2_318.77m),
            ("Vodacom contract", "Subscriptions", -749.00m),
            ("Newlands Spring brewery tour", "Entertainment", -380.00m),
        ];

        var list = new List<Transaction>();
        for (var i = 0; i < 64; i++)
        {
            var habit = habits[i * 7 % habits.Length];
            var wobble = 1m + (i % 5 - 2) * 0.03m;
            list.Add(new Transaction
            {
                AccountId = NalediPrivate,
                PostedAt = now.AddHours(-31 * i - 3),
                Amount = decimal.Round(habit.Amount * wobble, 2),
                Description = habit.Description,
                Category = habit.Category,
                Reference = $"POS{10_000 + i}",
            });
        }

        for (var month = 0; month < 3; month++)
        {
            list.Add(new Transaction { AccountId = NalediPrivate, PostedAt = now.AddMonths(-month).AddDays(-2), Amount = 68_500m, Description = "Salary, Fynbos Foods", Category = "Income", Reference = "SALARY" });
            list.Add(new Transaction { AccountId = NalediSavings, PostedAt = now.AddMonths(-month).AddDays(-1), Amount = 8_000m, Description = "Monthly savings", Category = "Transfer", Reference = "SAVE" });
            list.Add(new Transaction { AccountId = NalediHomeLoan, PostedAt = now.AddMonths(-month).AddDays(-1), Amount = 19_840m, Description = "Bond repayment", Category = "Home", Reference = "BOND" });
            list.Add(new Transaction { AccountId = NalediBusiness, PostedAt = now.AddMonths(-month).AddDays(-4), Amount = 214_000m, Description = "Pick n Pay supplier payment", Category = "Income", Reference = $"PNP{month}" });
        }

        for (var i = 0; i < 9; i++)
            list.Add(new Transaction { AccountId = NalediCredit, PostedAt = now.AddDays(-3 * i - 1), Amount = -(620m + i * 212.10m), Description = i % 2 == 0 ? "FlySafair" : "Takealot", Category = i % 2 == 0 ? "Travel" : "Shopping", Reference = $"CC{i}" });

        for (var i = 0; i < 12; i++)
            list.Add(new Transaction { AccountId = TariqPrivate, PostedAt = now.AddDays(-2 * i - 1), Amount = -(150m + i * 41m), Description = "Virgin Active", Category = "Health", Reference = $"T{i}" });

        for (var c = 0; c < CrowdSize; c++)
            for (var i = 0; i < 6; i++)
            {
                var habit = habits[(c + i * 5) % habits.Length];
                list.Add(new Transaction { AccountId = 200 + c * 2, PostedAt = now.AddDays(-i * 2).AddMinutes(-c * 13), Amount = habit.Amount, Description = habit.Description, Category = habit.Category, Reference = $"C{c}-{i}" });
            }

        return list;
    }
}

/// <summary>South African ID numbers: YYMMDD, a sequence, citizenship, a filler and a Luhn check digit.</summary>
public static class SouthAfricanId
{
    public static string Create(int year, int month, int day, int sequence)
    {
        var body = $"{year % 100:D2}{month:D2}{day:D2}{sequence % 10_000:D4}08";
        for (var check = 0; check <= 9; check++)
            if (IsValid(body + check)) return body + check;
        throw new InvalidOperationException("Every 12-digit body has exactly one check digit.");
    }

    /// <summary>True when the value is 13 digits, holds a real date and passes the Luhn check.</summary>
    public static bool IsValid(string? id)
    {
        if (id is not { Length: 13 } || !id.All(char.IsAsciiDigit)) return false;
        var month = int.Parse(id.AsSpan(2, 2));
        var day = int.Parse(id.AsSpan(4, 2));
        if (month is < 1 or > 12 || day is < 1 or > 31) return false;

        var sum = 0;
        for (var i = 0; i < id.Length; i++)
        {
            var digit = id[id.Length - 1 - i] - '0';
            if (i % 2 == 1)
            {
                digit *= 2;
                if (digit > 9) digit -= 9;
            }
            sum += digit;
        }
        return sum % 10 == 0;
    }
}
