namespace AlgoTrader.Infrastructure;

internal static class DocumentContentSql
{
    internal const string PayloadSchema = """
        CREATE TABLE document_content_payloads(
            id TEXT PRIMARY KEY NOT NULL CHECK(LENGTH(id)=64),codec TEXT NOT NULL CHECK(codec IN ('identity','gzip')),
            body BLOB NOT NULL,stored_byte_count INTEGER NOT NULL CHECK(stored_byte_count>=0 AND LENGTH(body)=stored_byte_count),
            decoded_byte_count INTEGER NOT NULL CHECK(decoded_byte_count>=0),stored_hash TEXT NOT NULL CHECK(LENGTH(stored_hash)=64));
        CREATE TABLE document_raw_payloads(
            id TEXT PRIMARY KEY NOT NULL CHECK(LENGTH(id)=64),body BLOB NOT NULL,
            byte_count INTEGER NOT NULL CHECK(byte_count>=0 AND LENGTH(body)=byte_count));
        CREATE TABLE document_capture_payload_refs(
            capture_id TEXT PRIMARY KEY REFERENCES document_fetch_captures(id),
            payload_id TEXT NOT NULL REFERENCES document_raw_payloads(id),link_hash TEXT NOT NULL CHECK(LENGTH(link_hash)=64));
        CREATE TRIGGER separate_capture_payload BEFORE INSERT ON document_capture_payload_refs
        WHEN (SELECT raw_hash FROM document_fetch_captures WHERE id=NEW.capture_id) IS NOT NULL
        BEGIN SELECT RAISE(ABORT,'Capture already references a legacy raw body'); END;
        CREATE TRIGGER immutable_document_content_update BEFORE UPDATE ON document_content_payloads
        BEGIN SELECT RAISE(ABORT,'Immutable complete text'); END;
        CREATE TRIGGER immutable_document_content_delete BEFORE DELETE ON document_content_payloads
        BEGIN SELECT RAISE(ABORT,'Immutable complete text'); END;
        CREATE TRIGGER immutable_document_raw_update BEFORE UPDATE ON document_raw_payloads
        BEGIN SELECT RAISE(ABORT,'Immutable raw payload'); END;
        CREATE TRIGGER immutable_document_raw_delete BEFORE DELETE ON document_raw_payloads
        BEGIN SELECT RAISE(ABORT,'Immutable raw payload'); END;
        CREATE TRIGGER immutable_capture_payload_update BEFORE UPDATE ON document_capture_payload_refs
        BEGIN SELECT RAISE(ABORT,'Immutable capture payload link'); END;
        CREATE TRIGGER immutable_capture_payload_delete BEFORE DELETE ON document_capture_payload_refs
        BEGIN SELECT RAISE(ABORT,'Immutable capture payload link'); END;
        """;

    internal const string VersionSchema = """
        ALTER TABLE document_extraction_versions ADD COLUMN text_storage_mode TEXT NOT NULL DEFAULT 'inline'
            CHECK(text_storage_mode IN ('inline','external'));
        ALTER TABLE document_extraction_versions ADD COLUMN text_payload_id TEXT NULL REFERENCES document_content_payloads(id);
        CREATE TABLE document_current_extraction_refs(
            document_id TEXT PRIMARY KEY REFERENCES historical_documents(id),
            version_id INTEGER NOT NULL REFERENCES document_extraction_versions(id));
        CREATE TRIGGER valid_external_text BEFORE INSERT ON document_extraction_versions
        WHEN (NEW.text_storage_mode='inline' AND NEW.text_payload_id IS NOT NULL)
          OR (NEW.text_storage_mode='external' AND (NEW.text!='' OR NEW.text_payload_id IS NULL
            OR NOT EXISTS(SELECT 1 FROM document_content_payloads p WHERE p.id=NEW.text_payload_id AND p.id=NEW.content_hash)))
        BEGIN SELECT RAISE(ABORT,'Invalid complete text payload reference'); END;
        CREATE TRIGGER current_extraction_insert BEFORE INSERT ON document_current_extraction_refs
        WHEN NOT EXISTS(SELECT 1 FROM document_extraction_versions v WHERE v.id=NEW.version_id AND v.document_id=NEW.document_id)
        BEGIN SELECT RAISE(ABORT,'Current extraction belongs to another document'); END;
        CREATE TRIGGER current_extraction_update BEFORE UPDATE ON document_current_extraction_refs
        WHEN NEW.document_id!=OLD.document_id OR NOT EXISTS(SELECT 1 FROM document_extraction_versions v WHERE v.id=NEW.version_id AND v.document_id=NEW.document_id)
        BEGIN SELECT RAISE(ABORT,'Current extraction belongs to another document'); END;
        """;

    internal const string CompletenessSchema = """
        CREATE TABLE document_extraction_manifests(
            version_id INTEGER PRIMARY KEY REFERENCES document_extraction_versions(id),format TEXT NOT NULL,
            source_capture_complete INTEGER NOT NULL CHECK(source_capture_complete IN (0,1)),
            total_pages INTEGER NULL CHECK(total_pages>=0),processed_pages INTEGER NULL CHECK(processed_pages>=0),
            failed_pages INTEGER NOT NULL CHECK(failed_pages>=0),ocr_pending_pages INTEGER NOT NULL CHECK(ocr_pending_pages>=0),
            truncated INTEGER NOT NULL CHECK(truncated IN (0,1)),configuration_hash TEXT NOT NULL CHECK(LENGTH(configuration_hash)=64),
            CHECK((total_pages IS NULL AND processed_pages IS NULL) OR (total_pages IS NOT NULL AND processed_pages IS NOT NULL AND processed_pages<=total_pages)));
        CREATE TABLE document_extraction_pages(
            version_id INTEGER NOT NULL REFERENCES document_extraction_manifests(version_id),page_number INTEGER NOT NULL CHECK(page_number>0),
            outcome TEXT NOT NULL CHECK(outcome IN ('text_extracted','blank_verified','ocr_required','ocr_extracted','failed')),
            start_utf8_offset INTEGER NOT NULL CHECK(start_utf8_offset>=0),end_utf8_offset INTEGER NOT NULL CHECK(end_utf8_offset>=start_utf8_offset),
            content_hash TEXT NOT NULL CHECK(LENGTH(content_hash)=64),method TEXT NOT NULL CHECK(method IN ('native','ocr')),
            PRIMARY KEY(version_id,page_number));
        CREATE TRIGGER complete_extraction_manifest BEFORE INSERT ON document_extraction_manifests
        WHEN (SELECT extraction_status FROM document_extraction_versions WHERE id=NEW.version_id)='complete'
            AND (NEW.source_capture_complete=0 OR NEW.truncated=1 OR NEW.failed_pages>0 OR NEW.ocr_pending_pages>0
                OR (NEW.total_pages IS NOT NULL AND NEW.total_pages!=NEW.processed_pages))
        BEGIN SELECT RAISE(ABORT,'Incomplete extraction cannot be declared complete'); END;
        CREATE TRIGGER immutable_extraction_manifest_update BEFORE UPDATE ON document_extraction_manifests
        BEGIN SELECT RAISE(ABORT,'Immutable extraction manifest'); END;
        CREATE TRIGGER immutable_extraction_manifest_delete BEFORE DELETE ON document_extraction_manifests
        BEGIN SELECT RAISE(ABORT,'Immutable extraction manifest'); END;
        CREATE TRIGGER immutable_extraction_page_update BEFORE UPDATE ON document_extraction_pages
        BEGIN SELECT RAISE(ABORT,'Immutable extraction page'); END;
        CREATE TRIGGER immutable_extraction_page_delete BEFORE DELETE ON document_extraction_pages
        BEGIN SELECT RAISE(ABORT,'Immutable extraction page'); END;
        """;

    internal const string InsertVersion = """
        INSERT INTO document_extraction_versions(document_id,content_hash,captured_at,extractor_version,extraction_status,text,
            provider,source_url,publisher,published_at,first_available_at,availability_basis,document_type,version_identity,
            capture_id,attempt_id,input_version_id,publication_basis,publication_capture_id,text_storage_mode,text_payload_id)
        VALUES($document,$hash,$captured,$extractor,$status,$text,$provider,$url,$publisher,$published,$available,$basis,$type,$identity,
            $capture,$attempt,$input,$publication_basis,$publication_capture,$storage,$payload);
        SELECT last_insert_rowid();
        """;
}
