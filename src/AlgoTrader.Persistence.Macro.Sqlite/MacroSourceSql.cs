namespace AlgoTrader.Infrastructure;

internal static class MacroSourceSql
{
    internal const string Schema = """
        CREATE TABLE macro_source_versions(id TEXT PRIMARY KEY,series TEXT NOT NULL,observation_date TEXT NOT NULL,
            available_ticks INTEGER NOT NULL,observed_ticks INTEGER NOT NULL,payload_json TEXT NOT NULL CHECK(json_valid(payload_json)),content_hash TEXT NOT NULL);
        CREATE INDEX macro_source_cutoff ON macro_source_versions(series,available_ticks,observed_ticks);
        CREATE TRIGGER immutable_macro_source_update BEFORE UPDATE ON macro_source_versions BEGIN SELECT RAISE(ABORT,'Immutable macro vintage'); END;
        CREATE TRIGGER immutable_macro_source_delete BEFORE DELETE ON macro_source_versions BEGIN SELECT RAISE(ABORT,'Immutable macro vintage'); END;
        """;
}
