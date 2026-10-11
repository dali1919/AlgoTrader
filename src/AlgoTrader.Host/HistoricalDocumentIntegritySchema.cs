using Microsoft.Data.Sqlite;

namespace AlgoTrader.HostV6;

internal static class HistoricalDocumentIntegritySchema
{
    private static readonly (string Name, string Definition)[] AdditionalColumns =
    [
        ("content_hash", "TEXT NOT NULL DEFAULT ''"),
        ("extraction_status", "TEXT NOT NULL DEFAULT 'legacy'"),
        ("document_type", "TEXT NOT NULL DEFAULT 'unknown'"),
        ("extractor_version", "TEXT NOT NULL DEFAULT 'legacy'"),
        ("retrieved_at", "TEXT NOT NULL DEFAULT ''"),
        ("parent_document_id", "TEXT NULL"),
        ("etag", "TEXT NULL"),
        ("last_modified", "TEXT NULL")
    ];

    public static async Task InitializeAsync(string connection, CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using var transaction = (SqliteTransaction)await db.BeginTransactionAsync(cancellationToken);

        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using (var inspect = db.CreateCommand())
        {
            inspect.Transaction = transaction;
            inspect.CommandText = "PRAGMA table_info(historical_documents);";
            await using var reader = await inspect.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                columns.Add(reader.GetString(1));
            }
        }

        if (columns.Count == 0)
        {
            throw new InvalidOperationException(
                "historical_documents must be initialized before its integrity migration.");
        }

        foreach (var (name, definition) in AdditionalColumns)
        {
            if (columns.Contains(name))
            {
                continue;
            }

            await using var alter = db.CreateCommand();
            alter.Transaction = transaction;
            alter.CommandText = $"ALTER TABLE historical_documents ADD COLUMN {name} {definition};";
            await alter.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var duplicates = db.CreateCommand())
        {
            duplicates.Transaction = transaction;
            duplicates.CommandText = """
                SELECT source_url, COUNT(*)
                FROM historical_documents
                WHERE provider = 'fed-rss'
                GROUP BY source_url
                HAVING COUNT(*) > 1
                LIMIT 1;
                """;
            await using var reader = await duplicates.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                throw new InvalidOperationException(
                    $"Duplicate Fed RSS source URL prevents integrity migration: {reader.GetString(0)}");
            }
        }

        await using (var schema = db.CreateCommand())
        {
            schema.Transaction = transaction;
            schema.CommandText = """
                CREATE UNIQUE INDEX IF NOT EXISTS ux_historical_documents_fed_url
                    ON historical_documents(source_url)
                    WHERE provider = 'fed-rss';

                CREATE INDEX IF NOT EXISTS ix_historical_documents_status
                    ON historical_documents(provider, extraction_status);

                CREATE INDEX IF NOT EXISTS ix_historical_documents_parent
                    ON historical_documents(parent_document_id);

                CREATE TABLE IF NOT EXISTS historical_document_versions (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    document_id TEXT NOT NULL REFERENCES historical_documents(id) ON DELETE CASCADE,
                    content_hash TEXT NOT NULL,
                    captured_at TEXT NOT NULL,
                    extractor_version TEXT NOT NULL,
                    extraction_status TEXT NOT NULL CHECK (
                        extraction_status IN ('complete', 'partial', 'landing_page_only', 'failed')),
                    text TEXT NOT NULL,
                    UNIQUE(document_id, content_hash)
                );

                CREATE TABLE IF NOT EXISTS historical_document_assets (
                    id TEXT PRIMARY KEY,
                    parent_document_id TEXT NOT NULL REFERENCES historical_documents(id) ON DELETE CASCADE,
                    asset_url TEXT NOT NULL,
                    asset_label TEXT NOT NULL,
                    asset_type TEXT NOT NULL,
                    extraction_status TEXT NOT NULL CHECK (
                        extraction_status IN ('pending', 'complete', 'partial', 'failed')),
                    content_hash TEXT NOT NULL DEFAULT '',
                    discovered_at TEXT NOT NULL,
                    retrieved_at TEXT NULL,
                    UNIQUE(parent_document_id, asset_url)
                );

                CREATE INDEX IF NOT EXISTS ix_historical_document_assets_status
                    ON historical_document_assets(extraction_status);

                CREATE TABLE IF NOT EXISTS historical_document_ingestion_errors (
                    id TEXT PRIMARY KEY,
                    provider TEXT NOT NULL,
                    source_url TEXT NOT NULL,
                    stage TEXT NOT NULL,
                    error_type TEXT NOT NULL,
                    error_message TEXT NOT NULL,
                    occurred_at TEXT NOT NULL
                );

                CREATE INDEX IF NOT EXISTS ix_historical_document_errors_source
                    ON historical_document_ingestion_errors(provider, source_url, occurred_at);
                """;
            await schema.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }
}
