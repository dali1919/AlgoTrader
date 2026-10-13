using System.Globalization;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

public static class HistoricalDocumentResearchSql
{
    // Legacy Fed text has no proof of availability before collection. A version's
    // capture is an independent bound; the mutable current text is never substituted.
    public const string HistoricalDocumentsSql = """
        SELECT d.id || ':version:' || v.id AS id, d.source_url,
            d.published_at, utc_timestamp(MAX(utc_ticks(d.published_at), utc_ticks(v.captured_at))) AS available_at,
            v.text, d.publisher, 'article' AS kind, '[]' AS symbols_json, '[]' AS claims_json
        FROM historical_document_versions v
        JOIN historical_documents d ON d.id = v.document_id
        WHERE v.extraction_status = 'complete'
        UNION ALL
        SELECT d.id, d.source_url, d.published_at,
            CASE WHEN d.provider IN ('commoncrawl-warc', 'gdelt-events') THEN d.first_available_at
                ELSE utc_timestamp(MAX(utc_ticks(d.published_at), utc_ticks(d.first_available_at),
                    utc_ticks(d.discovered_at), utc_ticks(COALESCE(NULLIF(d.retrieved_at, ''), d.discovered_at))))
            END AS available_at,
            d.text, d.publisher,
            CASE WHEN d.provider = 'gdelt-events' THEN 'gdelt-metadata' ELSE 'article' END AS kind,
            '[]' AS symbols_json, '[]' AS claims_json
        FROM historical_documents d
        WHERE NOT EXISTS (SELECT 1 FROM historical_document_versions v WHERE v.document_id = d.id)
            AND d.extraction_status IN ('legacy', 'complete')
        """;

    public const string ResearchDocumentsSql = """
        SELECT id, source_url, published_at, available_at, text, publisher, kind, symbols_json, claims_json
        FROM document_snapshots
        UNION ALL
        SELECT id, source_url, published_at, available_at, text, publisher, kind, symbols_json, claims_json
        FROM (
        """ + HistoricalDocumentsSql + """
        ) historical
        WHERE NOT EXISTS (SELECT 1 FROM document_snapshots snapshot WHERE snapshot.id = historical.id)
        """;

    public const string ReadHistoricalDocumentsSql = """
        WITH docs AS (
        """ + HistoricalDocumentsSql + """
        )
        SELECT id, source_url, published_at, available_at, text, publisher
        FROM docs
        WHERE utc_ticks(available_at) <= $asof AND utc_ticks(published_at) <= utc_ticks(available_at)
            AND LENGTH(TRIM(text)) > 0
        ORDER BY utc_ticks(available_at) DESC, id
        LIMIT $limit;
        """;

    public static void RegisterTimestampFunctions(SqliteConnection connection)
    {
        // SQLite's Julian dates round sub-millisecond instants. Tick comparisons keep
        // exact cutoff boundaries and normalize legacy offset strings without rewriting them.
        connection.CreateFunction("utc_ticks", (string? value) => ParseUtcTicks(value), isDeterministic: true);
        connection.CreateFunction("utc_timestamp", (long? ticks) => ticks.HasValue
            ? new DateTimeOffset(ticks.Value, TimeSpan.Zero).ToString("O", CultureInfo.InvariantCulture)
            : null, isDeterministic: true);
    }

    private static long? ParseUtcTicks(string? value)
    {
        return DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var timestamp)
                ? timestamp.UtcDateTime.Ticks
                : null;
    }
}
