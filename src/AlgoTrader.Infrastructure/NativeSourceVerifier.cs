using System.IO.Compression;
using System.Text.Json;
using AlgoTrader.DocumentProcessing;
using AlgoTrader.Domain;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

internal static class NativeSourceVerifier
{
    internal static async Task VerifyAsync(SqliteConnection db, SqliteTransaction transaction, string connectionString,
        AnalysisContext context, AnalysisDataReference input, CancellationToken cancellationToken)
    {
        if (input.Family != "news-event")
        {
            await NativeDomainSourceVerifier.VerifyAsync(db, transaction, connectionString, context, input, cancellationToken);
            return;
        }
        if (input.Family == "news-event")
        {
            await using var command = db.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "SELECT payload_json,content_hash,available_ticks,observed_ticks FROM news_event_versions WHERE id=$id";
            command.Parameters.AddWithValue("$id", input.VersionId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                throw new ArgumentException("Native news input version is missing.");
            }
            var json = reader.GetString(0);
            if (ContentFingerprint.ComputeSha256Hex(json) != reader.GetString(1))
            {
                throw new InvalidDataException("Native source payload checksum mismatch.");
            }
            var source = JsonSerializer.Deserialize<NativeNewsEvent>(json) ?? throw new InvalidDataException("Native news source is absent.");
            if (source.VersionId != input.VersionId || ContentFingerprint.ComputeSha256Hex(source.RawLine) != source.VersionId
                || input.ContentHash != reader.GetString(1) || input.AvailableAtUtc.UtcTicks != reader.GetInt64(2)
                || source.AvailableAtUtc.UtcTicks != reader.GetInt64(2) || source.RecordedAtUtc.UtcTicks != reader.GetInt64(3)
                || reader.GetInt64(2) > context.AsOfUtc.UtcTicks
                || context.TemporalMode == "StrictObservedAsOf" && reader.GetInt64(3) > context.AsOfUtc.UtcTicks)
            {
                throw new ArgumentException("Native news input differs from its declared hash, availability or temporal mode.");
            }
            var capture = await new SqliteDocumentProvenanceStore(connectionString).GetCaptureAsync(source.CaptureId, cancellationToken);
            if (capture is not { RawComplete: true, RawBytes: not null, Error: null } || capture.CapturedAt != source.CapturedAtUtc
                || new Uri(capture.SourceUrl).Host != "data.gdeltproject.org")
            {
                throw new ArgumentException("Native event has no verified archive capture.");
            }
            using var bytes = new MemoryStream(capture.RawBytes, false);
            using var archive = new ZipArchive(bytes, ZipArchiveMode.Read);
            var entry = archive.Entries.SingleOrDefault(item => item.FullName.EndsWith(".CSV", StringComparison.OrdinalIgnoreCase));
            if (entry is null || entry.Length > 512L * 1024 * 1024)
            {
                throw new ArgumentException("Native event archive is unavailable or outside the source profile.");
            }
            await using var stream = entry.Open();
            using var rows = new StreamReader(stream);
            for (var ordinal = 0; ordinal < 100000; ordinal++)
            {
                var line = await rows.ReadLineAsync(cancellationToken);
                if (line is null)
                {
                    break;
                }
                if (line.Length > 50000)
                {
                    throw new ArgumentException("Native event archive contains an oversized row.");
                }
                if (line == source.RawLine)
                {
                    return;
                }
            }
            throw new ArgumentException("Native event row is absent from its retained archive.");
        }
        throw new ArgumentException("This native source family is not yet registered for verified snapshots.");
    }
}
