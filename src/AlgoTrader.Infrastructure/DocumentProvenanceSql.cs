namespace AlgoTrader.Infrastructure;

internal static class DocumentProvenanceSql
{
    internal const string SchemaSql = """
        CREATE TABLE IF NOT EXISTS document_raw_blobs(
            hash TEXT PRIMARY KEY NOT NULL,body BLOB NOT NULL,byte_count INTEGER NOT NULL
            CHECK(byte_count BETWEEN 0 AND 20000000 AND LENGTH(body)=byte_count));
        CREATE TABLE IF NOT EXISTS document_fetch_captures(
            id TEXT PRIMARY KEY NOT NULL,source_url TEXT NOT NULL,captured_ticks INTEGER NOT NULL,
            metadata_json TEXT NOT NULL CHECK(json_valid(metadata_json)),raw_hash TEXT NULL REFERENCES document_raw_blobs(hash),
            content_hash TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS document_extraction_attempts(
            id TEXT PRIMARY KEY NOT NULL,source_url TEXT NOT NULL,extractor_version TEXT NOT NULL,started_ticks INTEGER NOT NULL);
        CREATE TABLE IF NOT EXISTS legacy_document_version_provenance(
            version_id INTEGER PRIMARY KEY REFERENCES historical_document_versions(id),source_url TEXT NULL,publisher TEXT NULL,
            published_at TEXT NULL,first_available_at TEXT NULL,availability_basis TEXT NOT NULL,observed_at TEXT NOT NULL);
        INSERT INTO legacy_document_version_provenance(version_id,source_url,publisher,published_at,first_available_at,availability_basis,observed_at)
        SELECT v.id,d.source_url,d.publisher,d.published_at,
            utc_timestamp(MAX(utc_ticks(v.captured_at),utc_ticks(d.published_at),
                utc_ticks(strftime('%Y-%m-%dT%H:%M:%f+00:00','now')))),
            CASE WHEN d.id IS NULL THEN 'legacy-unproven' ELSE 'migration-observed' END,
            strftime('%Y-%m-%dT%H:%M:%f+00:00','now')
        FROM historical_document_versions v LEFT JOIN historical_documents d ON d.id=v.document_id
        WHERE NOT EXISTS (SELECT 1 FROM legacy_document_version_provenance p WHERE p.version_id=v.id);
        CREATE TABLE IF NOT EXISTS document_extraction_versions(
            id INTEGER PRIMARY KEY AUTOINCREMENT,document_id TEXT NOT NULL REFERENCES historical_documents(id),
            content_hash TEXT NOT NULL,captured_at TEXT NOT NULL,extractor_version TEXT NOT NULL,
            extraction_status TEXT NOT NULL CHECK(extraction_status IN ('complete','partial','landing_page_only','failed')),text TEXT NOT NULL,
            provider TEXT NOT NULL,source_url TEXT NOT NULL,publisher TEXT NOT NULL,published_at TEXT NOT NULL,first_available_at TEXT NOT NULL,
            availability_basis TEXT NOT NULL,document_type TEXT NOT NULL,version_identity TEXT NOT NULL,
            capture_id TEXT NOT NULL REFERENCES document_fetch_captures(id),attempt_id TEXT NOT NULL REFERENCES document_extraction_attempts(id),
            input_version_id INTEGER NULL REFERENCES document_extraction_versions(id),publication_basis TEXT NOT NULL,
            publication_capture_id TEXT NULL REFERENCES document_fetch_captures(id));
        CREATE INDEX IF NOT EXISTS ix_document_extraction_identity ON document_extraction_versions(document_id,id);
        CREATE TABLE IF NOT EXISTS document_attempt_results(
            attempt_id TEXT PRIMARY KEY NOT NULL REFERENCES document_extraction_attempts(id),
            capture_id TEXT NOT NULL REFERENCES document_fetch_captures(id),finished_ticks INTEGER NOT NULL,
            status TEXT NOT NULL CHECK(status IN ('complete','partial','landing_page_only','failed','not_modified')),
            error TEXT NULL,version_id INTEGER NULL REFERENCES document_extraction_versions(id),
            payload_json TEXT NOT NULL CHECK(json_valid(payload_json)),content_hash TEXT NOT NULL);
        CREATE TRIGGER IF NOT EXISTS immutable_document_blob_update BEFORE UPDATE ON document_raw_blobs
        BEGIN SELECT RAISE(ABORT,'Immutable raw document bytes'); END;
        CREATE TRIGGER IF NOT EXISTS immutable_document_blob_delete BEFORE DELETE ON document_raw_blobs
        BEGIN SELECT RAISE(ABORT,'Immutable raw document bytes'); END;
        CREATE TRIGGER IF NOT EXISTS immutable_document_capture_update BEFORE UPDATE ON document_fetch_captures
        BEGIN SELECT RAISE(ABORT,'Immutable document capture'); END;
        CREATE TRIGGER IF NOT EXISTS immutable_document_capture_delete BEFORE DELETE ON document_fetch_captures
        BEGIN SELECT RAISE(ABORT,'Immutable document capture'); END;
        CREATE TRIGGER IF NOT EXISTS immutable_document_attempt_update BEFORE UPDATE ON document_extraction_attempts
        BEGIN SELECT RAISE(ABORT,'Immutable extraction attempt'); END;
        CREATE TRIGGER IF NOT EXISTS immutable_document_attempt_delete BEFORE DELETE ON document_extraction_attempts
        BEGIN SELECT RAISE(ABORT,'Immutable extraction attempt'); END;
        CREATE TRIGGER IF NOT EXISTS immutable_document_result_update BEFORE UPDATE ON document_attempt_results
        BEGIN SELECT RAISE(ABORT,'Immutable extraction result'); END;
        CREATE TRIGGER IF NOT EXISTS immutable_document_result_delete BEFORE DELETE ON document_attempt_results
        BEGIN SELECT RAISE(ABORT,'Immutable extraction result'); END;
        CREATE TRIGGER IF NOT EXISTS immutable_document_version_update BEFORE UPDATE ON document_extraction_versions
        BEGIN SELECT RAISE(ABORT,'Immutable document version provenance'); END;
        CREATE TRIGGER IF NOT EXISTS immutable_document_version_delete BEFORE DELETE ON document_extraction_versions
        BEGIN SELECT RAISE(ABORT,'Immutable document version provenance'); END;
        CREATE TRIGGER IF NOT EXISTS immutable_legacy_provenance_update BEFORE UPDATE ON legacy_document_version_provenance
        BEGIN SELECT RAISE(ABORT,'Immutable observed legacy provenance'); END;
        CREATE TRIGGER IF NOT EXISTS immutable_legacy_provenance_delete BEFORE DELETE ON legacy_document_version_provenance
        BEGIN SELECT RAISE(ABORT,'Immutable observed legacy provenance'); END;
        CREATE TRIGGER IF NOT EXISTS protected_legacy_version_update BEFORE UPDATE ON historical_document_versions
        WHEN EXISTS (SELECT 1 FROM legacy_document_version_provenance p WHERE p.version_id=OLD.id)
        BEGIN SELECT RAISE(ABORT,'Referenced legacy version is immutable'); END;
        CREATE TRIGGER IF NOT EXISTS protected_legacy_version_delete BEFORE DELETE ON historical_document_versions
        WHEN EXISTS (SELECT 1 FROM legacy_document_version_provenance p WHERE p.version_id=OLD.id)
        BEGIN SELECT RAISE(ABORT,'Referenced legacy version is immutable'); END;
        """;
    internal const string InsertBlobSql = "INSERT INTO document_raw_blobs(hash,body,byte_count) VALUES($raw,$body,$size) ON CONFLICT(hash) DO NOTHING;";
    internal const string InsertCaptureSql = """
        INSERT INTO document_fetch_captures(id,source_url,captured_ticks,metadata_json,raw_hash,content_hash)
        VALUES($id,$url,$captured,$metadata,$raw,$hash) ON CONFLICT(id) DO NOTHING;
        """;
    internal const string ReadCaptureSql = """
        SELECT c.metadata_json,c.raw_hash,c.content_hash,b.body FROM document_fetch_captures c
        LEFT JOIN document_raw_blobs b ON b.hash=c.raw_hash WHERE c.id=$id;
        """;
    internal const string InsertAttemptSql = "INSERT INTO document_extraction_attempts VALUES($id,$url,$extractor,$started);";
    internal const string ReadAttemptParentsSql = """
        SELECT a.source_url,a.started_ticks,c.source_url,c.captured_ticks FROM document_extraction_attempts a
        JOIN document_fetch_captures c ON c.id=$capture WHERE a.id=$attempt;
        """;
    internal const string InsertResultSql = """
        INSERT INTO document_attempt_results(attempt_id,capture_id,finished_ticks,status,error,version_id,payload_json,content_hash)
        VALUES($attempt,$capture,$finished,$status,$error,$version,$payload,$hash) ON CONFLICT(attempt_id) DO NOTHING;
        """;
    internal const string ReadResultSql = "SELECT payload_json FROM document_attempt_results WHERE attempt_id=$attempt AND content_hash=$hash;";
    internal const string LatestVersionSql = "SELECT id,version_identity FROM document_extraction_versions WHERE document_id=$document ORDER BY id DESC LIMIT 1;";
    internal const string InsertVersionSql = """
        INSERT INTO document_extraction_versions(document_id,content_hash,captured_at,extractor_version,extraction_status,text,
            provider,source_url,publisher,published_at,first_available_at,availability_basis,document_type,version_identity,
            capture_id,attempt_id,input_version_id,publication_basis,publication_capture_id)
        VALUES($document,$hash,$captured,$extractor,$status,$text,'fed-rss',$url,$publisher,$published,$available,$basis,$type,$identity,$capture,$attempt,$input,$publication_basis,$publication_capture);
        SELECT last_insert_rowid();
        """;
}
