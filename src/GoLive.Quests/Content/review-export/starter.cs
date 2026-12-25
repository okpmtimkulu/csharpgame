public class StatementExport : IBankModule
{
    public void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/export", async (int accountId, string? search, BankDb db, CurrentClient me, IEmailSender email, CancellationToken ct) =>
        {
            try
            {
                var rows = await db.Transactions
                    .FromSqlRaw($"SELECT * FROM Transactions WHERE AccountId = {accountId} AND Description LIKE '%{search}%'")
                    .OrderBy(t => t.PostedAt)
                    .ToListAsync(ct);

                var csv = new StringBuilder("Date,Description,Amount\n");
                double total = 0;
                foreach (var row in rows)
                {
                    csv.AppendLine($"{row.PostedAt:yyyy-MM-dd},{Escape(row.Description)},{row.Amount}");
                    total += (double)row.Amount;
                }
                csv.AppendLine($"Total,,{total}");

                email.SendAsync(me.Email, "Your export is ready").Wait();
                return Results.Text(csv.ToString(), "text/csv");
            }
            catch (Exception)
            {
                return Results.Text("", "text/csv");
            }
        });
    }

    private static string Escape(string text) =>
        text.Contains(',') || text.Contains('"') ? $"\"{text.Replace("\"", "\"\"")}\"" : text;
}
