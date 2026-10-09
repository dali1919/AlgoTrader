using Microsoft.Data.Sqlite;

using AlgoTrader.Application;

namespace AlgoTrader.Infrastructure;
// Atomic reservation across workers and restarts. Counts attempted billable analyses,
// including failures, to avoid exceeding a configured monthly call ceiling.
public sealed class MonthlyDocumentQuota(string connectionString, DocumentFilterOptions options) : IMonthlyDocumentQuota
{
    public async Task InitializeAsync(CancellationToken ct)
    {
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(ct);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "CREATE TABLE IF NOT EXISTS document_analysis_quota(month TEXT PRIMARY KEY, reserved INTEGER NOT NULL CHECK(reserved >= 0))";
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<bool> TryReserveAsync(CancellationToken ct)
    {
        if (options.MaximumDocumentsPerMonth is < 1 or > 1000000)
        {
            throw new InvalidOperationException("Invalid monthly document quota");
        }

        var month = DateTimeOffset.UtcNow.ToString("yyyy-MM");
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(ct);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = """
        INSERT INTO document_analysis_quota(month,reserved) VALUES($month,1)
        ON CONFLICT(month) DO UPDATE SET reserved=reserved+1
        WHERE reserved < $max
        RETURNING reserved;
        """;
        cmd.Parameters.AddWithValue("$month", month);
        cmd.Parameters.AddWithValue("$max", options.MaximumDocumentsPerMonth);
        return await cmd.ExecuteScalarAsync(ct) != null;
    }

    public async Task<int> GetUsedAsync(CancellationToken ct)
    {
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(ct);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT reserved FROM document_analysis_quota WHERE month=$month";
        cmd.Parameters.AddWithValue("$month", DateTimeOffset.UtcNow.ToString("yyyy-MM"));
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct) ?? 0);
    }
}
