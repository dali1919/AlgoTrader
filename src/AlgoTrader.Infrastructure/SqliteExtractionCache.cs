using Microsoft.Data.Sqlite;
using AlgoTrader.Application;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteExtractionCache(string connectionString) : IExtractionCache
{
    public async Task<string?> FindAsync(string cacheKey, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await InitializeAsync(connection, cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT json FROM extraction_cache WHERE cache_key=$key";
        command.Parameters.AddWithValue("$key", cacheKey);
        return await command.ExecuteScalarAsync(cancellationToken) as string;
    }

    public async Task SaveAsync(string cacheKey, string json, string modelVersion, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await InitializeAsync(connection, cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = "INSERT OR IGNORE INTO extraction_cache VALUES($key,$json,$version,$at)";
        command.Parameters.AddWithValue("$key", cacheKey);
        command.Parameters.AddWithValue("$json", json);
        command.Parameters.AddWithValue("$version", modelVersion);
        command.Parameters.AddWithValue("$at", DateTimeOffset.UtcNow.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task InitializeAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "CREATE TABLE IF NOT EXISTS extraction_cache(cache_key TEXT PRIMARY KEY,json TEXT NOT NULL,model_version TEXT NOT NULL,created_at TEXT NOT NULL)";
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
