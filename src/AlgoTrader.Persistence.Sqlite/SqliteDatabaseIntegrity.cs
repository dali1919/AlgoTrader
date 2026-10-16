using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

internal static class SqliteDatabaseIntegrity
{
    public static async Task VerifyExistingAsync(string connectionString, string scope, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var options = new SqliteConnectionStringBuilder(connectionString);
        if (!File.Exists(options.DataSource))
        {
            return;
        }

        // Permit SQLite's native crash rollback before reading. This is not logical repair:
        // no schema/business writes occur here, and a vanished file must never be recreated.
        options.Mode = SqliteOpenMode.ReadWrite;
        options.Pooling = false;
        await using var connection = new SqliteConnection(options.ToString());
        try
        {
            await connection.OpenAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA integrity_check";
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken)
                || reader.GetString(0) != "ok"
                || await reader.ReadAsync(cancellationToken))
            {
                throw Failure(scope);
            }
        }
        catch (SqliteException exception) when (exception.SqliteErrorCode is 11 or 26)
        {
            throw Failure(scope, exception);
        }
    }

    private static InvalidDataException Failure(string scope, Exception? cause = null) =>
        new($"SQLite integrity check failed for {scope}. Stop writers, preserve the original database and its journals, and rebuild into a new database from verified sources; no automatic repair was attempted.", cause);
}
