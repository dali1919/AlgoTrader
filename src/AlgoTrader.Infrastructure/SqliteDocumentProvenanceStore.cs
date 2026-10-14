using System.Security.Cryptography;
using System.Text.Json;
using AlgoTrader.Application.Ports;
using AlgoTrader.DocumentProcessing;
using AlgoTrader.Domain;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteDocumentProvenanceStore(string connectionString) : IDocumentProvenanceStore
{
    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await SqliteDataModelMigration.ApplyAsync(connectionString, "document-provenance", 1, DocumentProvenanceSql.SchemaSql, cancellationToken);
        await new SqliteDocumentIngestionStore(connectionString).InitializeAsync(cancellationToken);
    }

    public async Task<string> BeginAttemptAsync(string sourceUrl, string extractorVersion, DateTimeOffset startedAt, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateUrl(sourceUrl);
        ArgumentException.ThrowIfNullOrWhiteSpace(extractorVersion);
        if (extractorVersion.Length > 128)
        {
            throw new ArgumentException("Invalid extractor version.");
        }

        var id = Guid.NewGuid().ToString("N");
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = DocumentProvenanceSql.InsertAttemptSql;
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$url", sourceUrl);
        command.Parameters.AddWithValue("$extractor", extractorVersion);
        command.Parameters.AddWithValue("$started", startedAt.UtcTicks);
        await command.ExecuteNonQueryAsync(cancellationToken);
        return id;
    }

    public async Task SaveCaptureAsync(DocumentFetchCapture capture, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateUrl(capture.SourceUrl);
        ValidateUrl(capture.ResponseUrl);
        if (string.IsNullOrWhiteSpace(capture.Id) || capture.Id.Length > 128
            || capture.RawBytes is { Length: > 20000000 } || capture.RawComplete && capture.RawBytes is null
            || capture.HttpStatus is < 100 or > 599 || capture.HttpStatus == 304 && capture.RawBytes is not null
            || capture.Error is { Length: > 4000 })
        {
            throw new ArgumentException("Invalid raw capture provenance.");
        }

        var metadata = capture with
        {
            CapturedAt = capture.CapturedAt.ToUniversalTime(),
            LastModified = capture.LastModified?.ToUniversalTime(),
            RawBytes = null
        };
        var json = JsonSerializer.Serialize(metadata);
        var rawHash = capture.RawBytes is null ? null : HashBytes(capture.RawBytes);
        var hash = ContentFingerprint.ComputeSha256Hex(json + "|" + rawHash);
        var options = new SqliteConnectionStringBuilder(connectionString) { ForeignKeys = true };
        await using var db = new SqliteConnection(options.ToString());
        await db.OpenAsync(cancellationToken);
        await using var transaction = (SqliteTransaction)await db.BeginTransactionAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.Transaction = transaction;
        if (capture.RawBytes is not null)
        {
            command.CommandText = DocumentProvenanceSql.InsertBlobSql;
            command.Parameters.AddWithValue("$raw", rawHash);
            command.Parameters.AddWithValue("$body", capture.RawBytes);
            command.Parameters.AddWithValue("$size", capture.RawBytes.Length);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        command.Parameters.Clear();
        command.CommandText = DocumentProvenanceSql.InsertCaptureSql;
        command.Parameters.AddWithValue("$id", capture.Id);
        command.Parameters.AddWithValue("$url", capture.SourceUrl);
        command.Parameters.AddWithValue("$captured", capture.CapturedAt.UtcTicks);
        command.Parameters.AddWithValue("$metadata", json);
        command.Parameters.AddWithValue("$raw", (object?)rawHash ?? DBNull.Value);
        command.Parameters.AddWithValue("$hash", hash);
        if (await command.ExecuteNonQueryAsync(cancellationToken) == 0)
        {
            command.CommandText = DocumentProvenanceSql.ReadCaptureSql;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken) || reader.GetString(0) != json || reader.GetString(2) != hash)
            {
                throw new InvalidOperationException("Capture IDs are immutable; record a new fetch.");
            }
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<DocumentFetchCapture?> GetCaptureAsync(string id, CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = DocumentProvenanceSql.ReadCaptureSql;
        command.Parameters.AddWithValue("$id", id);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        var json = reader.GetString(0);
        var rawHash = reader.IsDBNull(1) ? null : reader.GetString(1);
        var bytes = reader.IsDBNull(3) ? null : (byte[])reader.GetValue(3);
        if (ContentFingerprint.ComputeSha256Hex(json + "|" + rawHash) != reader.GetString(2)
            || rawHash is not null && (bytes is null || HashBytes(bytes) != rawHash))
        {
            throw new InvalidDataException("Raw capture checksum mismatch.");
        }

        var capture = JsonSerializer.Deserialize<DocumentFetchCapture>(json)
            ?? throw new InvalidDataException("Capture metadata is empty.");
        return capture with
        {
            RawBytes = bytes
        };
    }

    public async Task CompleteAttemptAsync(DocumentExtractionResult result, CancellationToken cancellationToken)
    {
        var options = new SqliteConnectionStringBuilder(connectionString) { ForeignKeys = true };
        await using var db = new SqliteConnection(options.ToString());
        await db.OpenAsync(cancellationToken);
        await using var transaction = (SqliteTransaction)await db.BeginTransactionAsync(cancellationToken);
        await CompleteInTransactionAsync(db, transaction, result, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public static async Task CompleteInTransactionAsync(SqliteConnection db, SqliteTransaction transaction,
        DocumentExtractionResult result, CancellationToken cancellationToken)
    {
        if (result.Status is not ("complete" or "partial" or "landing_page_only" or "failed" or "not_modified")
            || result.Error is { Length: > 4000 })
        {
            throw new ArgumentException("Invalid extraction outcome.");
        }

        await using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = DocumentProvenanceSql.ReadAttemptParentsSql;
        command.Parameters.AddWithValue("$attempt", result.AttemptId);
        command.Parameters.AddWithValue("$capture", result.CaptureId);
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken) || reader.GetString(0) != reader.GetString(2)
                || result.FinishedAt.UtcTicks < reader.GetInt64(1) || result.FinishedAt.UtcTicks < reader.GetInt64(3))
            {
                throw new ArgumentException("Extraction attempt/capture identity or chronology is invalid.");
            }
        }

        var canonical = result with
        {
            FinishedAt = result.FinishedAt.ToUniversalTime()
        };
        var json = JsonSerializer.Serialize(canonical);
        command.Parameters.Clear();
        command.CommandText = DocumentProvenanceSql.InsertResultSql;
        command.Parameters.AddWithValue("$attempt", canonical.AttemptId);
        command.Parameters.AddWithValue("$capture", canonical.CaptureId);
        command.Parameters.AddWithValue("$finished", canonical.FinishedAt.UtcTicks);
        command.Parameters.AddWithValue("$status", canonical.Status);
        command.Parameters.AddWithValue("$error", (object?)canonical.Error ?? DBNull.Value);
        command.Parameters.AddWithValue("$version", (object?)canonical.VersionId ?? DBNull.Value);
        command.Parameters.AddWithValue("$payload", json);
        command.Parameters.AddWithValue("$hash", ContentFingerprint.ComputeSha256Hex(json));
        if (await command.ExecuteNonQueryAsync(cancellationToken) == 0)
        {
            command.CommandText = DocumentProvenanceSql.ReadResultSql;
            if (await command.ExecuteScalarAsync(cancellationToken) as string != json)
            {
                throw new InvalidOperationException("Extraction results are immutable; start a new attempt.");
            }
        }

        command.CommandText = "SELECT COUNT(*) FROM document_ingestion_items WHERE id=$attempt AND kind IN ('fed-rss','fed-fetch')";
        if (Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken)) == 1)
        {
            string? documentId = null;
            var extractionStatus = result.Status;
            if (result.VersionId.HasValue)
            {
                command.CommandText = "SELECT document_id,extraction_status FROM document_extraction_versions WHERE id=$version";
                await using var reader = await command.ExecuteReaderAsync(cancellationToken);
                if (await reader.ReadAsync(cancellationToken))
                {
                    documentId = reader.GetString(0);
                    extractionStatus = reader.GetString(1);
                }
            }
            var accepted = extractionStatus is "complete" or "not_modified";
            await SqliteDocumentIngestionStore.CompleteInTransactionAsync(db, transaction, result.AttemptId,
                accepted ? "accepted" : "quarantined", accepted ? null : result.Error ?? "ExtractionStatus:" + extractionStatus,
                cancellationToken, accepted ? documentId : null, accepted && documentId is not null ? result.VersionId : null);
        }
    }

    private static string HashBytes(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    private static void ValidateUrl(string url)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        if (url.Length > 4000 || !Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(uri.UserInfo))
        {
            throw new ArgumentException("Invalid capture URL.");
        }
    }
}
