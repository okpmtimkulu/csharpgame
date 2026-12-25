using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace GoLive.Studio.Hosting;

/// <summary>
/// SQL Server ignores case when it searches text, unless it is told not to. SQLite's instr, which EF Core uses for
/// Contains, does not. Code that is right for SQL Server should also work here, so this replaces instr.
/// </summary>
internal sealed class SqlServerManners : DbConnectionInterceptor
{
    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData) => Teach(connection);

    public override Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        Teach(connection);
        return Task.CompletedTask;
    }

    private static void Teach(DbConnection connection)
    {
        if (connection is SqliteConnection sqlite)
            sqlite.CreateFunction("instr", (string? text, string? part) => text is null || part is null ? (long?)null : text.IndexOf(part, StringComparison.OrdinalIgnoreCase) + 1, isDeterministic: true);
    }
}
