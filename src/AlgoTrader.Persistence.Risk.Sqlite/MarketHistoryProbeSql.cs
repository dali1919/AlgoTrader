namespace AlgoTrader.Infrastructure;

internal static class MarketHistoryProbeSql
{
    internal const string Schema = """
        CREATE TABLE IF NOT EXISTS market_history_probes(
            source_key TEXT NOT NULL, from_day INTEGER NOT NULL, to_day INTEGER NOT NULL,
            observed_ticks INTEGER NOT NULL, retry_ticks INTEGER NOT NULL,
            PRIMARY KEY(source_key,from_day,to_day),
            CHECK(to_day>=from_day), CHECK(retry_ticks>observed_ticks));
        """;
    internal const string Read = "SELECT from_day,to_day,observed_ticks,retry_ticks FROM market_history_probes WHERE source_key=$key ORDER BY from_day";
    internal const string Save = """
        INSERT INTO market_history_probes VALUES($key,$from,$to,$observed,$retry)
        ON CONFLICT(source_key,from_day,to_day) DO UPDATE SET observed_ticks=excluded.observed_ticks,retry_ticks=excluded.retry_ticks;
        """;
    internal const string Clear = "DELETE FROM market_history_probes";
}
