using AlgoTrader.Domain;
using AlgoTrader.DocumentProcessing;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

public sealed class ArchiveDocumentProjectionStore(string connectionString, DocumentTextStorageOptions? textStorageOptions = null) : AlgoTrader.Application.Ports.IArchiveDocumentProjectionStore
{
    public async Task<int> SaveAsync(DocumentArchiveInput input, string documentId, string provider, string url,
        DateTimeOffset availableAt, string text, string publisher, string extractor, bool versioned, CancellationToken cancellationToken, string? gdeltRawLine = null, DocumentExtractionManifest? extractionManifest = null)
    {
        await using var db = new SqliteConnection(new SqliteConnectionStringBuilder(connectionString) { ForeignKeys = true }.ToString());
        await db.OpenAsync(cancellationToken);
        await using var transaction = (SqliteTransaction)await db.BeginTransactionAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO historical_documents(id,provider,source_url,published_at,first_available_at,discovered_at,text,publisher,verified)
            VALUES($id,$provider,$url,$at,$at,$now,$text,$publisher,0) ON CONFLICT(id) DO NOTHING;
            """;
        command.Parameters.AddWithValue("$id", documentId);
        command.Parameters.AddWithValue("$provider", provider);
        command.Parameters.AddWithValue("$url", url);
        command.Parameters.AddWithValue("$at", availableAt.ToUniversalTime().ToString("O"));
        command.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("$text", text);
        command.Parameters.AddWithValue("$publisher", publisher);
        var inserted = await command.ExecuteNonQueryAsync(cancellationToken);
        var isGdelt = provider == "gdelt-events";
        if (inserted == 0 && (!versioned || isGdelt))
        {
            command.CommandText = """
                SELECT COUNT(*) FROM historical_documents WHERE id=$id AND provider=$provider AND source_url=$url
                    AND published_at=$at AND first_available_at=$at AND text=$text AND publisher=$publisher;
                """;
            if (Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken)) != 1)
            {
                throw new InvalidDataException("ConflictingStoredDocument");
            }
        }
        if (isGdelt && gdeltRawLine is not null)
        {
            await SqliteNewsSourceStore.WriteGdeltAsync(db, transaction, gdeltRawLine, input.Capture.Id, cancellationToken);
        }
        long? versionId = null;
        if (versioned)
        {
            // These dates bound archive availability; neither source authenticates article publication.
            versionId = await DocumentVersionWriter.AppendAsync(db, transaction, documentId, url, availableAt,
                availableAt, text, isGdelt ? "gdelt-metadata" : "article", "complete", extractor, input.Capture.Id, input.AttemptId,
                isGdelt ? "gdelt-dateadded-end-of-day-reconstruction" : "archive-capture-reconstruction",
                isGdelt ? "gdelt-dateadded-not-publication" : "archive-capture-not-publication", input.Capture.Id,
                cancellationToken, provider, publisher, textStorageOptions,
                isGdelt ? null : extractionManifest ?? new("html", input.Capture.RawComplete, null, null, 0, 0, false,
                    ContentFingerprint.ComputeSha256Hex(extractor + "|full-html-v1"), []));
            if (!isGdelt)
            {
                command.Parameters.AddWithValue("$article", ContentFingerprint.ComputeSha256Hex(url));
                command.Parameters.AddWithValue("$version", versionId.Value);
                command.CommandText = "INSERT INTO news_article_refs VALUES($article,$url) ON CONFLICT DO NOTHING; INSERT INTO news_article_document_links VALUES($article,$version) ON CONFLICT DO NOTHING";
                await command.ExecuteNonQueryAsync(cancellationToken);
            }
            // GDELT rows share an archive attempt, completed once after all row outcomes are written.
            if (!isGdelt)
            {
                await SqliteDocumentProvenanceStore.CompleteInTransactionAsync(db, transaction,
                    new(input.AttemptId, input.Capture.Id, DateTimeOffset.UtcNow, "complete", null, versionId), cancellationToken);
            }
        }
        command.CommandText = """
            UPDATE historical_documents SET provider=$provider,source_url=$url,published_at=$at,first_available_at=$at,
                text=CASE WHEN EXISTS(SELECT 1 FROM document_current_extraction_refs r JOIN document_extraction_versions v ON v.id=r.version_id WHERE r.document_id=$id AND v.text_storage_mode='external') THEN '' ELSE $text END,publisher=$publisher,content_hash=$hash,extraction_status='complete',document_type=$type,
                extractor_version=$extractor,retrieved_at=$retrieved WHERE id=$id;
            """;
        command.Parameters.AddWithValue("$hash", ContentFingerprint.ComputeSha256Hex(text));
        command.Parameters.AddWithValue("$type", isGdelt ? "gdelt-metadata" : "article");
        command.Parameters.AddWithValue("$extractor", extractor);
        command.Parameters.AddWithValue("$retrieved", input.Capture.CapturedAt.ToUniversalTime().ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken);
        await SqliteDocumentIngestionStore.CompleteInTransactionAsync(db, transaction, input.ItemId, "accepted", null,
            cancellationToken, documentId, versionId);
        await transaction.CommitAsync(cancellationToken);
        return inserted;
    }
}
