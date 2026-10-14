namespace AlgoTrader.Infrastructure;

internal static class CorporateSourceSql
{
    internal const string Schema = """
        CREATE TABLE equity_filing_versions(id TEXT PRIMARY KEY,issuer_id TEXT NOT NULL,accession TEXT NOT NULL,
            published_ticks INTEGER NOT NULL,recorded_ticks INTEGER NOT NULL,document_version_id INTEGER NOT NULL REFERENCES document_extraction_versions(id),
            facts_capture_id TEXT NOT NULL REFERENCES document_fetch_captures(id),submissions_capture_id TEXT NOT NULL REFERENCES document_fetch_captures(id),
            request_hash TEXT NOT NULL,payload_json TEXT NOT NULL CHECK(json_valid(payload_json)),content_hash TEXT NOT NULL);
        CREATE INDEX equity_filing_cutoff ON equity_filing_versions(issuer_id,published_ticks,recorded_ticks);
        CREATE TABLE equity_fact_values(filing_id TEXT NOT NULL REFERENCES equity_filing_versions(id),evidence_path TEXT NOT NULL,taxonomy TEXT NOT NULL,
            concept TEXT NOT NULL,unit TEXT NOT NULL,value TEXT NULL,period_start TEXT NULL,period_end TEXT NOT NULL,filed_date TEXT NOT NULL,
            PRIMARY KEY(filing_id,evidence_path));
        CREATE TRIGGER immutable_equity_filing_update BEFORE UPDATE ON equity_filing_versions BEGIN SELECT RAISE(ABORT,'Immutable official filing'); END;
        CREATE TRIGGER immutable_equity_filing_delete BEFORE DELETE ON equity_filing_versions BEGIN SELECT RAISE(ABORT,'Immutable official filing'); END;
        CREATE TRIGGER immutable_equity_fact_update BEFORE UPDATE ON equity_fact_values BEGIN SELECT RAISE(ABORT,'Immutable official financial fact'); END;
        CREATE TRIGGER immutable_equity_fact_delete BEFORE DELETE ON equity_fact_values BEGIN SELECT RAISE(ABORT,'Immutable official financial fact'); END;
        CREATE TRIGGER sealed_equity_facts BEFORE INSERT ON equity_fact_values
        WHEN (SELECT COUNT(*) FROM equity_fact_values WHERE filing_id=NEW.filing_id) >=
            (SELECT json_array_length(payload_json,'$.Facts') FROM equity_filing_versions WHERE id=NEW.filing_id)
        BEGIN SELECT RAISE(ABORT,'Published filing facts are immutable'); END;
        """;
}
