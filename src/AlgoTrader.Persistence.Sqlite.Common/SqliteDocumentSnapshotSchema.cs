using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

public static class SqliteDocumentSnapshotSchema
{
    public static async Task InitializeAsync(string connection, CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS document_snapshots(
              id TEXT PRIMARY KEY,source_url TEXT NOT NULL,text TEXT NOT NULL,publisher TEXT NOT NULL,
              published_at TEXT NOT NULL,available_at TEXT NOT NULL,collected_at TEXT NOT NULL,
              availability_basis TEXT NOT NULL,content_hash TEXT NOT NULL,symbols_json TEXT NOT NULL,
              claims_json TEXT NOT NULL,kind TEXT NOT NULL);
            CREATE INDEX IF NOT EXISTS ix_snapshots_available ON document_snapshots(available_at);
            """;
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

}
