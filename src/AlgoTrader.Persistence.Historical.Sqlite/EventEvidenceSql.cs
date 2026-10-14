namespace AlgoTrader.Infrastructure;

internal static class EventEvidenceSql
{
    internal const string SchemaSql = """
        CREATE TABLE event_evidence_validations(
            id TEXT PRIMARY KEY NOT NULL, event_id TEXT NOT NULL, category TEXT NOT NULL,
            occurred INTEGER NOT NULL CHECK(occurred IN (0,1)), reviewed_ticks INTEGER NOT NULL,
            recorded_ticks INTEGER NOT NULL CHECK(recorded_ticks >= reviewed_ticks),
            request_json TEXT NOT NULL CHECK(json_valid(request_json)), payload_json TEXT NOT NULL CHECK(json_valid(payload_json)),
            content_hash TEXT NOT NULL);
        CREATE TABLE event_validation_evidence(
            validation_id TEXT NOT NULL REFERENCES event_evidence_validations(id), document_version_id TEXT NOT NULL,
            source_url TEXT NOT NULL, published_ticks INTEGER NOT NULL, available_ticks INTEGER NOT NULL CHECK(available_ticks >= published_ticks),
            content_hash TEXT NOT NULL CHECK(LENGTH(content_hash)=64), excerpt TEXT NOT NULL CHECK(LENGTH(TRIM(excerpt))>0),
            PRIMARY KEY(validation_id,document_version_id));
        CREATE INDEX idx_event_validation_identity ON event_evidence_validations(event_id,recorded_ticks);
        CREATE TRIGGER event_evidence_availability BEFORE INSERT ON event_validation_evidence
        WHEN NEW.available_ticks > (SELECT reviewed_ticks FROM event_evidence_validations WHERE id=NEW.validation_id)
        BEGIN SELECT RAISE(ABORT,'Evidence unavailable at review'); END;
        CREATE TRIGGER sealed_event_evidence BEFORE INSERT ON event_validation_evidence
        WHEN (SELECT COUNT(*) FROM event_validation_evidence WHERE validation_id=NEW.validation_id) >= (
            SELECT json_array_length(payload_json,'$.Evidence') FROM event_evidence_validations WHERE id=NEW.validation_id)
        BEGIN SELECT RAISE(ABORT,'Immutable completed validation evidence'); END;
        CREATE TRIGGER immutable_event_validation_update BEFORE UPDATE ON event_evidence_validations
        BEGIN SELECT RAISE(ABORT,'Immutable event validation'); END;
        CREATE TRIGGER immutable_event_validation_delete BEFORE DELETE ON event_evidence_validations
        BEGIN SELECT RAISE(ABORT,'Immutable event validation'); END;
        CREATE TRIGGER immutable_event_evidence_update BEFORE UPDATE ON event_validation_evidence
        BEGIN SELECT RAISE(ABORT,'Immutable frozen evidence'); END;
        CREATE TRIGGER immutable_event_evidence_delete BEFORE DELETE ON event_validation_evidence
        BEGIN SELECT RAISE(ABORT,'Immutable frozen evidence'); END;
        """;
    internal const string ReadSql = "SELECT payload_json,content_hash,request_json FROM event_evidence_validations WHERE id=$id;";
    internal const string InsertSql = """
        INSERT INTO event_evidence_validations(id,event_id,category,occurred,reviewed_ticks,recorded_ticks,request_json,payload_json,content_hash)
        VALUES($id,$event,$category,$occurred,$reviewed,$recorded,$request,$payload,$hash);
        """;
    internal const string InsertEvidenceSql = """
        INSERT INTO event_validation_evidence(validation_id,document_version_id,source_url,published_ticks,available_ticks,content_hash,excerpt)
        SELECT $id,json_extract(value,'$.DocumentVersionId'),json_extract(value,'$.SourceUrl'),
            utc_ticks(json_extract(value,'$.PublishedAt')),utc_ticks(json_extract(value,'$.AvailableAt')),
            json_extract(value,'$.ContentHash'),json_extract(value,'$.Excerpt') FROM json_each($payload,'$.Evidence');
        """;
    internal const string ReadSourceSql = """
        WITH docs AS (
        """ + HistoricalDocumentResearchSql.ResearchDocumentsSql + """
        )
        SELECT d.id,d.source_url,d.published_at,d.available_at,d.text,
            COALESCE((SELECT content_hash FROM document_snapshots s WHERE s.id=d.id),
                (SELECT content_hash FROM historical_document_versions v WHERE v.document_id || ':version:' || v.id=d.id),
                (SELECT content_hash FROM document_extraction_versions v WHERE v.document_id || ':extraction:' || v.id=d.id),'')
        FROM docs d WHERE d.id=$document AND d.kind='article'
            AND utc_ticks(d.published_at) <= utc_ticks(d.available_at) AND utc_ticks(d.available_at) <= $reviewed
            AND (LENGTH(TRIM(d.text))>0 OR EXISTS(SELECT 1 FROM document_extraction_versions x
                WHERE x.document_id || ':extraction:' || x.id=d.id AND x.text_storage_mode='external')) LIMIT 2;
        """;
}
