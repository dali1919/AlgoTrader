using System.Text;
using System.Text.Json;
using AlgoTrader.Domain;
using AlgoTrader.DocumentProcessing;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

public static class DocumentVersionWriter
{
    public static async Task<long> AppendAsync(SqliteConnection db, SqliteTransaction transaction, string documentId,
        string sourceUrl, DateTimeOffset publishedAt, DateTimeOffset capturedAt, string text, string documentType,
        string status, string extractorVersion, string captureId, string attemptId, string availabilityBasis, string publicationBasis, string? publicationCaptureId,
        CancellationToken cancellationToken, string provider = "fed-rss", string publisher = "Board of Governors of the Federal Reserve System",
        DocumentTextStorageOptions? storageOptions = null, DocumentExtractionManifest? extractionManifest = null)
    {
        var hash = ContentFingerprint.ComputeSha256Hex(text);
        var identityJson = JsonSerializer.Serialize(new
        {
            sourceUrl,
            provider,
            publisher,
            PublishedAt = publishedAt.ToUniversalTime(),
            hash,
            documentType,
            status,
            extractorVersion,
            publicationBasis
        });
        var identity = ContentFingerprint.ComputeSha256Hex(extractionManifest is null ? identityJson
            : identityJson + "|manifest:" + JsonSerializer.Serialize(extractionManifest));
        await using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = DocumentProvenanceSql.LatestVersionSql;
        command.Parameters.AddWithValue("$document", documentId);
        long? priorVersion = null;
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            if (await reader.ReadAsync(cancellationToken))
            {
                priorVersion = reader.GetInt64(0);
                var replayIdentity = identity;
                if (extractionManifest is null && availabilityBasis == "cached-reprocessing")
                {
                    var priorManifest = await new SqliteDocumentManifestReader(db.ConnectionString).ReadManifestAsync(
                        documentId + ":extraction:" + priorVersion.Value, cancellationToken);
                    if (priorManifest is not null)
                    {
                        // A 304 carries no new extraction profile; compare against the retained source manifest.
                        replayIdentity = ContentFingerprint.ComputeSha256Hex(identityJson + "|manifest:" + JsonSerializer.Serialize(priorManifest));
                    }
                }
                if (!reader.IsDBNull(1) && reader.GetString(1) == replayIdentity)
                {
                    if (extractionManifest is not null)
                    {
                        await DocumentExtractionManifestWriter.SaveAsync(db, transaction, priorVersion.Value, text, extractionManifest, cancellationToken);
                    }
                    await UpdateCurrentReferenceAsync(db, transaction, documentId, priorVersion.Value, cancellationToken);
                    return priorVersion.Value;
                }
            }
        }

        var availableAt = publishedAt > capturedAt ? publishedAt : capturedAt;
        command.Parameters.Clear();
        storageOptions ??= new DocumentTextStorageOptions();
        storageOptions.Validate();
        var external = storageOptions.EnableExternalTextWrites && Encoding.UTF8.GetByteCount(text) >= storageOptions.ExternalTextThresholdBytes;
        var payload = external ? await DocumentPayloadStore.WriteTextAsync(db, transaction, text, storageOptions.Storage, cancellationToken) : null;
        command.CommandText = DocumentContentSql.InsertVersion;
        command.Parameters.AddWithValue("$storage", external ? "external" : "inline");
        command.Parameters.AddWithValue("$payload", (object?)payload ?? DBNull.Value);
        command.Parameters.AddWithValue("$document", documentId);
        command.Parameters.AddWithValue("$hash", hash);
        command.Parameters.AddWithValue("$captured", capturedAt.ToUniversalTime().ToString("O"));
        command.Parameters.AddWithValue("$extractor", extractorVersion);
        command.Parameters.AddWithValue("$status", status);
        command.Parameters.AddWithValue("$text", external ? "" : text);
        command.Parameters.AddWithValue("$url", sourceUrl);
        command.Parameters.AddWithValue("$publisher", publisher);
        command.Parameters.AddWithValue("$provider", provider);
        command.Parameters.AddWithValue("$published", publishedAt.ToUniversalTime().ToString("O"));
        command.Parameters.AddWithValue("$available", availableAt.ToUniversalTime().ToString("O"));
        command.Parameters.AddWithValue("$basis", availabilityBasis);
        command.Parameters.AddWithValue("$type", documentType);
        command.Parameters.AddWithValue("$identity", identity);
        command.Parameters.AddWithValue("$capture", captureId);
        command.Parameters.AddWithValue("$attempt", attemptId);
        command.Parameters.AddWithValue("$input", availabilityBasis == "cached-reprocessing" ? (object?)priorVersion ?? DBNull.Value : DBNull.Value);
        command.Parameters.AddWithValue("$publication_basis", publicationBasis);
        command.Parameters.AddWithValue("$publication_capture", (object?)publicationCaptureId ?? DBNull.Value);
        var versionId = Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken));
        if (extractionManifest is not null)
        {
            await DocumentExtractionManifestWriter.SaveAsync(db, transaction, versionId, text, extractionManifest, cancellationToken);
        }
        await UpdateCurrentReferenceAsync(db, transaction, documentId, versionId, cancellationToken);
        return versionId;
    }
    private static async Task UpdateCurrentReferenceAsync(SqliteConnection db, SqliteTransaction transaction,
        string documentId, long versionId, CancellationToken cancellationToken)
    {
        await using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO document_current_extraction_refs VALUES($document,$version)
            ON CONFLICT(document_id) DO UPDATE SET version_id=excluded.version_id;
            UPDATE historical_documents SET text=CASE
                WHEN (SELECT text_storage_mode FROM document_extraction_versions WHERE id=$version)='external' THEN ''
                ELSE (SELECT text FROM document_extraction_versions WHERE id=$version) END
            WHERE id=$document;
            """;
        command.Parameters.AddWithValue("$document", documentId);
        command.Parameters.AddWithValue("$version", versionId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
