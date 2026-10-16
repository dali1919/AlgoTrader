namespace AlgoTrader.Infrastructure;

internal static class TradingCalendarSql
{
    public const string SchemaSql = """
        CREATE TABLE trading_calendar_versions(
            id TEXT PRIMARY KEY NOT NULL, calendar_id TEXT NOT NULL COLLATE NOCASE,
            window_from TEXT NOT NULL, window_to TEXT NOT NULL CHECK(window_to>=window_from),
            payload_json TEXT NOT NULL CHECK(json_valid(payload_json)), content_hash TEXT NOT NULL,
            created_at TEXT NOT NULL);
        CREATE INDEX ix_calendar_windows ON trading_calendar_versions(calendar_id, window_from, window_to, created_at);
        CREATE TABLE trading_calendar_days(
            version_id TEXT NOT NULL REFERENCES trading_calendar_versions(id), session_date TEXT NOT NULL,
            open_utc TEXT NULL, close_utc TEXT NULL, closure_reason TEXT NULL,
            PRIMARY KEY(version_id, session_date),
            CHECK((open_utc IS NULL AND close_utc IS NULL AND closure_reason IS NOT NULL AND LENGTH(TRIM(closure_reason))>0)
                OR (open_utc IS NOT NULL AND close_utc IS NOT NULL AND close_utc>open_utc AND closure_reason IS NULL)));
        CREATE TRIGGER immutable_trading_calendar BEFORE UPDATE ON trading_calendar_versions
        BEGIN SELECT RAISE(ABORT, 'Calendar versions are immutable'); END;
        """;
    public const string InsertVersionSql = """
        INSERT INTO trading_calendar_versions(id, calendar_id, window_from, window_to, payload_json, content_hash, created_at)
        VALUES($id, $calendar, $from, $to, $json, $hash, $created) ON CONFLICT(id) DO NOTHING;
        """;
    public const string ReadByIdSql = "SELECT payload_json, content_hash FROM trading_calendar_versions WHERE id=$id;";
    public const string ReadCoveringSql = """
        SELECT payload_json, content_hash FROM trading_calendar_versions
        WHERE calendar_id=$calendar AND window_from<=$from AND window_to>=$to
        ORDER BY created_at DESC, id DESC LIMIT 1;
        """;
    public const string ReadIntersectingSql = """
        SELECT payload_json, content_hash FROM trading_calendar_versions
        WHERE calendar_id=$calendar AND window_from<=$to AND window_to>=$from
        ORDER BY created_at DESC, id DESC;
        """;
    public const string InsertDaysSql = """
        INSERT INTO trading_calendar_days
        SELECT $id, json_extract(value,'$.Date'), json_extract(value,'$.OpenUtc'),
            json_extract(value,'$.CloseUtc'), json_extract(value,'$.ClosureReason') FROM json_each($json,'$.Days');
        """;
}
