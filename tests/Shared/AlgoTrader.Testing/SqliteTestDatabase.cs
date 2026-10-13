using Microsoft.Data.Sqlite;

namespace AlgoTrader.Testing;

/// <summary>
/// Owns a unique SQLite file for one test and removes its database and WAL sidecars on disposal.
/// </summary>
public sealed class SqliteTestDatabase : IAsyncDisposable
{
    private SqliteTestDatabase(string databasePath)
    {
        DatabasePath = databasePath;
        ConnectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true,
            Pooling = false
        }.ToString();
    }

    public string DatabasePath { get; }

    public string ConnectionString { get; }

    public static SqliteTestDatabase Create(string suiteName = "Integration")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(suiteName);

        var directory = Path.Combine(Path.GetTempPath(), "AlgoTrader.Tests", suiteName);
        Directory.CreateDirectory(directory);

        var databasePath = Path.Combine(directory, $"{Guid.NewGuid():N}.db");
        return new SqliteTestDatabase(databasePath);
    }

    public async Task<SqliteConnection> OpenConnectionAsync(
        CancellationToken cancellationToken = default)
    {
        var connection = new SqliteConnection(ConnectionString);
        try
        {
            await connection.OpenAsync(cancellationToken);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    public ValueTask DisposeAsync()
    {
        SqliteConnection.ClearAllPools();

        foreach (var path in new[] { DatabasePath, DatabasePath + "-wal", DatabasePath + "-shm" })
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }

        return ValueTask.CompletedTask;
    }
}