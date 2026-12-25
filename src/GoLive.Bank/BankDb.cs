using Microsoft.EntityFrameworkCore;

namespace Kestrel.Bank;

/// <summary>The bank's database. The same model runs on SQLite (local play) and SQL Server / Azure SQL.</summary>
public class BankDb(DbContextOptions<BankDb> options) : DbContext(options)
{
    public DbSet<Client> Clients => Set<Client>();
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<Transaction> Transactions => Set<Transaction>();
    public DbSet<Beneficiary> Beneficiaries => Set<Beneficiary>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<Card> Cards => Set<Card>();
    public DbSet<Holding> Holdings => Set<Holding>();
    public DbSet<RewardEntry> Rewards => Set<RewardEntry>();

    protected override void ConfigureConventions(ModelConfigurationBuilder builder)
    {
        builder.Properties<decimal>().HavePrecision(19, 4);
        builder.Properties<string>().HaveMaxLength(200);
        builder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
    }

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Client>().HasIndex(c => c.CrmContactId).IsUnique();
        model.Entity<Account>(e =>
        {
            e.Property(a => a.Kind).HasConversion<string>();
            e.HasIndex(a => a.ClientId);
            e.HasIndex(a => a.Number).IsUnique();
        });
        model.Entity<Transaction>().HasIndex(t => new { t.AccountId, t.PostedAt });
        model.Entity<Beneficiary>().HasIndex(b => b.ClientId);
        model.Entity<Payment>(e =>
        {
            e.Property(p => p.Status).HasConversion<string>();
            // The database is the last line of defence against a double payment.
            e.HasIndex(p => new { p.ClientId, p.IdempotencyKey }).IsUnique();
        });
        model.Entity<Card>().HasIndex(c => c.ClientId);
        model.Entity<Holding>().HasIndex(h => h.ClientId);
        model.Entity<RewardEntry>().HasIndex(r => r.ClientId);

        // SQLite would store decimals as text, which breaks comparisons in hand-written SQL.
        if (Database.IsSqlite())
            foreach (var property in model.Model.GetEntityTypes().SelectMany(e => e.GetProperties()).Where(p => p.ClrType == typeof(decimal)))
                property.SetColumnType("NUMERIC");
    }

    private sealed class UtcDateTimeConverter() : Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<DateTime, DateTime>(
        v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
}
