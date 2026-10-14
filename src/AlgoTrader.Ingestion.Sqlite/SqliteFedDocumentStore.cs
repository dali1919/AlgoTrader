using AlgoTrader.DocumentProcessing;
using System.Globalization;
using AlgoTrader.Application;
using AlgoTrader.Domain;
using AlgoTrader.Infrastructure;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.HostV6;

public sealed class SqliteFedDocumentStore(string connection, DocumentTextStorageOptions? textStorageOptions = null) : IFedDocumentStore
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    public async Task<FedDocumentState?> FindExistingAsync(
        string sourceUrl,
        CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = """
            SELECT id, text, content_hash, etag, last_modified,
                   extraction_status, document_type, parent_document_id,
                   published_at, first_available_at, extractor_version,
                   (SELECT v.document_id || ':extraction:' || v.id FROM document_current_extraction_refs r
                    JOIN document_extraction_versions v ON v.id=r.version_id WHERE r.document_id=historical_documents.id)
            FROM historical_documents
            WHERE provider = 'fed-rss' AND source_url = $url
            LIMIT 1;
            """;
        command.Parameters.AddWithValue("$url", sourceUrl);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new(
            reader.GetString(0),
            reader.IsDBNull(11) ? reader.GetString(1) : await new VerifiedDocumentContentReader(db.ConnectionString).ReadTextAsync(reader.GetString(11), cancellationToken),
            reader.GetString(2),
            reader.IsDBNull(3) ? null : reader.GetString(3),
            reader.IsDBNull(4) ? null : ParseTimestamp(reader.GetString(4)),
            reader.IsDBNull(5) ? "partial" : reader.GetString(5),
            reader.IsDBNull(6) ? "announcement" : reader.GetString(6),
            reader.IsDBNull(7) ? null : reader.GetString(7),
            reader.GetString(8),
            reader.GetString(9),
            reader.GetString(10));
    }

    public async Task<IReadOnlyList<WebDocumentLink>> ReadStoredAssetsAsync(
        string parentId,
        CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = """
            SELECT asset_url, asset_label
            FROM historical_document_assets
            WHERE parent_document_id = $parent
            ORDER BY asset_url;
            """;
        command.Parameters.AddWithValue("$parent", parentId);
        var links = new List<WebDocumentLink>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            links.Add(new(reader.GetString(0), reader.GetString(1)));
        }

        return links;
    }

    public async Task<FedDocumentWriteResult> PersistDocumentAsync(
        string id,
        string sourceUrl,
        string title,
        DateTimeOffset publishedAt,
        string text,
        string documentType,
        string status,
        string? parentDocumentId,
        string? entityTag,
        DateTimeOffset? lastModified,
        DateTimeOffset retrievedAt,
        CancellationToken cancellationToken,
        FedTrackedDocumentFetch tracked,
        string publicationBasis,
        string? publicationCaptureId, string extractorVersion)
    {
        if (!IsPdfDocument(tracked.Fetch, sourceUrl))
        {
            text = string.Concat(text.Where(character => character != (char)0xFEFF));
        }
        var hash = ComputeHash(text);
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using (var pragma = db.CreateCommand())
        {
            pragma.CommandText = "PRAGMA foreign_keys=ON;";
            await pragma.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var transaction = (SqliteTransaction)await db.BeginTransactionAsync(cancellationToken);
        var existing = await FindExistingAsync(db, transaction, sourceUrl, cancellationToken);
        var documentId = existing?.Id ?? id;
        var inserted = existing is null;
        var contentChanged = inserted
            || !string.Equals(existing!.ContentHash, hash, StringComparison.Ordinal);
        var metadataChanged = !inserted
            && (existing!.ExtractionStatus != status
                || existing.DocumentType != documentType
                || !string.Equals(existing.ParentDocumentId, parentDocumentId, StringComparison.Ordinal)
                || !string.Equals(existing.PublishedAt, publishedAt.ToString("O", Invariant), StringComparison.Ordinal)
                || !string.Equals(existing.FirstAvailableAt, publishedAt.ToString("O", Invariant), StringComparison.Ordinal)
                || !string.Equals(existing.ExtractorVersion, extractorVersion, StringComparison.Ordinal));
        var changed = contentChanged || metadataChanged;

        await using (var command = db.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO historical_documents(
                    id, provider, source_url, published_at, first_available_at,
                    discovered_at, text, publisher, verified, content_hash,
                    extraction_status, document_type, extractor_version,
                    retrieved_at, parent_document_id, etag, last_modified)
                VALUES(
                    $id, 'fed-rss', $url, $published, $available,
                    $discovered, $text, 'Board of Governors of the Federal Reserve System', 0,
                    $hash, $status, $type, $extractor, $retrieved, $parent, $etag, $modified)
                ON CONFLICT(id) DO UPDATE SET
                    published_at = excluded.published_at,
                    first_available_at = excluded.first_available_at,
                    text = excluded.text,
                    content_hash = excluded.content_hash,
                    extraction_status = excluded.extraction_status,
                    document_type = excluded.document_type,
                    extractor_version = excluded.extractor_version,
                    retrieved_at = excluded.retrieved_at,
                    parent_document_id = COALESCE(excluded.parent_document_id, historical_documents.parent_document_id),
                    etag = excluded.etag,
                    last_modified = excluded.last_modified;
                """;
            command.Parameters.AddWithValue("$id", documentId);
            command.Parameters.AddWithValue("$url", sourceUrl);
            command.Parameters.AddWithValue("$published", publishedAt.ToString("O", Invariant));
            command.Parameters.AddWithValue("$available", publishedAt.ToString("O", Invariant));
            command.Parameters.AddWithValue("$discovered", retrievedAt.ToString("O", Invariant));
            command.Parameters.AddWithValue("$text", text);
            command.Parameters.AddWithValue("$hash", hash);
            command.Parameters.AddWithValue("$status", status);
            command.Parameters.AddWithValue("$type", documentType);
            command.Parameters.AddWithValue("$extractor", extractorVersion);
            command.Parameters.AddWithValue("$retrieved", retrievedAt.ToString("O", Invariant));
            command.Parameters.AddWithValue("$parent", (object?)parentDocumentId ?? DBNull.Value);
            command.Parameters.AddWithValue("$etag", (object?)entityTag ?? DBNull.Value);
            command.Parameters.AddWithValue("$modified", (object?)lastModified?.ToString("O", Invariant) ?? DBNull.Value);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        var availabilityBasis = tracked.Fetch.NotModified ? "cached-reprocessing"
            : !tracked.Fetch.Success ? "rss-fallback"
            : tracked.Fetch.RawBytes is null ? "text-only-fetch" : "live-capture";
        var versionId = await DocumentVersionWriter.AppendAsync(db, transaction, documentId, sourceUrl, publishedAt,
            retrievedAt, text, documentType, status, extractorVersion, tracked.CaptureId, tracked.AttemptId,
            availabilityBasis, publicationBasis, publicationCaptureId, cancellationToken, storageOptions: textStorageOptions, extractionManifest: tracked.Fetch.ExtractionManifest);
        await SqliteDocumentProvenanceStore.CompleteInTransactionAsync(db, transaction,
            new(tracked.AttemptId, tracked.CaptureId, DateTimeOffset.UtcNow,
                tracked.Fetch.NotModified ? "not_modified" : status, tracked.Fetch.Error, versionId), cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return new(documentId, inserted, changed, hash);
    }

    private static async Task<FedDocumentState?> FindExistingAsync(
        SqliteConnection db,
        SqliteTransaction transaction,
        string sourceUrl,
        CancellationToken cancellationToken)
    {
        await using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT id, text, content_hash, etag, last_modified,
                   extraction_status, document_type, parent_document_id,
                   published_at, first_available_at, extractor_version,
                   (SELECT v.document_id || ':extraction:' || v.id FROM document_current_extraction_refs r
                    JOIN document_extraction_versions v ON v.id=r.version_id WHERE r.document_id=historical_documents.id)
            FROM historical_documents
            WHERE provider = 'fed-rss' AND source_url = $url
            LIMIT 1;
            """;
        command.Parameters.AddWithValue("$url", sourceUrl);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new(
            reader.GetString(0),
            reader.IsDBNull(11) ? reader.GetString(1) : await new VerifiedDocumentContentReader(db.ConnectionString).ReadTextAsync(reader.GetString(11), cancellationToken),
            reader.GetString(2),
            reader.IsDBNull(3) ? null : reader.GetString(3),
            reader.IsDBNull(4) ? null : ParseTimestamp(reader.GetString(4)),
            reader.IsDBNull(5) ? "partial" : reader.GetString(5),
            reader.IsDBNull(6) ? "announcement" : reader.GetString(6),
            reader.IsDBNull(7) ? null : reader.GetString(7),
            reader.GetString(8),
            reader.GetString(9),
            reader.GetString(10));
    }

    public async Task PersistAssetLinkAsync(
        string parentId,
        WebDocumentLink link,
        string assetType,
        string status,
        string contentHash,
        DateTimeOffset retrievedAt,
        CancellationToken cancellationToken)
    {
        // Asset relationship status has a narrower domain than document extraction status.
        // A landing-page-only document is an incomplete asset extraction, so persist it as partial.
        var assetStatus = status switch
        {
            "pending" => "pending",
            "complete" => "complete",
            "partial" or "landing_page_only" => "partial",
            "failed" => "failed",
            _ => "partial"
        };

        // The asset table stores parent-to-asset relationships. The same asset URL may be
        // linked by multiple Fed pages, so its relation key must include both dimensions.
        var id = CreateDocumentId($"{parentId}\\n{link.Url}");
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using (var pragma = db.CreateCommand())
        {
            pragma.CommandText = "PRAGMA foreign_keys=ON;";
            await pragma.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var command = db.CreateCommand();
        command.CommandText = """
            INSERT INTO historical_document_assets(
                id, parent_document_id, asset_url, asset_label, asset_type,
                extraction_status, content_hash, discovered_at, retrieved_at)
            VALUES($id, $parent, $url, $label, $type, $status, $hash, $discovered, $retrieved)
            ON CONFLICT(parent_document_id, asset_url) DO UPDATE SET
                asset_label = excluded.asset_label,
                asset_type = excluded.asset_type,
                extraction_status = excluded.extraction_status,
                content_hash = excluded.content_hash,
                retrieved_at = excluded.retrieved_at;
            """;
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$parent", parentId);
        command.Parameters.AddWithValue("$url", link.Url);
        command.Parameters.AddWithValue("$label", link.Label);
        command.Parameters.AddWithValue("$type", assetType);
        command.Parameters.AddWithValue("$status", assetStatus);
        command.Parameters.AddWithValue("$hash", contentHash);
        command.Parameters.AddWithValue("$discovered", retrievedAt.ToString("O", Invariant));
        command.Parameters.AddWithValue("$retrieved", retrievedAt.ToString("O", Invariant));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task UpdateFetchMetadataAsync(
        string id,
        string? entityTag,
        DateTimeOffset? lastModified,
        DateTimeOffset checkedAt,
        CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = """
            UPDATE historical_documents
            SET etag = COALESCE($etag, etag),
                last_modified = COALESCE($modified, last_modified),
                retrieved_at = $retrieved
            WHERE id = $id;
            """;
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$etag", (object?)entityTag ?? DBNull.Value);
        command.Parameters.AddWithValue("$modified", (object?)lastModified?.ToString("O", Invariant) ?? DBNull.Value);
        command.Parameters.AddWithValue("$retrieved", checkedAt.ToString("O", Invariant));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task UpdateExtractionStatusAsync(
        string id,
        string status,
        CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = "UPDATE historical_documents SET extraction_status = $status WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$status", status);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task RecordErrorAsync(
        string sourceUrl,
        string stage,
        Exception exception,
        CancellationToken cancellationToken)
    {
        await RecordErrorAsync(
            sourceUrl,
            stage,
            $"{exception.GetType().Name}: {exception.Message}",
            cancellationToken);
    }

    public async Task RecordErrorAsync(
        string sourceUrl,
        string stage,
        string error,
        CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = """
            INSERT INTO historical_document_ingestion_errors(
                id, provider, source_url, stage, error_type, error_message, occurred_at)
            VALUES($id, 'fed-rss', $url, $stage, $type, $message, $at);
            """;
        command.Parameters.AddWithValue("$id", Guid.NewGuid().ToString("N"));
        command.Parameters.AddWithValue("$url", sourceUrl);
        command.Parameters.AddWithValue("$stage", stage);
        command.Parameters.AddWithValue("$type", error.Split(':', 2)[0]);
        command.Parameters.AddWithValue("$message", error[..Math.Min(error.Length, 1000)]);
        command.Parameters.AddWithValue("$at", DateTimeOffset.UtcNow.ToString("O", Invariant));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }


    private static bool IsPdfDocument(WebDocumentFetchResult fetch, string url) =>
        fetch.ExtractionManifest?.Format == "pdf" || fetch.MediaType == "application/pdf"
        || new Uri(url).AbsolutePath.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);
    private static string ComputeHash(string text)
    {
        return ContentFingerprint.ComputeSha256Hex(text);
    }
    private static string CreateDocumentId(string sourceUrl)
    {
        var digest = ComputeHash(sourceUrl);
        return "fed-rss:" + digest;
    }
    private static DateTimeOffset? ParseTimestamp(string? value)
    {
        return DateTimeOffset.TryParse(
            value,
            Invariant,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var parsed)
            ? parsed
            : null;
    }
}
