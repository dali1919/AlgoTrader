using AlgoTrader.Persistence;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

internal static class SqliteSpecialistIdentity
{
    internal static async Task VerifyAsync(string connection, PersistenceDomain domain, CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using var transaction = (SqliteTransaction)await db.BeginTransactionAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "CREATE TABLE IF NOT EXISTS specialist_database_identity(id INTEGER PRIMARY KEY CHECK(id=1),domain TEXT NOT NULL); INSERT INTO specialist_database_identity VALUES(1,$domain) ON CONFLICT(id) DO NOTHING";
        command.Parameters.AddWithValue("$domain", domain.ToString());
        await command.ExecuteNonQueryAsync(cancellationToken);
        command.CommandText = "SELECT domain FROM specialist_database_identity WHERE id=1";
        if (await command.ExecuteScalarAsync(cancellationToken) as string != domain.ToString())
        {
            throw new InvalidOperationException("This database already belongs to another specialist.");
        }
        await transaction.CommitAsync(cancellationToken);
    }
}
