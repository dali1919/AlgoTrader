using System.Text;
using System.Text.Json;
using AlgoTrader.DocumentProcessing;
using AlgoTrader.Domain;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

public static class DocumentExtractionManifestWriter
{
    public static async Task SaveAsync(SqliteConnection db, SqliteTransaction transaction, long versionId, string text,
        DocumentExtractionManifest manifest, CancellationToken cancellationToken)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        if (manifest.Format is not ("pdf" or "html") || manifest.ConfigurationHash is not { Length: 64 }
            || !manifest.ConfigurationHash.All(Uri.IsHexDigit) || manifest.Pages is null
            || manifest.ProcessedPages != (manifest.TotalPages is null ? null : (int?)manifest.Pages.Length)
            || manifest.FailedPages != manifest.Pages.Count(page => page.Outcome == "failed")
            || manifest.OcrPendingPages != manifest.Pages.Count(page => page.Outcome == "ocr_required")
            || manifest.Format == "pdf" && manifest.TotalPages is not > 0
            || manifest.Format == "html" && (manifest.TotalPages is not null || manifest.Pages.Length != 0))
        {
            throw new ArgumentException("Invalid extraction completeness manifest.");
        }
        long priorEnd = 0;
        for (var index = 0; index < manifest.Pages.Length; index++)
        {
            var page = manifest.Pages[index];
            if (page.Number != index + 1 || page.Number > manifest.TotalPages || page.StartUtf8Offset < priorEnd
                || page.EndUtf8Offset < page.StartUtf8Offset || page.EndUtf8Offset > bytes.Length
                || page.Outcome is not ("text_extracted" or "ocr_extracted" or "blank_verified" or "ocr_required" or "failed")
                || page.Method is not ("native" or "ocr")
                || Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes.AsSpan((int)page.StartUtf8Offset,
                    (int)(page.EndUtf8Offset - page.StartUtf8Offset)))) != page.ContentHash)
            {
                throw new ArgumentException("Page offsets, outcomes or hashes disagree with the full text.");
            }
            priorEnd = page.EndUtf8Offset;
        }
        var hash = ContentFingerprint.ComputeSha256Hex(JsonSerializer.Serialize(manifest) + "|" + ContentFingerprint.ComputeSha256Hex(text));
        await using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$version", versionId);
        command.CommandText = "SELECT content_hash FROM document_extraction_manifest_seals WHERE version_id=$version";
        var existing = await command.ExecuteScalarAsync(cancellationToken) as string;
        if (existing is not null)
        {
            if (existing != hash)
            {
                throw new InvalidOperationException("Extraction manifests are immutable.");
            }
            return;
        }
        command.CommandText = """
            SELECT COUNT(*) FROM document_extraction_versions v JOIN document_fetch_captures c ON c.id=v.capture_id
            WHERE v.id=$version AND v.content_hash=$text_hash AND json_extract(c.metadata_json,'$.RawComplete')=$complete
                AND (v.extraction_status!='complete' OR ($complete=1 AND $truncated=0 AND $failed=0 AND $pending=0));
            """;
        command.Parameters.AddWithValue("$text_hash", ContentFingerprint.ComputeSha256Hex(text));
        command.Parameters.AddWithValue("$complete", manifest.SourceCaptureComplete ? 1 : 0);
        command.Parameters.AddWithValue("$truncated", manifest.Truncated ? 1 : 0);
        command.Parameters.AddWithValue("$failed", manifest.FailedPages);
        command.Parameters.AddWithValue("$pending", manifest.OcrPendingPages);
        if (Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken)) != 1)
        {
            throw new ArgumentException("Manifest disagrees with its immutable extraction/capture.");
        }
        command.CommandText = "INSERT INTO document_extraction_manifests VALUES($version,$format,$complete,$total,$processed,$failed,$pending,$truncated,$config)";
        command.Parameters.AddWithValue("$format", manifest.Format);
        command.Parameters.AddWithValue("$total", (object?)manifest.TotalPages ?? DBNull.Value);
        command.Parameters.AddWithValue("$processed", (object?)manifest.ProcessedPages ?? DBNull.Value);
        command.Parameters.AddWithValue("$config", manifest.ConfigurationHash);
        await command.ExecuteNonQueryAsync(cancellationToken);
        foreach (var page in manifest.Pages)
        {
            command.Parameters.Clear();
            command.CommandText = "INSERT INTO document_extraction_pages VALUES($version,$number,$outcome,$start,$end,$hash,$method)";
            command.Parameters.AddWithValue("$version", versionId);
            command.Parameters.AddWithValue("$number", page.Number);
            command.Parameters.AddWithValue("$outcome", page.Outcome);
            command.Parameters.AddWithValue("$start", page.StartUtf8Offset);
            command.Parameters.AddWithValue("$end", page.EndUtf8Offset);
            command.Parameters.AddWithValue("$hash", page.ContentHash);
            command.Parameters.AddWithValue("$method", page.Method);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        command.Parameters.Clear();
        command.CommandText = "INSERT INTO document_extraction_manifest_seals VALUES($version,$hash,$now)";
        command.Parameters.AddWithValue("$version", versionId);
        command.Parameters.AddWithValue("$hash", hash);
        command.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.UtcTicks);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
