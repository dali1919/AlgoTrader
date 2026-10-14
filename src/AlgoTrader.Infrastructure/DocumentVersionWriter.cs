using System.Text.Json;
using AlgoTrader.DocumentProcessing;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

public static class DocumentVersionWriter
{
    public static async Task<long> AppendAsync(SqliteConnection db, SqliteTransaction transaction, string documentId,
        string sourceUrl, DateTimeOffset publishedAt, DateTimeOffset capturedAt, string text, string documentType,
        string status, string extractorVersion, string captureId, string attemptId, string availabilityBasis, string publicationBasis, string? publicationCaptureId,
        CancellationToken cancellationToken, string provider = "fed-rss", string publisher = "Board of Governors of the Federal Reserve System",
        AlgoTrader.Domain.DocumentTextStorageOptions? storageOptions = null)
    {
        var hash = ContentFingerprint.ComputeSha256Hex(text);
        var identity = ContentFingerprint.ComputeSha256Hex(JsonSerializer.Serialize(new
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
        }));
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
                if (!reader.IsDBNull(1) && reader.GetString(1) == identity)
                {
                    return priorVersion.Value;
                }
            }
        }

        var availableAt = publishedAt > capturedAt ? publishedAt : capturedAt;
        command.Parameters.Clear();
        command.CommandText = DocumentProvenanceSql.InsertVersionSql;
        command.Parameters.AddWithValue("$document", documentId);
        command.Parameters.AddWithValue("$hash", hash);
        command.Parameters.AddWithValue("$captured", capturedAt.ToUniversalTime().ToString("O"));
        command.Parameters.AddWithValue("$extractor", extractorVersion);
        command.Parameters.AddWithValue("$status", status);
        command.Parameters.AddWithValue("$text", text);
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
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken));
    }
}
