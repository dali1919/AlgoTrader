using Microsoft.Data.Sqlite;

namespace AlgoTrader.HostV6;

public static class HistoricalDocumentIntegritySchema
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

    private static async Task MergeAssetsAsync(
        SqliteConnection db,
        SqliteTransaction transaction,
        string legacyId,
        string canonicalId,
        CancellationToken cancellationToken)
    {
        var assets = new List<(string Id, string Url, string Label, string Type, string Status,
            string Hash, string DiscoveredAt, string? RetrievedAt)>();
        await using (var inspect = db.CreateCommand())
        {
            inspect.Transaction = transaction;
            inspect.CommandText = """
                SELECT id, asset_url, asset_label, asset_type, extraction_status,
                       content_hash, discovered_at, retrieved_at
                FROM historical_document_assets
                WHERE parent_document_id = $legacy;
                """;
            inspect.Parameters.AddWithValue("$legacy", legacyId);
            await using var reader = await inspect.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                assets.Add((
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.GetString(4),
                    reader.GetString(5),
                    reader.GetString(6),
                    reader.IsDBNull(7) ? null : reader.GetString(7)));
            }
        }

        foreach (var asset in assets)
        {
            await using var insert = db.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = """
                INSERT OR IGNORE INTO historical_document_assets(
                    id, parent_document_id, asset_url, asset_label, asset_type,
                    extraction_status, content_hash, discovered_at, retrieved_at)
                VALUES($id, $parent, $url, $label, $type, $status, $hash, $discovered, $retrieved);
                """;
            insert.Parameters.AddWithValue("$id", asset.Id);
            insert.Parameters.AddWithValue("$parent", canonicalId);
            insert.Parameters.AddWithValue("$url", asset.Url);
            insert.Parameters.AddWithValue("$label", asset.Label);
            insert.Parameters.AddWithValue("$type", asset.Type);
            insert.Parameters.AddWithValue("$status", asset.Status);
            insert.Parameters.AddWithValue("$hash", asset.Hash);
            insert.Parameters.AddWithValue("$discovered", asset.DiscoveredAt);
            insert.Parameters.AddWithValue("$retrieved", (object?)asset.RetrievedAt ?? DBNull.Value);
            await insert.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var delete = db.CreateCommand();
        delete.Transaction = transaction;
        delete.CommandText = "DELETE FROM historical_document_assets WHERE parent_document_id = $legacy;";
        delete.Parameters.AddWithValue("$legacy", legacyId);
        await delete.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task NormalizeFragmentUrlsAsync(
        SqliteConnection db,
        SqliteTransaction transaction,
        CancellationToken cancellationToken)
    {
        var documents = new List<(string Id, string Url)>();
        await using (var inspect = db.CreateCommand())
        {
            inspect.Transaction = transaction;
            inspect.CommandText = """
                SELECT id, source_url
                FROM historical_documents
                WHERE provider = 'fed-rss' AND instr(source_url, '#') > 0;
                """;
            await using var reader = await inspect.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                documents.Add((reader.GetString(0), reader.GetString(1)));
            }
        }

        foreach (var (legacyId, legacyUrl) in documents)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Uri.TryCreate(legacyUrl, UriKind.Absolute, out var uri))
            {
                continue;
            }

            var canonicalUrl = new UriBuilder(uri) { Fragment = string.Empty }.Uri.AbsoluteUri;
            if (string.Equals(canonicalUrl, legacyUrl, StringComparison.Ordinal))
            {
                continue;
            }

            string? canonicalId;
            await using (var find = db.CreateCommand())
            {
                find.Transaction = transaction;
                find.CommandText = """
                    SELECT id FROM historical_documents
                    WHERE provider = 'fed-rss' AND source_url = $url LIMIT 1;
                    """;
                find.Parameters.AddWithValue("$url", canonicalUrl);
                canonicalId = await find.ExecuteScalarAsync(cancellationToken) as string;
            }

            if (canonicalId is null)
            {
                await using var normalize = db.CreateCommand();
                normalize.Transaction = transaction;
                normalize.CommandText = """
                    UPDATE historical_documents SET source_url = $canonical
                    WHERE id = $id;
                    """;
                normalize.Parameters.AddWithValue("$canonical", canonicalUrl);
                normalize.Parameters.AddWithValue("$id", legacyId);
                await normalize.ExecuteNonQueryAsync(cancellationToken);
            }
            else
            {
                await MergeAssetsAsync(db, transaction, legacyId, canonicalId, cancellationToken);

                await using var merge = db.CreateCommand();
                merge.Transaction = transaction;
                merge.CommandText = """
                    INSERT OR IGNORE INTO historical_document_versions(
                        document_id, content_hash, captured_at, extractor_version,
                        extraction_status, text)
                    SELECT $canonical, content_hash, captured_at, extractor_version,
                           extraction_status, text
                    FROM historical_document_versions WHERE document_id = $legacy;

                    UPDATE historical_documents
                    SET parent_document_id = $canonical
                    WHERE parent_document_id = $legacy;

                    UPDATE historical_documents
                    SET parent_document_id = COALESCE(parent_document_id, (
                        SELECT parent_document_id FROM historical_documents WHERE id = $legacy))
                    WHERE id = $canonical;

                    UPDATE historical_document_ingestion_errors
                    SET source_url = $canonical
                    WHERE provider = 'fed-rss' AND source_url = $legacy;

                    DELETE FROM historical_documents WHERE id = $legacy;
                    """;
                merge.Parameters.AddWithValue("$canonical", canonicalId);
                merge.Parameters.AddWithValue("$legacy", legacyId);
                await merge.ExecuteNonQueryAsync(cancellationToken);
            }

            await using var errors = db.CreateCommand();
            errors.Transaction = transaction;
            errors.CommandText = """
                UPDATE historical_document_ingestion_errors
                SET source_url = $canonical
                WHERE provider = 'fed-rss' AND source_url = $legacy;
                """;
            errors.Parameters.AddWithValue("$canonical", canonicalUrl);
            errors.Parameters.AddWithValue("$legacy", legacyUrl);
            await errors.ExecuteNonQueryAsync(cancellationToken);
        }

        var assets = new List<(string Id, string ParentId, string Url)>();
        await using (var inspect = db.CreateCommand())
        {
            inspect.Transaction = transaction;
            inspect.CommandText = """
                SELECT id, parent_document_id, asset_url
                FROM historical_document_assets
                WHERE instr(asset_url, '#') > 0;
                """;
            await using var reader = await inspect.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                assets.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2)));
            }
        }

        foreach (var (id, parentId, assetUrl) in assets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Uri.TryCreate(assetUrl, UriKind.Absolute, out var uri))
            {
                continue;
            }

            var canonicalUrl = new UriBuilder(uri) { Fragment = string.Empty }.Uri.AbsoluteUri;
            await using var findCanonical = db.CreateCommand();
            findCanonical.Transaction = transaction;
            findCanonical.CommandText = """
                SELECT COUNT(*) FROM historical_document_assets
                WHERE parent_document_id = $parent AND asset_url = $canonical AND id <> $id;
                """;
            findCanonical.Parameters.AddWithValue("$id", id);
            findCanonical.Parameters.AddWithValue("$parent", parentId);
            findCanonical.Parameters.AddWithValue("$canonical", canonicalUrl);
            var canonicalExists = Convert.ToInt32(
                await findCanonical.ExecuteScalarAsync(cancellationToken)) > 0;

            await using var normalize = db.CreateCommand();
            normalize.Transaction = transaction;
            normalize.CommandText = canonicalExists
                ? "DELETE FROM historical_document_assets WHERE id = $id;"
                : "UPDATE historical_document_assets SET asset_url = $canonical WHERE id = $id;";
            normalize.Parameters.AddWithValue("$id", id);
            normalize.Parameters.AddWithValue("$canonical", canonicalUrl);
            await normalize.ExecuteNonQueryAsync(cancellationToken);
        }
    }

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

        await NormalizeFragmentUrlsAsync(db, transaction, cancellationToken);

        await using (var uniqueIndex = db.CreateCommand())
        {
            uniqueIndex.Transaction = transaction;
            uniqueIndex.CommandText = """
                CREATE UNIQUE INDEX IF NOT EXISTS ux_historical_documents_fed_url
                    ON historical_documents(source_url)
                    WHERE provider = 'fed-rss';
                """;
            await uniqueIndex.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }
}
