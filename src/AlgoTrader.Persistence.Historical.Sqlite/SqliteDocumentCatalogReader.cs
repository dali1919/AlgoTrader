using System.Globalization;
using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteDocumentCatalogReader(string connectionString) : IDocumentCatalogReader
{
    private const string SelectionSql = """
        WITH available AS (
            SELECT v.*,v.document_id || ':extraction:' || v.id AS version_id,
                MAX(utc_ticks(v.published_at),utc_ticks(v.first_available_at),utc_ticks(v.captured_at)) AS available_ticks
            FROM document_extraction_versions v
            WHERE ($provider IS NULL OR v.provider=$provider) AND ($url IS NULL OR v.source_url=$url)),
        ranked AS (
            SELECT *,ROW_NUMBER() OVER(PARTITION BY document_id ORDER BY available_ticks DESC,id DESC) AS position
            FROM available WHERE available_ticks<=$asof),
        selected AS (
            SELECT * FROM ranked WHERE ($history=1 OR position=1)
                AND ($status IS NULL OR extraction_status=$status)
                AND ($from IS NULL OR utc_ticks(published_at)>=$from)
                AND ($to IS NULL OR utc_ticks(published_at)<=$to))
        """;

    public async Task<DocumentCatalogPage> ReadAsync(DocumentCatalogQuery query, CancellationToken cancellationToken)
    {
        query.Validate(10200);
        var cursor = query.Cursor is null ? null : DocumentCatalogCursor.Decode(query.Cursor);
        if (cursor is not null)
        {
            query = query with
            {
                AsOfUtc = new(cursor.AsOfTicks, TimeSpan.Zero)
            };
        }
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(cancellationToken);
        HistoricalDocumentResearchSql.RegisterTimestampFunctions(db);
        db.CreateCollation("document_version_id", string.CompareOrdinal);
        await using var transaction = (SqliteTransaction)await db.BeginTransactionAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$provider", (object?)query.Provider ?? DBNull.Value);
        command.Parameters.AddWithValue("$url", (object?)query.SourceUrl ?? DBNull.Value);
        command.Parameters.AddWithValue("$asof", query.AsOfUtc.UtcTicks);
        command.Parameters.AddWithValue("$history", query.IncludeHistory);
        command.Parameters.AddWithValue("$status", (object?)query.Status ?? DBNull.Value);
        command.Parameters.AddWithValue("$from", (object?)query.PublishedFromUtc?.UtcTicks ?? DBNull.Value);
        command.Parameters.AddWithValue("$to", (object?)query.PublishedToUtc?.UtcTicks ?? DBNull.Value);
        command.CommandText = SelectionSql + "SELECT extraction_status,COUNT(*) FROM selected GROUP BY extraction_status;";
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                counts.Add(reader.GetString(0), reader.GetInt32(1));
            }
        }
        command.CommandText = SelectionSql + """
            SELECT s.document_id,s.version_id,s.provider,s.source_url,s.publisher,s.published_at,s.captured_at,
                s.first_available_at,s.available_ticks,s.document_type,s.extraction_status,s.content_hash,s.extractor_version,
                s.position,m.version_id,m.ocr_pending_pages,m.failed_pages,m.truncated,m.source_capture_complete,s.availability_basis,s.publication_basis
            FROM selected s LEFT JOIN document_extraction_manifests m ON m.version_id=s.id
            WHERE $cursor_ticks IS NULL OR s.available_ticks<$cursor_ticks
                OR (s.available_ticks=$cursor_ticks AND ($owner>$cursor_scope
                    OR ($owner=$cursor_scope AND s.version_id COLLATE document_version_id>$cursor_id)))
            ORDER BY s.available_ticks DESC,s.version_id COLLATE document_version_id LIMIT $limit OFFSET $offset;
            """;
        command.Parameters.AddWithValue("$cursor_ticks", (object?)cursor?.AvailableTicks ?? DBNull.Value);
        command.Parameters.AddWithValue("$cursor_scope", (object?)cursor?.Scope ?? DBNull.Value);
        command.Parameters.AddWithValue("$cursor_id", (object?)cursor?.VersionId ?? DBNull.Value);
        command.Parameters.AddWithValue("$owner", query.Scope ?? "");
        command.Parameters.AddWithValue("$limit", query.Limit + 1);
        command.Parameters.AddWithValue("$offset", query.Offset);
        var entries = new List<DocumentCatalogEntry>();
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                var status = reader.GetString(10);
                var reasons = ReadReasons(reader, status);
                entries.Add(new("", reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetString(4),
                    DateTimeOffset.Parse(reader.GetString(5), CultureInfo.InvariantCulture), DateTimeOffset.Parse(reader.GetString(6), CultureInfo.InvariantCulture),
                    DateTimeOffset.Parse(reader.GetString(7), CultureInfo.InvariantCulture), new(reader.GetInt64(8), TimeSpan.Zero),
                    reader.GetString(9), status, reader.GetString(11), reader.GetString(12), reader.GetInt32(13) == 1, reasons, reader.GetString(19), reader.GetString(20)));
            }
        }
        await transaction.CommitAsync(cancellationToken);
        var more = entries.Count > query.Limit;
        var page = entries.Take(query.Limit).ToArray();
        var last = page.LastOrDefault();
        var next = more && last is not null && query.Scope is not null
            ? new DocumentCatalogCursor(last.AvailableAt.UtcTicks, query.Scope, last.VersionId, query.AsOfUtc.UtcTicks).Encode() : null;
        return new(page, counts.Values.Sum(), query.Offset, query.Limit, counts, more, next);
    }

    private static string[] ReadReasons(SqliteDataReader reader, string status)
    {
        var reasons = new List<string>();
        if (status == "landing_page_only")
        {
            reasons.Add("LandingPageOnly");
        }
        if (status == "failed")
        {
            reasons.Add("ExtractionFailed");
        }
        if (reader.IsDBNull(14))
        {
            reasons.Add("MissingCompletenessManifest");
        }
        else
        {
            if (reader.GetInt32(15) > 0)
            {
                reasons.Add("OcrRequired");
            }
            if (reader.GetInt32(16) > 0)
            {
                reasons.Add("FailedPages");
            }
            if (reader.GetBoolean(17))
            {
                reasons.Add("Truncated");
            }
            if (!reader.GetBoolean(18))
            {
                reasons.Add("IncompleteSourceCapture");
            }
        }
        if (status == "partial" && reasons.Count == 0)
        {
            reasons.Add("PartialExtraction");
        }
        return reasons.ToArray();
    }
}
