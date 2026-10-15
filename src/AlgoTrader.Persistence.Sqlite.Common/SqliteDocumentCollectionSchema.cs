using AlgoTrader.HostV6;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

public static class SqliteDocumentCollectionSchema
{
    public static async Task InitializeAsync(string connection, CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS historical_documents (
              id TEXT PRIMARY KEY, provider TEXT NOT NULL, source_url TEXT NOT NULL,
              published_at TEXT NOT NULL, first_available_at TEXT NOT NULL,
              discovered_at TEXT NOT NULL, text TEXT NOT NULL, publisher TEXT NOT NULL,
              verified INTEGER NOT NULL DEFAULT 0);
            CREATE INDEX IF NOT EXISTS ix_historical_documents_available ON historical_documents(first_available_at);
            CREATE TABLE IF NOT EXISTS commoncrawl_captures (
              url TEXT NOT NULL, crawl TEXT NOT NULL, captured_at TEXT NOT NULL,
              digest TEXT NOT NULL, warc_file TEXT NOT NULL, offset INTEGER NOT NULL,
              length INTEGER NOT NULL, PRIMARY KEY(url,crawl,captured_at,digest));
            """;
        await command.ExecuteNonQueryAsync(cancellationToken);
        await SqliteDocumentSnapshotSchema.InitializeAsync(connection, cancellationToken);
        await HistoricalDocumentIntegritySchema.InitializeAsync(connection, cancellationToken);
    }
}
