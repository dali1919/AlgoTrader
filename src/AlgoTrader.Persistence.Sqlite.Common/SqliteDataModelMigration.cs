using AlgoTrader.DocumentProcessing;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

public static class SqliteDataModelMigration
{
    private const string InitializeLedgerSql = """
        CREATE TABLE IF NOT EXISTS data_model_migrations(
            component TEXT NOT NULL, version INTEGER NOT NULL CHECK(version > 0),
            checksum TEXT NOT NULL, applied_at TEXT NOT NULL, PRIMARY KEY(component, version));
        """;
    private const string ReadChecksumSql = "SELECT checksum FROM data_model_migrations WHERE component=$component AND version=$version;";
    private const string RecordMigrationSql = """
        INSERT INTO data_model_migrations(component, version, checksum, applied_at)
        VALUES($component, $version, $checksum, $applied);
        """;

    public static async Task ApplyAsync(string connectionString, string component, int version,
        string script, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(component);
        ArgumentException.ThrowIfNullOrWhiteSpace(script);
        if (version < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(version));
        }

        var options = new SqliteConnectionStringBuilder(connectionString) { ForeignKeys = true };
        await using var db = new SqliteConnection(options.ToString());
        await db.OpenAsync(cancellationToken);
        HistoricalDocumentResearchSql.RegisterTimestampFunctions(db);
        await using var transaction = (SqliteTransaction)await db.BeginTransactionAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = InitializeLedgerSql;
        await command.ExecuteNonQueryAsync(cancellationToken);
        command.CommandText = ReadChecksumSql;
        command.Parameters.AddWithValue("$component", component);
        command.Parameters.AddWithValue("$version", version);
        var existing = await command.ExecuteScalarAsync(cancellationToken) as string;
        var checksum = ContentFingerprint.ComputeSha256Hex(script);
        if (existing is not null)
        {
            if (existing != checksum)
            {
                throw new InvalidOperationException("Previously applied migration checksum has changed.");
            }

            await transaction.CommitAsync(cancellationToken);
            return;
        }

        command.Parameters.Clear();
        command.CommandText = script;
        await command.ExecuteNonQueryAsync(cancellationToken);
        command.CommandText = RecordMigrationSql;
        command.Parameters.AddWithValue("$component", component);
        command.Parameters.AddWithValue("$version", version);
        command.Parameters.AddWithValue("$checksum", checksum);
        command.Parameters.AddWithValue("$applied", DateTimeOffset.UtcNow.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
