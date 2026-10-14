using System.Globalization;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

public static class HistoricalDocumentResearchSql
{
    // Version metadata is frozen independently of the mutable document projection.
    // Legacy version metadata observed during upgrade cannot be backdated to its capture.
    public const string HistoricalDocumentsSql = """
        SELECT v.document_id || ':extraction:' || v.id AS id, v.source_url,
            v.published_at, v.first_available_at AS available_at,
            v.text, v.publisher,
            CASE WHEN v.document_type = 'gdelt-metadata' OR v.provider = 'gdelt-events' THEN 'gdelt-metadata' ELSE 'article' END AS kind,
            '[]' AS symbols_json, '[]' AS claims_json
        FROM document_extraction_versions v
        WHERE v.extraction_status = 'complete' AND utc_ticks(v.first_available_at) >= utc_ticks(v.captured_at)
        UNION ALL
        SELECT v.document_id || ':version:' || v.id AS id, p.source_url,
            p.published_at, p.first_available_at AS available_at,
            v.text, p.publisher, 'article' AS kind, '[]' AS symbols_json, '[]' AS claims_json
        FROM historical_document_versions v JOIN legacy_document_version_provenance p ON p.version_id=v.id
        WHERE v.extraction_status = 'complete' AND p.availability_basis != 'legacy-unproven'
            AND utc_ticks(p.first_available_at) >= utc_ticks(v.captured_at)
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
            AND NOT EXISTS (SELECT 1 FROM document_extraction_versions v WHERE v.document_id = d.id)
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
            AND (LENGTH(TRIM(text)) > 0 OR EXISTS(SELECT 1 FROM document_extraction_versions x
                WHERE x.document_id || ':extraction:' || x.id=docs.id AND x.text_storage_mode='external'))
        ORDER BY utc_ticks(available_at) DESC, id
        LIMIT $limit;
        """;

    public const string ReadHistoricalDocumentsWithKindSql = """
        WITH docs AS (
        """ + HistoricalDocumentsSql + """
        )
        SELECT id, source_url, published_at, available_at, text, publisher, kind
        FROM docs
        WHERE utc_ticks(available_at) <= $asof AND utc_ticks(published_at) <= utc_ticks(available_at)
            AND (LENGTH(TRIM(text)) > 0 OR EXISTS(SELECT 1 FROM document_extraction_versions x
                WHERE x.document_id || ':extraction:' || x.id=docs.id AND x.text_storage_mode='external'))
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
