using System.Text.Json;
using AlgoTrader.Application.Ports;
using AlgoTrader.DocumentProcessing;
using AlgoTrader.Domain;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteDocumentManifestReader(string connectionString) : IDocumentManifestReader
{
    public async Task<DocumentExtractionManifest?> ReadManifestAsync(string versionId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(versionId);
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = """
            SELECT v.id,m.format,m.source_capture_complete,m.total_pages,m.processed_pages,m.failed_pages,m.ocr_pending_pages,
                m.truncated,m.configuration_hash,s.content_hash,v.content_hash
            FROM document_extraction_versions v JOIN document_extraction_manifests m ON m.version_id=v.id
            JOIN document_extraction_manifest_seals s ON s.version_id=v.id
            WHERE v.document_id || ':extraction:' || v.id=$id;
            """;
        command.Parameters.AddWithValue("$id", versionId);
        DocumentExtractionManifest manifest;
        long version;
        string seal;
        string textHash;
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken))
            {
                return null;
            }
            version = reader.GetInt64(0);
            manifest = new(reader.GetString(1), reader.GetInt64(2) == 1, reader.IsDBNull(3) ? null : reader.GetInt32(3),
                reader.IsDBNull(4) ? null : reader.GetInt32(4), reader.GetInt32(5), reader.GetInt32(6), reader.GetInt64(7) == 1, reader.GetString(8), []);
            seal = reader.GetString(9);
            textHash = reader.GetString(10);
        }
        command.CommandText = "SELECT page_number,outcome,start_utf8_offset,end_utf8_offset,content_hash,method FROM document_extraction_pages WHERE version_id=$version ORDER BY page_number";
        command.Parameters.AddWithValue("$version", version);
        var pages = new List<DocumentExtractionPage>();
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                pages.Add(new(reader.GetInt32(0), reader.GetString(1), reader.GetInt64(2), reader.GetInt64(3), reader.GetString(4), reader.GetString(5)));
            }
        }
        manifest = manifest with
        {
            Pages = pages.ToArray()
        };
        if (ContentFingerprint.ComputeSha256Hex(JsonSerializer.Serialize(manifest) + "|" + textHash) != seal
            || manifest.ProcessedPages != (manifest.TotalPages is null ? null : (int?)pages.Count)
            || manifest.FailedPages != pages.Count(page => page.Outcome == "failed")
            || manifest.OcrPendingPages != pages.Count(page => page.Outcome == "ocr_required"))
        {
            throw new InvalidDataException("Extraction completeness manifest checksum mismatch.");
        }
        await using var text = await new VerifiedDocumentContentReader(connectionString).OpenFullTextUtf8Async(versionId, cancellationToken);
        await text.CopyToAsync(Stream.Null, cancellationToken);
        return manifest;
    }
}
