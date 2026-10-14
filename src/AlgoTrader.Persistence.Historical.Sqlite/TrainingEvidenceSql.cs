namespace AlgoTrader.Infrastructure;

internal static class TrainingEvidenceSql
{
    internal const string SchemaSql = """
        CREATE TABLE training_evidence_links(
            dataset_id TEXT NOT NULL, event_id TEXT NOT NULL, as_of_ticks INTEGER NOT NULL,
            purpose TEXT NOT NULL CHECK(purpose IN ('feature','label')), validation_id TEXT NOT NULL REFERENCES event_evidence_validations(id),
            document_version_id TEXT NULL,
            CHECK((purpose='feature' AND document_version_id IS NOT NULL) OR (purpose='label' AND document_version_id IS NULL)),
            FOREIGN KEY(dataset_id,event_id,as_of_ticks) REFERENCES training_feature_observations(dataset_id,event_id,as_of_ticks),
            FOREIGN KEY(validation_id,document_version_id) REFERENCES event_validation_evidence(validation_id,document_version_id));
        CREATE UNIQUE INDEX idx_training_evidence_identity
            ON training_evidence_links(dataset_id,event_id,as_of_ticks,purpose,COALESCE(document_version_id,''));
        CREATE TRIGGER sealed_training_evidence BEFORE INSERT ON training_evidence_links
        WHEN (SELECT COUNT(*) FROM training_evidence_links WHERE dataset_id=NEW.dataset_id) >= (
            SELECT COALESCE(json_array_length(payload_json,'$.EvidenceLinks'),0) FROM training_dataset_versions WHERE id=NEW.dataset_id)
        BEGIN SELECT RAISE(ABORT,'Immutable completed training lineage'); END;
        CREATE TRIGGER training_evidence_identity BEFORE INSERT ON training_evidence_links
        WHEN NOT EXISTS (SELECT 1 FROM event_evidence_validations v JOIN training_dataset_versions d ON d.id=NEW.dataset_id
            WHERE v.id=NEW.validation_id AND v.event_id=NEW.event_id AND v.category=d.category)
        BEGIN SELECT RAISE(ABORT,'Validation identity mismatch'); END;
        CREATE TRIGGER training_feature_evidence_time BEFORE INSERT ON training_evidence_links
        WHEN NEW.purpose='feature' AND NOT EXISTS (
            SELECT 1 FROM training_feature_observations f JOIN event_validation_evidence e ON e.validation_id=NEW.validation_id
            AND e.document_version_id=NEW.document_version_id WHERE f.dataset_id=NEW.dataset_id AND f.event_id=NEW.event_id
            AND f.as_of_ticks=NEW.as_of_ticks AND e.available_ticks<=f.available_ticks)
        BEGIN SELECT RAISE(ABORT,'Future feature evidence'); END;
        CREATE TRIGGER training_label_evidence_time BEFORE INSERT ON training_evidence_links
        WHEN NEW.purpose='label' AND NOT EXISTS (
            SELECT 1 FROM training_outcome_labels l JOIN event_evidence_validations v ON v.id=NEW.validation_id
            WHERE l.dataset_id=NEW.dataset_id AND l.event_id=NEW.event_id AND l.as_of_ticks=NEW.as_of_ticks
            AND l.occurred=v.occurred AND v.recorded_ticks<=l.available_ticks)
        BEGIN SELECT RAISE(ABORT,'Future or contradictory label evidence'); END;
        CREATE TRIGGER immutable_training_evidence_update BEFORE UPDATE ON training_evidence_links
        BEGIN SELECT RAISE(ABORT,'Immutable training evidence link'); END;
        CREATE TRIGGER immutable_training_evidence_delete BEFORE DELETE ON training_evidence_links
        BEGIN SELECT RAISE(ABORT,'Immutable training evidence link'); END;
        """;
    internal const string InsertSql = """
        INSERT INTO training_evidence_links(dataset_id,event_id,as_of_ticks,purpose,validation_id,document_version_id)
        SELECT $dataset,json_extract(value,'$.EventId'),utc_ticks(json_extract(value,'$.AsOf')),
            json_extract(value,'$.Purpose'),json_extract(value,'$.Validation.Id'),json_extract(value,'$.DocumentVersionId')
        FROM json_each($links);
        """;
}
