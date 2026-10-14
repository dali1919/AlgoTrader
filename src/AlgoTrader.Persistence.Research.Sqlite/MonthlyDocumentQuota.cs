using Microsoft.Data.Sqlite;

using AlgoTrader.Application;

namespace AlgoTrader.Infrastructure;

// Atomic reservation across workers and restarts. Counts attempted billable analyses,
// including failures, to avoid exceeding a configured monthly call ceiling.
public sealed class MonthlyDocumentQuota(string connectionString, DocumentFilterOptions options) : IMonthlyDocumentQuota
{
    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "CREATE TABLE IF NOT EXISTS document_analysis_quota(month TEXT PRIMARY KEY, reserved INTEGER NOT NULL CHECK(reserved >= 0))";
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<bool> TryReserveAsync(CancellationToken cancellationToken)
    {
        if (options.MaximumDocumentsPerMonth is < 1 or > 1000000)
        {
            throw new InvalidOperationException("Invalid monthly document quota");
        }

        var month = DateTimeOffset.UtcNow.ToString("yyyy-MM");
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
        INSERT INTO document_analysis_quota(month,reserved) VALUES($month,1)
        ON CONFLICT(month) DO UPDATE SET reserved=reserved+1
        WHERE reserved < $max
        RETURNING reserved;
        """;
        command.Parameters.AddWithValue("$month", month);
        command.Parameters.AddWithValue("$max", options.MaximumDocumentsPerMonth);
        return await command.ExecuteScalarAsync(cancellationToken) != null;
    }

    public async Task<int> GetUsedAsync(CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT reserved FROM document_analysis_quota WHERE month=$month";
        command.Parameters.AddWithValue("$month", DateTimeOffset.UtcNow.ToString("yyyy-MM"));
        return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken) ?? 0);
    }
}
