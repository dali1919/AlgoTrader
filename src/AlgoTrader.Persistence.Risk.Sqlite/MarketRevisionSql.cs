namespace AlgoTrader.Infrastructure;

internal static class MarketRevisionSql
{
    public const string SchemaSql = """
        CREATE TABLE market_bar_revisions(
            sequence INTEGER PRIMARY KEY AUTOINCREMENT, id TEXT NOT NULL UNIQUE,
            symbol TEXT NOT NULL COLLATE NOCASE, bar_ticks INTEGER NOT NULL,
            provider TEXT NOT NULL COLLATE NOCASE, instrument_id TEXT NULL COLLATE NOCASE,
            catalog_version_id TEXT NULL, bar_size TEXT NOT NULL, adjustment TEXT NOT NULL,
            data_hash TEXT NOT NULL, payload_json TEXT NOT NULL CHECK(json_valid(payload_json)), captured_ticks INTEGER NOT NULL,
            FOREIGN KEY(catalog_version_id, instrument_id) REFERENCES catalog_instruments(catalog_version_id, id));
        CREATE INDEX ix_market_revision_key ON market_bar_revisions(symbol, bar_ticks, provider, sequence);
        CREATE INDEX ix_market_revision_capture ON market_bar_revisions(symbol, captured_ticks);
        CREATE TRIGGER immutable_market_revision BEFORE UPDATE ON market_bar_revisions
        BEGIN SELECT RAISE(ABORT, 'Price observations are immutable'); END;
        """;
    public const string AppendSql = """
        INSERT INTO market_bar_revisions(id,symbol,bar_ticks,provider,instrument_id,catalog_version_id,
            bar_size,adjustment,data_hash,payload_json,captured_ticks)
        SELECT $id,$symbol,$bar,$provider,$instrument,$catalog,$size,$adjustment,$hash,$json,$captured
        WHERE COALESCE((SELECT data_hash FROM market_bar_revisions
            WHERE symbol=$symbol AND bar_ticks=$bar AND provider=$provider
                AND instrument_id IS $instrument AND bar_size=$size AND adjustment=$adjustment
            ORDER BY sequence DESC LIMIT 1),'') != $hash;
        """;
    public const string ReadSql = """
        SELECT id,payload_json,data_hash,captured_ticks FROM market_bar_revisions r
        WHERE symbol=$symbol AND captured_ticks<=$known AND bar_ticks<=$known AND bar_ticks>=$from
            AND NOT EXISTS (SELECT 1 FROM market_bar_quarantine q
                WHERE q.symbol=r.symbol AND q.bar_ticks=r.bar_ticks AND q.observed_ticks<=$known)
        ORDER BY sequence LIMIT 100001;
        """;
    public const string DeleteAllSql = "DELETE FROM market_bar_revisions;";
}
