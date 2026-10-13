namespace AlgoTrader.Infrastructure;

internal static class DocumentIngestionSql
{
    internal const string TablesSql = """
        CREATE TABLE document_ingestion_runs(
            id TEXT PRIMARY KEY NOT NULL,provider TEXT NOT NULL,operation TEXT NOT NULL,
            settings_json TEXT NOT NULL CHECK(json_valid(settings_json)),started_ticks INTEGER NOT NULL);
        CREATE TABLE document_ingestion_items(
            id TEXT PRIMARY KEY NOT NULL,run_id TEXT NOT NULL REFERENCES document_ingestion_runs(id),
            kind TEXT NOT NULL,source_url TEXT NOT NULL,payload_json TEXT NOT NULL CHECK(json_valid(payload_json)),
            parent_item_id TEXT NULL REFERENCES document_ingestion_items(id),started_ticks INTEGER NOT NULL);
        CREATE INDEX ix_document_ingestion_run_items ON document_ingestion_items(run_id,id);
        CREATE TABLE document_ingestion_captures(
            item_id TEXT PRIMARY KEY NOT NULL REFERENCES document_ingestion_items(id),
            capture_id TEXT NOT NULL REFERENCES document_fetch_captures(id));
        CREATE TABLE document_ingestion_outcomes(
            item_id TEXT PRIMARY KEY NOT NULL REFERENCES document_ingestion_items(id),
            status TEXT NOT NULL CHECK(status IN ('accepted','quarantined','empty','capped')),
            reason TEXT NULL,finished_ticks INTEGER NOT NULL,
            CHECK(status='accepted' OR reason IS NOT NULL));
        CREATE TABLE document_ingestion_outputs(
            item_id TEXT NOT NULL REFERENCES document_ingestion_items(id),
            document_id TEXT NOT NULL REFERENCES historical_documents(id),
            version_id INTEGER NULL REFERENCES document_extraction_versions(id),
            PRIMARY KEY(item_id,document_id));
        CREATE TABLE document_ingestion_run_results(
            run_id TEXT PRIMARY KEY NOT NULL REFERENCES document_ingestion_runs(id),finished_ticks INTEGER NOT NULL);
        CREATE TRIGGER complete_ingestion_run BEFORE INSERT ON document_ingestion_run_results
        WHEN EXISTS(SELECT 1 FROM document_ingestion_items i WHERE i.run_id=NEW.run_id
            AND NOT EXISTS(SELECT 1 FROM document_ingestion_outcomes o WHERE o.item_id=i.id))
        BEGIN SELECT RAISE(ABORT,'Ingestion run still has pending items'); END;
        CREATE TRIGGER closed_ingestion_run BEFORE INSERT ON document_ingestion_items
        WHEN EXISTS(SELECT 1 FROM document_ingestion_run_results r WHERE r.run_id=NEW.run_id)
        BEGIN SELECT RAISE(ABORT,'Ingestion run is already closed'); END;
        """;

    internal static string SchemaSql => TablesSql + string.Join("\n", new[]
    {
        "runs", "items", "captures", "outcomes", "outputs", "run_results"
    }.SelectMany(name => new[] { "UPDATE", "DELETE" }.Select(operation =>
        $"CREATE TRIGGER immutable_ingestion_{name}_{operation} BEFORE {operation} ON document_ingestion_{name} BEGIN SELECT RAISE(ABORT,'Immutable ingestion journal'); END;")));

    internal const string ItemSelectSql = """
        SELECT i.id,i.run_id,i.kind,i.source_url,i.payload_json,i.parent_item_id,c.capture_id,
            COALESCE(o.status,'pending'),o.reason
        FROM document_ingestion_items i LEFT JOIN document_ingestion_captures c ON c.item_id=i.id
        LEFT JOIN document_ingestion_outcomes o ON o.item_id=i.id
        """;

    internal const string SealOutputsSql = """
        CREATE TRIGGER reject_quarantined_output BEFORE INSERT ON document_ingestion_outputs
        WHEN EXISTS(SELECT 1 FROM document_ingestion_outcomes o WHERE o.item_id=NEW.item_id AND o.status!='accepted')
        BEGIN SELECT RAISE(ABORT,'Quarantined items cannot publish outputs'); END;
        CREATE TRIGGER sealed_ingestion_output BEFORE INSERT ON document_ingestion_outputs
        WHEN EXISTS(SELECT 1 FROM document_ingestion_outcomes o WHERE o.item_id=NEW.item_id)
            AND NOT EXISTS(SELECT 1 FROM document_ingestion_outputs z WHERE z.item_id=NEW.item_id
                AND z.document_id=NEW.document_id AND z.version_id IS NEW.version_id)
        BEGIN SELECT RAISE(ABORT,'Completed output lineage is sealed'); END;
        CREATE TRIGGER valid_ingestion_version BEFORE INSERT ON document_ingestion_outputs
        WHEN NEW.version_id IS NOT NULL AND NOT EXISTS(SELECT 1 FROM document_extraction_versions v
            WHERE v.id=NEW.version_id AND v.document_id=NEW.document_id AND v.extraction_status='complete')
        BEGIN SELECT RAISE(ABORT,'Output must reference the matching complete version'); END;
        """;
}
