namespace AlgoTrader.Infrastructure;

internal static class ExtractionManifestSql
{
    internal const string Schema = """
        CREATE TABLE document_extraction_manifest_seals(version_id INTEGER PRIMARY KEY REFERENCES document_extraction_manifests(version_id),
            content_hash TEXT NOT NULL CHECK(LENGTH(content_hash)=64),recorded_ticks INTEGER NOT NULL);
        CREATE TRIGGER sealed_extraction_pages BEFORE INSERT ON document_extraction_pages
        WHEN EXISTS(SELECT 1 FROM document_extraction_manifest_seals WHERE version_id=NEW.version_id)
        BEGIN SELECT RAISE(ABORT,'Sealed extraction pages are immutable'); END;
        CREATE TRIGGER valid_extraction_seal BEFORE INSERT ON document_extraction_manifest_seals
        WHEN EXISTS(SELECT 1 FROM document_extraction_manifests m WHERE m.version_id=NEW.version_id AND
            ((m.processed_pages IS NOT NULL AND m.processed_pages!=(SELECT COUNT(*) FROM document_extraction_pages p WHERE p.version_id=m.version_id))
             OR m.failed_pages!=(SELECT COUNT(*) FROM document_extraction_pages p WHERE p.version_id=m.version_id AND p.outcome='failed')
             OR m.ocr_pending_pages!=(SELECT COUNT(*) FROM document_extraction_pages p WHERE p.version_id=m.version_id AND p.outcome='ocr_required')))
        BEGIN SELECT RAISE(ABORT,'Page outcomes disagree with the extraction manifest'); END;
        CREATE TRIGGER immutable_extraction_seal_update BEFORE UPDATE ON document_extraction_manifest_seals
        BEGIN SELECT RAISE(ABORT,'Immutable extraction seal'); END;
        CREATE TRIGGER immutable_extraction_seal_delete BEFORE DELETE ON document_extraction_manifest_seals
        BEGIN SELECT RAISE(ABORT,'Immutable extraction seal'); END;
        """;
}
