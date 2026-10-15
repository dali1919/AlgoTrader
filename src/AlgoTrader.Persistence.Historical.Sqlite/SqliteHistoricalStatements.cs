namespace AlgoTrader.Infrastructure;

internal static class SqliteHistoricalStatements
{
    public const string InitializeSchemaSql = """
        CREATE TABLE IF NOT EXISTS historical_events(
            id TEXT PRIMARY KEY,
            category TEXT NOT NULL,
            region TEXT NOT NULL,
            occurred_at TEXT NOT NULL,
            first_known_at TEXT NOT NULL,
            severity REAL NOT NULL,
            surprise REAL,
            source_url TEXT NOT NULL,
            description TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS historical_bars(
            symbol TEXT NOT NULL,
            ts TEXT NOT NULL,
            close REAL NOT NULL CHECK(close > 0),
            provider TEXT NOT NULL DEFAULT 'Unknown',
            PRIMARY KEY(symbol, ts));
        CREATE TABLE IF NOT EXISTS historical_bar_quarantine(
            payload_json TEXT NOT NULL, reason TEXT NOT NULL, observed_at TEXT NOT NULL,
            PRIMARY KEY(payload_json, reason));
        CREATE TABLE IF NOT EXISTS historical_contexts(
            event_id TEXT PRIMARY KEY,
            inflation REAL,
            policy_rate REAL,
            volatility REAL,
            expected_probability REAL,
            regime TEXT,
            FOREIGN KEY(event_id) REFERENCES historical_events(id));
        CREATE INDEX IF NOT EXISTS idx_events_known
            ON historical_events(first_known_at);
        """;

    public const string GetHistoricalBarColumnsSql =
        "PRAGMA table_info(historical_bars);";

    public const string AddHistoricalBarProviderColumnSql = """
        ALTER TABLE historical_bars
        ADD COLUMN provider TEXT NOT NULL DEFAULT 'Unknown';
        """;

    public const string UpsertEventSql = """
        INSERT INTO historical_events(
            id, category, region, occurred_at, first_known_at, severity,
            surprise, source_url, description)
        VALUES($id, $cat, $region, $occurred, $known, $severity, $surprise, $url, $desc)
        ON CONFLICT(id) DO UPDATE SET
            category = excluded.category,
            region = excluded.region,
            occurred_at = excluded.occurred_at,
            first_known_at = excluded.first_known_at,
            severity = excluded.severity,
            surprise = excluded.surprise,
            source_url = excluded.source_url,
            description = excluded.description;
        """;

    public const string InsertMissingBarsSql = """
        INSERT INTO historical_bars(symbol, ts, close, provider)
        VALUES($symbol, $timestamp, $close, $provider)
        ON CONFLICT(symbol, ts) DO NOTHING;
        """;

    public const string UpsertBarsSql = """
        INSERT INTO historical_bars(symbol, ts, close, provider)
        VALUES($symbol, $timestamp, $close, $provider)
        ON CONFLICT(symbol, ts) DO UPDATE SET
            close = excluded.close,
            provider = excluded.provider;
        """;

    public const string DeleteAllBarsSql = "DELETE FROM historical_bars;";

    public const string UpsertContextSql = """
        INSERT INTO historical_contexts(
            event_id, inflation, policy_rate, volatility, expected_probability, regime)
        VALUES($id, $i, $p, $v, $e, $r)
        ON CONFLICT(event_id) DO UPDATE SET
            inflation = excluded.inflation,
            policy_rate = excluded.policy_rate,
            volatility = excluded.volatility,
            expected_probability = excluded.expected_probability,
            regime = excluded.regime;
        """;

    public const string GetEventsBeforeSql = """
        SELECT id, category, region, occurred_at, first_known_at, severity,
            surprise, source_url, description
        FROM historical_events
        WHERE first_known_at < $asof
        ORDER BY first_known_at;
        """;

    public const string GetBarsBeforeSql = """
        SELECT symbol, ts, close, provider
        FROM historical_bars
        WHERE symbol = $s AND ts < $asof
        ORDER BY ts;
        """;

    public const string GetContextByEventIdSql = """
        SELECT inflation, policy_rate, volatility, expected_probability, regime
        FROM historical_contexts
        WHERE event_id = $id;
        """;
}
