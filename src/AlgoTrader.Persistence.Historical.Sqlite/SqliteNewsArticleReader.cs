using System.Globalization;
using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteNewsArticleReader(string connectionString) : INewsArticleReader
{
    public async Task<NewsArticleSource?> ReadArticleAsync(string eventVersionId, DateTimeOffset asOfUtc, string temporalMode, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(eventVersionId) || temporalMode is not ("StrictObservedAsOf" or "HistoricalReconstruction"))
        {
            throw new ArgumentException("Invalid article scope or temporal mode.");
        }
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(cancellationToken);
        HistoricalDocumentResearchSql.RegisterTimestampFunctions(db);
        await using var command = db.CreateCommand();
        command.CommandText = """
            SELECT a.id,a.url FROM news_event_versions e JOIN news_event_article_links l ON l.event_version_id=e.id
            JOIN news_article_refs a ON a.id=l.article_id
            WHERE e.id=$event AND e.available_ticks<=$asof AND ($strict=0 OR e.observed_ticks<=$asof);
            """;
        command.Parameters.AddWithValue("$event", eventVersionId);
        command.Parameters.AddWithValue("$asof", asOfUtc.UtcTicks);
        command.Parameters.AddWithValue("$strict", temporalMode == "StrictObservedAsOf" ? 1 : 0);
        string articleId;
        string url;
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken))
            {
                return null;
            }
            articleId = reader.GetString(0);
            url = reader.GetString(1);
        }
        command.CommandText = """
            SELECT v.document_id || ':extraction:' || v.id,v.content_hash,v.extraction_status,v.first_available_at,
                MAX(c.captured_ticks,s.recorded_ticks) FROM news_article_document_links l
            JOIN document_extraction_versions v ON v.id=l.version_id JOIN document_fetch_captures c ON c.id=v.capture_id
            JOIN document_extraction_manifest_seals s ON s.version_id=v.id
            WHERE l.article_id=$article AND utc_ticks(v.first_available_at)<=$asof
                AND ($strict=0 OR MAX(c.captured_ticks,s.recorded_ticks)<=$asof)
            ORDER BY utc_ticks(v.first_available_at) DESC,v.id DESC LIMIT 1;
            """;
        command.Parameters.AddWithValue("$article", articleId);
        NewsArticleSource source;
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken))
            {
                return new(articleId, url, null, "unavailable", "NoEligibleArchivedArticle;live-fetch-is-not-a-historical-fallback", null, null, null);
            }
            source = new(articleId, url, reader.GetString(0), reader.GetString(2), reader.GetString(2) == "complete" ? null : "IncompleteArchivedExtraction",
                reader.GetString(1), DateTimeOffset.Parse(reader.GetString(3), CultureInfo.InvariantCulture), new(reader.GetInt64(4), TimeSpan.Zero));
        }
        var manifest = await new SqliteDocumentManifestReader(connectionString).ReadManifestAsync(source.TextVersionId!, cancellationToken);
        if (manifest is null || !manifest.SourceCaptureComplete || manifest.Truncated || manifest.FailedPages > 0 || manifest.OcrPendingPages > 0)
        {
            source = source with
            {
                Status = "partial",
                Reason = "UnresolvedArchivedExtractionGaps"
            };
        }
        return source;
    }
}
