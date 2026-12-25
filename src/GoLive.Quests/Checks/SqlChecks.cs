using System.Globalization;
using GoLive.Studio.Sql;
using Microsoft.Data.Sqlite;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace GoLive.Quests.Checks;

/// <summary>Checks T-SQL by running it, and by looking at how it is built where the result alone cannot tell.</summary>
public static class SqlChecks
{
    public static CheckRun Run(string questId, string source)
    {
        var script = SqlLab.Parse(source);
        if (!script.IsValid) return new CheckRun(script.Issues, []);
        if (script.Statements.Count == 0) return CheckRun.Unreadable("There is no SQL here yet.", 1);
        return questId switch
        {
            "sql-statement" => Statement(script),
            "sql-schema" => Schema(script),
            "sql-index" => Index(script),
            _ => throw new ArgumentOutOfRangeException(nameof(questId), questId, "There are no SQL checks for this ticket."),
        };
    }

    private static SqliteConnection Open()
    {
        var connection = new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
        connection.Open();
        SqlLab.AddFunctions(connection);
        return connection;
    }

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static string Explain(SqliteException e)
    {
        var message = e.Message;
        var start = message.IndexOf('\'');
        return start > 0 ? $"The database said: {message[(start + 1)..].TrimEnd('.', '\'')}." : message;
    }

    // ---- The monthly statement ----

    private const string TransactionsTable = """
        CREATE TABLE Transactions (Id INTEGER PRIMARY KEY, AccountId INTEGER NOT NULL, PostedAt TEXT NOT NULL, Amount NUMERIC NOT NULL,
            Description TEXT NOT NULL, Category TEXT NOT NULL DEFAULT 'Other', Reference TEXT NOT NULL DEFAULT '')
        """;

    private sealed record Line(string PostedAt, string Description, decimal? In, decimal? Out, decimal Total);

    private static CheckRun Statement(SqlScript script)
    {
        var checks = new CheckList("Query");
        checks.Add("It is one SELECT statement", false,
            (script.Statements.Count > 1, $"There are {script.Statements.Count} statements. The app runs one."),
            (script.Statements[0] is not SelectStatement, "This is not a SELECT."),
            (script.Find<VariableReference>().Any(v => v.Name.ToLowerInvariant() is not ("@accountid" or "@from" or "@to")), "Only @AccountId, @From and @To have a value when the app runs this."));
        if (!checks.Passed) return new CheckRun([], checks.Outcomes);

        using var db = Open();
        Execute(db, TransactionsTable);
        // The ids are out of order on purpose: a payment can post after one that was created later.
        Execute(db, """
            INSERT INTO Transactions (Id, AccountId, PostedAt, Amount, Description) VALUES
                (1, 1, '2026-02-28 21:59:59', -50, 'Last month'),
                (2, 1, '2026-03-01 00:00:00', 48500, 'Salary, Fynbos Foods'),
                (9, 1, '2026-03-02 08:15:00', -62.50, 'Truth Coffee'),
                (4, 1, '2026-03-05 17:40:12', -1240.35, 'Woolworths'),
                (5, 1, '2026-03-05 17:40:12', -89.90, 'Checkers Sixty60'),
                (6, 2, '2026-03-06 10:00:00', 999, 'Somebody else'),
                (7, 1, '2026-03-20 12:00:00', 320, 'Refund, Takealot'),
                (8, 1, '2026-04-01 00:00:00', -15000, 'Rent, next month');
            """);
        Line[] expected =
        [
            new("2026-03-01 00:00:00", "Salary, Fynbos Foods", 48500, null, 48500),
            new("2026-03-02 08:15:00", "Truth Coffee", null, 62.50m, 48437.50m),
            new("2026-03-05 17:40:12", "Woolworths", null, 1240.35m, 47197.15m),
            new("2026-03-05 17:40:12", "Checkers Sixty60", null, 89.90m, 47107.25m),
            new("2026-03-20 12:00:00", "Refund, Takealot", 320, null, 47427.25m),
        ];

        QueryRun run;
        try
        {
            run = SqlLab.Query(db, script.Translate(), new Dictionary<string, object> { ["@AccountId"] = 1, ["@From"] = new DateTime(2026, 3, 1), ["@To"] = new DateTime(2026, 4, 1) });
        }
        catch (SqliteException e)
        {
            checks.Add("The query runs", Explain(e));
            return new CheckRun([], checks.Outcomes);
        }
        checks.Add("The query runs", null);

        string[] columns = ["PostedAt", "Description", "MoneyIn", "MoneyOut", "RunningTotal"];
        var missing = columns.Where(c => !run.Columns.Contains(c, StringComparer.OrdinalIgnoreCase)).ToList();
        checks.Add("It returns the five columns, in order", false,
            (script.Find<SelectStarExpression>().Count > 0, "SELECT * returns whatever the table has today. Name the columns, so a new one cannot break the app."),
            (missing.Count > 0, $"Missing: {string.Join(", ", missing)}. Name a calculated column with AS."),
            (!run.Columns.SequenceEqual(columns, StringComparer.OrdinalIgnoreCase), $"The columns are {string.Join(", ", run.Columns)}. Expected {string.Join(", ", columns)}."));

        var descriptions = Column("Description").Select(v => v as string ?? "").ToList();
        checks.Add("Only this account's transactions", false, (descriptions.Contains("Somebody else"), "Account 2 has shown up on account 1's statement."));
        checks.Add("@From is included, @To is not", false,
            (descriptions.Contains("Last month"), "A transaction from before @From is on the statement."),
            (!descriptions.Contains("Salary, Fynbos Foods"), "The salary landed at midnight, exactly on @From, and it is missing. Use >=."),
            (descriptions.Contains("Rent, next month"), "A payment exactly on @To is included, so it would appear on two statements. Use < and not <= or BETWEEN."),
            (run.Rows.Count != expected.Length, $"Expected {expected.Length} rows and got {run.Rows.Count}."));

        var times = Column("PostedAt").Select(v => v as string ?? "").ToList();
        checks.Add("Oldest first", false,
            (script.Statements[0] is SelectStatement { QueryExpression.OrderByClause: null }, "There is no ORDER BY at the end. Without one, the database may return rows in any order it likes."),
            (!times.SequenceEqual(times.Order(StringComparer.Ordinal)), "The rows are not in date order."));

        if (missing.Count == 0)
        {
            var actual = run.Rows.Select(r => new Line(Text(r, "PostedAt"), Text(r, "Description"), Number(r, "MoneyIn"), Number(r, "MoneyOut"), Number(r, "RunningTotal") ?? 0)).ToList();
            var pairs = expected.Select(e => (Expected: e, Actual: actual.Find(a => a.Description == e.Description))).ToList();
            var wrongMoney = pairs.Find(p => p.Actual is { } a && (a.In != p.Expected.In || a.Out != p.Expected.Out));
            checks.Add("Money in and money out are split", wrongMoney.Actual is { } m
                ? $"'{m.Description}' shows in: {Show(m.In)}, out: {Show(m.Out)}. Expected in: {Show(wrongMoney.Expected.In)}, out: {Show(wrongMoney.Expected.Out)}."
                : pairs.Exists(p => p.Actual is null) ? "Some transactions are missing." : null);

            var ties = actual.Where(a => a.PostedAt == "2026-03-05 17:40:12").ToList();
            var wrongTotal = pairs.Find(p => p.Actual is { } a && a.PostedAt != "2026-03-05 17:40:12" && a.Total != p.Expected.Total);
            checks.Add("The running total adds up", wrongTotal.Actual is { } t
                ? $"After '{t.Description}' the total should be {Show(wrongTotal.Expected.Total)}, and it is {Show(t.Total)}."
                : script.Find<OverClause>().Count == 0 ? "Use a window function: SUM(Amount) OVER (ORDER BY ...)." : null);

            var step = ties.Count == 2 && ties[0].Total != ties[1].Total && ties[1].Total == 47107.25m;
            checks.Add("Two payments in the same second each get their own total", step ? null
                : ties.Count == 2 && ties[0].Total == ties[1].Total
                    ? $"Woolworths and Checkers posted in the same second, and both show {Show(ties[0].Total)}. By default the window treats ties as one step. Add Id to its ORDER BY."
                    : "The rows and the running total use a different order for ties. Order both by PostedAt, Id.");
        }
        return new CheckRun([], checks.Outcomes) { Query = run };

        IEnumerable<object?> Column(string name) => IndexOf(name) is var i and >= 0 ? run.Rows.Select(r => r[i]) : [];
        int IndexOf(string name) => run.Columns.ToList().FindIndex(c => c.Equals(name, StringComparison.OrdinalIgnoreCase));
        string Text(IReadOnlyList<object?> row, string name) => row[IndexOf(name)]?.ToString() ?? "";
        decimal? Number(IReadOnlyList<object?> row, string name) => row[IndexOf(name)] is { } v && v is not string ? Math.Round(Convert.ToDecimal(v, CultureInfo.InvariantCulture), 4) : null;
    }

    private static string Show(decimal? value) => value is { } v ? v.ToString("0.00", CultureInfo.InvariantCulture) : "NULL";

    // ---- The standing orders table ----

    private static CheckRun Schema(SqlScript script)
    {
        var checks = new CheckList("Table");
        var table = script.Statements.OfType<CreateTableStatement>().FirstOrDefault(t => t.SchemaObjectName.BaseIdentifier.Value.Equals("StandingOrders", StringComparison.OrdinalIgnoreCase));
        var indexes = script.Statements.OfType<CreateIndexStatement>().ToList();
        checks.Add("It creates dbo.StandingOrders", false,
            (table is null, "There is no CREATE TABLE dbo.StandingOrders."),
            (script.Statements.Any(s => s is not (CreateTableStatement or CreateIndexStatement)), "Only CREATE TABLE and CREATE INDEX belong in this script."));
        if (!checks.Passed) return new CheckRun([], checks.Outcomes);

        using var db = Open();
        Execute(db, "CREATE TABLE Accounts (Id INTEGER PRIMARY KEY); CREATE TABLE Beneficiaries (Id INTEGER PRIMARY KEY); INSERT INTO Accounts VALUES (1); INSERT INTO Beneficiaries VALUES (1);");
        try
        {
            for (var i = 0; i < script.Statements.Count; i++) Execute(db, script.Translate(i));
        }
        catch (SqliteException e)
        {
            checks.Add("The script runs", Explain(e));
            return new CheckRun([], checks.Outcomes);
        }

        var definition = table!.Definition;
        string[] required = ["Id", "AccountId", "BeneficiaryId", "Amount", "DayOfMonth", "NextRunOn", "IsActive"];
        var absent = required.Where(name => Find(name) is null).ToList();
        checks.Add("The script runs, and every column is there", absent.Count > 0 ? $"Missing: {string.Join(", ", absent)}." : null);
        if (!checks.Passed) return new CheckRun([], checks.Outcomes);

        checks.Add("Id numbers itself and is the primary key", false,
            (Find("Id")!.IdentityOptions is null, "Id needs IDENTITY(1,1), or every insert has to invent a number."),
            (!HasPrimaryKey(), "There is no PRIMARY KEY on Id."));

        var baseline = new Dictionary<string, string> { ["AccountId"] = "1", ["BeneficiaryId"] = "1", ["Amount"] = "250", ["DayOfMonth"] = "15", ["NextRunOn"] = "'2026-04-15'" };
        var valid = Try(baseline);
        checks.Add("A sensible standing order is accepted", valid is null ? null : $"A normal row was refused. {valid}");
        if (valid is not null) return new CheckRun([], checks.Outcomes);

        checks.Add("Both accounts and beneficiaries must exist", Refuses("AccountId", "999", "account 999, which does not exist") ?? Refuses("BeneficiaryId", "999", "beneficiary 999, which does not exist"));
        checks.Add("Nothing important can be left out",
            new[] { "AccountId", "BeneficiaryId", "Amount", "DayOfMonth", "NextRunOn", "IsActive" }.Select(c => Refuses(c, "NULL", $"NULL for {c}")).FirstOrDefault(r => r is not null));
        checks.Add("Amount is exact, and more than zero",
            TypeOf("Amount") is not (SqlDataTypeOption.Decimal or SqlDataTypeOption.Numeric) ? $"Amount is {Name("Amount")}. Money needs an exact type: DECIMAL(19,4)."
            : Refuses("Amount", "0", "an amount of 0") ?? Refuses("Amount", "-100", "a negative amount"));
        checks.Add("DayOfMonth is between 1 and 28", Refuses("DayOfMonth", "0", "day 0") ?? Refuses("DayOfMonth", "29", "day 29") ?? Accepts("DayOfMonth", "1") ?? Accepts("DayOfMonth", "28"));
        checks.Add("NextRunOn is a real date",
            TypeOf("NextRunOn") is SqlDataTypeOption.Date ? null : $"NextRunOn is {Name("NextRunOn")}. Use DATE, so the database can compare dates and refuses 'next Tuesday'.");
        checks.Add("A new order is active unless told otherwise",
            TypeOf("IsActive") is not SqlDataTypeOption.Bit ? $"IsActive is {Name("IsActive")}. A yes or no is a BIT."
            : Scalar("SELECT IsActive FROM StandingOrders LIMIT 1") is 1L ? null : "A row that does not mention IsActive did not get 1. Add DEFAULT 1.");

        var unnamed = definition.TableConstraints.Concat(definition.ColumnDefinitions.SelectMany(c => c.Constraints)).Concat(definition.ColumnDefinitions.Select(c => c.DefaultConstraint).OfType<ConstraintDefinition>())
            .Where(c => c is not NullableConstraintDefinition && c.ConstraintIdentifier is null).ToList();
        checks.Add("Constraints have names", unnamed.Count > 0 ? $"{unnamed.Count} constraint{(unnamed.Count == 1 ? " has" : "s have")} no name (first on line {unnamed[0].StartLine}). SQL Server will make one up, and it is different in every environment." : null, bonus: true);
        checks.Add("The nightly job has an index on NextRunOn",
            indexes.Any(i => FirstColumn(i) == "nextrunon") || indexes.Any(i => FirstColumn(i) == "isactive" && i.Columns.Count > 1 && i.Columns[1].Column.MultiPartIdentifier.Identifiers[^1].Value.Equals("NextRunOn", StringComparison.OrdinalIgnoreCase))
            || definition.Indexes.Any(i => i.Columns.Count > 0 && i.Columns[0].Column.MultiPartIdentifier.Identifiers[^1].Value.Equals("NextRunOn", StringComparison.OrdinalIgnoreCase))
                ? null : "Without an index that starts with NextRunOn, the job reads every standing order the bank has ever had.", bonus: true);
        return new CheckRun([], checks.Outcomes);

        static string FirstColumn(CreateIndexStatement i) => i.Columns[0].Column.MultiPartIdentifier.Identifiers[^1].Value.ToLowerInvariant();
        ColumnDefinition? Find(string name) => definition.ColumnDefinitions.FirstOrDefault(c => c.ColumnIdentifier.Value.Equals(name, StringComparison.OrdinalIgnoreCase));
        SqlDataTypeOption? TypeOf(string name) => (Find(name)!.DataType as SqlDataTypeReference)?.SqlDataTypeOption;
        string Name(string name) => TypeOf(name)?.ToString().ToUpperInvariant() ?? "something else";
        bool HasPrimaryKey() => definition.TableConstraints.Concat(Find("Id")!.Constraints).OfType<UniqueConstraintDefinition>()
            .Any(u => u.IsPrimaryKey && (u.Columns.Count == 0 || (u.Columns.Count == 1 && u.Columns[0].Column.MultiPartIdentifier.Identifiers[^1].Value.Equals("Id", StringComparison.OrdinalIgnoreCase))));

        string? Try(Dictionary<string, string> values)
        {
            try { Execute(db, $"INSERT INTO StandingOrders ({string.Join(", ", values.Keys)}) VALUES ({string.Join(", ", values.Values)})"); return null; }
            catch (SqliteException e) { return Explain(e); }
        }
        string? Refuses(string column, string value, string what) => Try(new(baseline) { [column] = value }) is null ? $"The table accepted {what}." : null;
        string? Accepts(string column, string value) => Try(new(baseline) { [column] = value }) is { } problem ? $"{column} {value} should be fine. {problem}" : null;
        object? Scalar(string sql) { using var command = db.CreateCommand(); command.CommandText = sql; return command.ExecuteScalar(); }
    }

    // ---- The missing index ----

    /// <summary>The query behind the transactions screen.</summary>
    private const string SlowQuery = "SELECT PostedAt, Description, Amount FROM Transactions WHERE AccountId = @AccountId AND PostedAt >= @From ORDER BY PostedAt DESC LIMIT 50";
    private static readonly Dictionary<string, object> SlowParameters = new() { ["@AccountId"] = 7, ["@From"] = new DateTime(2025, 6, 1) };
    private static readonly Lock BigTableGate = new();
    private static readonly Lazy<(SqliteConnection Connection, QueryRun Baseline)> BigTable = new(() =>
    {
        var db = Open();
        Execute(db, TransactionsTable);
        // 200 000 rows. One transaction in eight belongs to the busy business account.
        Execute(db, """
            WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 200000)
            INSERT INTO Transactions (Id, AccountId, PostedAt, Amount, Description, Category)
            SELECT i, CASE WHEN i % 8 = 0 THEN 7 ELSE 10 + i * 7919 % 900 END,
                   datetime('2024-01-01', '+' || (i * 104729 % 1100000) || ' minutes'),
                   (i * 31 % 90000) / 100.0 - 450, 'Card payment ' || (i * 31 % 977), 'Shopping'
            FROM n;
            """);
        return (db, SqlLab.Query(db, SlowQuery, SlowParameters, 5));
    });

    private static CheckRun Index(SqlScript script)
    {
        var checks = new CheckList("Plan");
        var index = script.Statements.OfType<CreateIndexStatement>().FirstOrDefault();
        checks.Add("One CREATE INDEX on dbo.Transactions", false,
            (index is null, "There is no CREATE INDEX statement."),
            (script.Statements.Count > 1, $"There are {script.Statements.Count} statements. One good index is enough."),
            (!string.Equals(index?.OnName.BaseIdentifier.Value, "Transactions", StringComparison.OrdinalIgnoreCase), "The slow query reads dbo.Transactions, so that is where the index belongs."));
        if (!checks.Passed) return new CheckRun([], checks.Outcomes);

        lock (BigTableGate)
        {
            var (db, baseline) = BigTable.Value;
            QueryRun run;
            Execute(db, "BEGIN");
            try
            {
                Execute(db, script.Translate());
                run = SqlLab.Query(db, SlowQuery, SlowParameters, 5);
            }
            catch (SqliteException e)
            {
                checks.Add("The index can be created", Explain(e));
                return new CheckRun([], checks.Outcomes);
            }
            finally { Execute(db, "ROLLBACK"); }

            var plan = string.Join("; ", run.Plan);
            var keys = index!.Columns.Select(c => c.Column.MultiPartIdentifier.Identifiers[^1].Value.ToLowerInvariant()).ToList();
            var included = index.IncludeColumns.Select(c => c.MultiPartIdentifier.Identifiers[^1].Value.ToLowerInvariant()).ToList();
            var seeksAccount = plan.Contains("AccountId=?", StringComparison.OrdinalIgnoreCase);
            checks.Add("The query seeks straight to the account", false,
                (plan.Contains("SCAN", StringComparison.Ordinal), $"The plan still says SCAN: it reads the whole table or the whole index. The first key column should be the one you compare with =."),
                (!seeksAccount, "It finds the right dates for every client in the bank, and then throws the others away. AccountId should come first."));
            // The embedded engine sorts included columns too. SQL Server does not, so look at the key itself as well.
            checks.Add("No sorting", plan.Contains("TEMP B-TREE", StringComparison.Ordinal) || included.Contains("postedat") ? "The rows come out in the wrong order and have to be sorted. Make PostedAt the second key column." : null);
            checks.Add("The index covers the query", plan.Contains("COVERING", StringComparison.Ordinal) ? null : "For every row it finds, the database still visits the table to get the other columns. Store them in the index with INCLUDE.");
            checks.Add("The work drops by at least 95%", run.Work * 20 <= baseline.Work ? null : $"The query took {baseline.Work:N0} steps before, and still takes {run.Work:N0}.");
            var extra = keys.Concat(included).Except(["accountid", "postedat", "description", "amount"]).ToList();
            checks.Add("Nothing in the index that the query does not need", true,
                (extra.Count > 0, $"The query never uses {string.Join(", ", extra)}. Each payment pays for writing it."),
                (keys.Count > 2, "Description and Amount do not need to be sorted. In INCLUDE they are stored once, and the search part of the index stays small."));
            return new CheckRun([], checks.Outcomes)
            {
                Query = run,
                Baseline = baseline,
                Facts =
                [
                    new Fact("Work", $"{run.Work:N0} steps", $"{baseline.Work:N0} steps"),
                    new Fact("Rows scanned", $"{run.ScannedRows:N0}", $"{baseline.ScannedRows:N0}"),
                    new Fact("Time", $"{run.Ms:0.00} ms", $"{baseline.Ms:0.0} ms"),
                ],
            };
        }
    }
}
