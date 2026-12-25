using System.Diagnostics;
using System.Globalization;
using GoLive.Studio.Compilation;
using GoLive.Studio.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.SqlServer.TransactSql.ScriptDom;
using SQLitePCL;

namespace GoLive.Studio.Sql;

/// <param name="Work">Virtual machine steps the engine took. A steadier measure of effort than milliseconds.</param>
/// <param name="ScannedRows">Rows the engine stepped over in full table scans.</param>
public sealed record QueryRun(IReadOnlyList<string> Columns, IReadOnlyList<IReadOnlyList<object?>> Rows, IReadOnlyList<string> Plan, double Ms, long Work, long ScannedRows);

public sealed class SqlScript
{
    public required string Source { get; init; }
    public required IReadOnlyList<TSqlStatement> Statements { get; init; }
    public required IReadOnlyList<CodeIssue> Issues { get; init; }
    public bool IsValid => Issues.Count == 0;

    public string Translate(int statement = 0) => TSqlTranslator.Translate(Statements[statement], Source);

    /// <summary>Every fragment of a type, anywhere in the script.</summary>
    public IReadOnlyList<T> Find<T>() where T : TSqlFragment
    {
        var finder = new Finder<T>();
        foreach (var statement in Statements) statement.Accept(finder);
        return finder.Found;
    }

    private sealed class Finder<T> : TSqlFragmentVisitor where T : TSqlFragment
    {
        public List<T> Found { get; } = [];
        public override void Visit(TSqlFragment fragment) { if (fragment is T match) Found.Add(match); }
    }
}

/// <summary>Parses T-SQL with Microsoft's parser and runs it on the embedded database engine.</summary>
public static class SqlLab
{
    public static SqlScript Parse(string source)
    {
        using var reader = new StringReader(source);
        var fragment = new TSql170Parser(initialQuotedIdentifiers: true).Parse(reader, out var errors);
        return new SqlScript
        {
            Source = source,
            Statements = fragment is TSqlScript script ? [.. script.Batches.SelectMany(b => b.Statements)] : [],
            Issues = [.. errors.Select(e => new CodeIssue("error", "compiler", $"SQL{e.Number}", e.Message, e.Line, e.Column, e.Line, e.Column + 1))],
        };
    }

    /// <summary>Adds the T-SQL functions SQLite does not have.</summary>
    public static void AddFunctions(SqliteConnection connection)
    {
        connection.CreateFunction("YEAR", (string? d) => Date(d)?.Year, isDeterministic: true);
        connection.CreateFunction("MONTH", (string? d) => Date(d)?.Month, isDeterministic: true);
        connection.CreateFunction("DAY", (string? d) => Date(d)?.Day, isDeterministic: true);
        connection.CreateFunction("EOMONTH", (string? d) => Date(d) is { } x ? Text(new DateTime(x.Year, x.Month, DateTime.DaysInMonth(x.Year, x.Month))) : null, isDeterministic: true);
        connection.CreateFunction("DATEFROMPARTS", (int y, int m, int d) => Text(new DateTime(y, m, d)), isDeterministic: true);
        connection.CreateFunction("GETUTCDATE", () => Text(DateTime.UtcNow));
        connection.CreateFunction("SYSUTCDATETIME", () => Text(DateTime.UtcNow));
        connection.CreateFunction("GETDATE", () => Text(DateTime.UtcNow));
        connection.CreateFunction("DATEADD", (string part, int n, string? d) => Date(d) is { } x ? Text(part switch
        {
            "year" or "yy" or "yyyy" => x.AddYears(n),
            "month" or "mm" or "m" => x.AddMonths(n),
            "day" or "dd" or "d" => x.AddDays(n),
            "hour" or "hh" => x.AddHours(n),
            "minute" or "mi" or "n" => x.AddMinutes(n),
            _ => throw new ArgumentException($"DATEADD does not support '{part}' here."),
        }) : null, isDeterministic: true);
        connection.CreateFunction("DATEDIFF", (string part, string? a, string? b) => Date(a) is { } x && Date(b) is { } y ? part switch
        {
            "year" or "yy" or "yyyy" => y.Year - x.Year,
            "month" or "mm" or "m" => (y.Year - x.Year) * 12 + y.Month - x.Month,
            "day" or "dd" or "d" => (int)(y.Date - x.Date).TotalDays,
            "hour" or "hh" => (int?)(y - x).TotalHours,
            _ => throw new ArgumentException($"DATEDIFF does not support '{part}' here."),
        } : null, isDeterministic: true);
    }

    private static DateTime? Date(string? text) =>
        DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var value) ? value : null;

    private static string Text(DateTime value) => value.ToString(value.TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd" : "yyyy-MM-dd HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture);

    public static QueryRun Query(SqliteConnection connection, string sql, IReadOnlyDictionary<string, object> parameters, int maxRows = 200)
    {
        var plan = new List<string>();
        using (var explain = Command(connection, "EXPLAIN QUERY PLAN " + sql, parameters))
        using (var reader = explain.ExecuteReader())
            while (reader.Read()) plan.Add(reader.GetString(3));

        var columns = new List<string>();
        var rows = new List<IReadOnlyList<object?>>();
        using (var command = Command(connection, sql, parameters))
        using (var reader = command.ExecuteReader())
        {
            for (var i = 0; i < reader.FieldCount; i++) columns.Add(reader.GetName(i));
            while (reader.Read() && rows.Count < maxRows)
                rows.Add([.. Enumerable.Range(0, reader.FieldCount).Select(i => reader.IsDBNull(i) ? null : reader.GetValue(i) is double d ? Math.Round((decimal)d, 4) : reader.GetValue(i))]);
        }

        var (ms, work, scanned) = Measure(connection, sql, parameters);
        return new QueryRun(columns, rows, plan, ms, work, scanned);
    }

    /// <summary>Turns the player's statement query into something the live bank can run, on SQL Server as written or on SQLite translated.</summary>
    public static StatementQuery ToStatement(string source)
    {
        var translated = Parse(source).Translate();
        return new StatementQuery(async (db, accountId, from, to, ct) =>
        {
            var connection = db.Database.GetDbConnection();
            await db.Database.OpenConnectionAsync(ct);
            try
            {
                if (connection is SqliteConnection sqlite) AddFunctions(sqlite);
                await using var command = connection.CreateCommand();
                command.CommandText = connection is SqliteConnection ? translated : source;
                foreach (var (name, value) in new (string, object)[] { ("@AccountId", accountId), ("@From", from), ("@To", to) })
                {
                    var parameter = command.CreateParameter();
                    (parameter.ParameterName, parameter.Value) = (name, value);
                    command.Parameters.Add(parameter);
                }

                var rows = new List<Dictionary<string, object?>>();
                await using var reader = await command.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    var row = new Dictionary<string, object?>();
                    for (var i = 0; i < reader.FieldCount; i++)
                    {
                        var column = System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName(reader.GetName(i));
                        row[column] = reader.IsDBNull(i) ? null
                            : column == "postedAt" ? DateTime.SpecifyKind(reader.GetDateTime(i), DateTimeKind.Utc)
                            : reader.GetValue(i) is double d ? Math.Round((decimal)d, 2) : reader.GetValue(i);
                    }
                    rows.Add(row);
                }
                return rows;
            }
            finally { await db.Database.CloseConnectionAsync(); }
        });
    }

    public static SqliteCommand Command(SqliteConnection connection, string sql, IReadOnlyDictionary<string, object> parameters)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
            if (sql.Contains(name, StringComparison.OrdinalIgnoreCase)) command.Parameters.AddWithValue(name, value);
        return command;
    }

    /// <summary>Runs the statement through the raw SQLite API, which keeps counters the ADO.NET provider does not expose.</summary>
    private static (double Ms, long Work, long Scanned) Measure(SqliteConnection connection, string sql, IReadOnlyDictionary<string, object> parameters)
    {
        const int FullScanStep = 1, VmStep = 4;
        if (raw.sqlite3_prepare_v2(connection.Handle!, sql, out var statement) != raw.SQLITE_OK) return (0, 0, 0);
        using (statement)
        {
            foreach (var (name, value) in parameters)
            {
                var index = raw.sqlite3_bind_parameter_index(statement, name);
                if (index == 0) continue;
                _ = value switch
                {
                    int i => raw.sqlite3_bind_int(statement, index, i),
                    DateTime d => raw.sqlite3_bind_text(statement, index, d.ToString("yyyy-MM-dd HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture)),
                    _ => raw.sqlite3_bind_text(statement, index, value.ToString()!),
                };
            }

            var watch = Stopwatch.StartNew();
            while (raw.sqlite3_step(statement) == raw.SQLITE_ROW) { }
            watch.Stop();
            return (watch.Elapsed.TotalMilliseconds, raw.sqlite3_stmt_status(statement, VmStep, 0), raw.sqlite3_stmt_status(statement, FullScanStep, 0));
        }
    }
}
