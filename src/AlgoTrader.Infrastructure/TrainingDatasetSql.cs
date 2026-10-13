namespace AlgoTrader.Infrastructure;

internal static class TrainingDatasetSql
{
    internal const string SchemaSql = """
        CREATE TABLE training_feature_schemas(
            id TEXT PRIMARY KEY, feature_count INTEGER NOT NULL CHECK(feature_count BETWEEN 1 AND 128),
            payload_json TEXT NOT NULL CHECK(json_valid(payload_json)), content_hash TEXT NOT NULL);
        CREATE TABLE training_outcome_definitions(
            id TEXT PRIMARY KEY, horizon_days INTEGER NOT NULL CHECK(horizon_days BETWEEN 1 AND 365),
            payload_json TEXT NOT NULL CHECK(json_valid(payload_json)), content_hash TEXT NOT NULL);
        CREATE TABLE training_dataset_versions(
            id TEXT PRIMARY KEY, catalog_version TEXT NOT NULL, instrument_id TEXT NOT NULL,
            category TEXT NOT NULL, schema_id TEXT NOT NULL REFERENCES training_feature_schemas(id),
            definition_id TEXT NOT NULL REFERENCES training_outcome_definitions(id),
            payload_json TEXT NOT NULL CHECK(json_valid(payload_json)), content_hash TEXT NOT NULL, created_at TEXT NOT NULL,
            FOREIGN KEY(catalog_version,instrument_id) REFERENCES catalog_instruments(catalog_version_id,id));
        CREATE TABLE training_feature_observations(
            dataset_id TEXT NOT NULL REFERENCES training_dataset_versions(id), event_id TEXT NOT NULL,
            as_of_ticks INTEGER NOT NULL, available_ticks INTEGER NOT NULL CHECK(available_ticks <= as_of_ticks),
            values_json TEXT NOT NULL CHECK(json_valid(values_json) AND json_type(values_json)='array'),
            PRIMARY KEY(dataset_id,event_id,as_of_ticks));
        CREATE TABLE training_outcome_labels(
            dataset_id TEXT NOT NULL, event_id TEXT NOT NULL, as_of_ticks INTEGER NOT NULL,
            known_ticks INTEGER NOT NULL CHECK(known_ticks >= as_of_ticks),
            available_ticks INTEGER NOT NULL CHECK(available_ticks >= known_ticks),
            occurred INTEGER NOT NULL CHECK(occurred IN (0,1)), forward_return REAL NULL, evidence_url TEXT NULL,
            PRIMARY KEY(dataset_id,event_id,as_of_ticks),
            FOREIGN KEY(dataset_id,event_id,as_of_ticks) REFERENCES training_feature_observations(dataset_id,event_id,as_of_ticks));
        CREATE INDEX idx_training_label_availability ON training_outcome_labels(dataset_id,available_ticks);
        CREATE TRIGGER sealed_training_features BEFORE INSERT ON training_feature_observations
        WHEN (SELECT COUNT(*) FROM training_feature_observations WHERE dataset_id=NEW.dataset_id) >= (
            SELECT json_array_length(payload_json,'$.Observations') FROM training_dataset_versions WHERE id=NEW.dataset_id)
        BEGIN SELECT RAISE(ABORT,'Immutable completed feature projection'); END;
        CREATE TRIGGER sealed_training_labels BEFORE INSERT ON training_outcome_labels
        WHEN (SELECT COUNT(*) FROM training_outcome_labels WHERE dataset_id=NEW.dataset_id) >= (
            SELECT json_array_length(payload_json,'$.Labels') FROM training_dataset_versions WHERE id=NEW.dataset_id)
        BEGIN SELECT RAISE(ABORT,'Immutable completed label projection'); END;
        CREATE TRIGGER training_feature_dimension BEFORE INSERT ON training_feature_observations
        WHEN json_array_length(NEW.values_json) != (
            SELECT s.feature_count FROM training_dataset_versions d JOIN training_feature_schemas s ON s.id=d.schema_id WHERE d.id=NEW.dataset_id)
        BEGIN SELECT RAISE(ABORT,'Feature dimension mismatch'); END;
        CREATE TRIGGER training_label_horizon BEFORE INSERT ON training_outcome_labels
        WHEN NEW.known_ticks - NEW.as_of_ticks < (
            SELECT o.horizon_days * 864000000000 FROM training_dataset_versions d
            JOIN training_outcome_definitions o ON o.id=d.definition_id WHERE d.id=NEW.dataset_id)
        BEGIN SELECT RAISE(ABORT,'Outcome horizon has not matured'); END;
        CREATE TRIGGER immutable_training_schema_update BEFORE UPDATE ON training_feature_schemas
        BEGIN SELECT RAISE(ABORT,'Immutable feature schema'); END;
        CREATE TRIGGER immutable_training_schema_delete BEFORE DELETE ON training_feature_schemas
        BEGIN SELECT RAISE(ABORT,'Immutable feature schema'); END;
        CREATE TRIGGER immutable_training_definition_update BEFORE UPDATE ON training_outcome_definitions
        BEGIN SELECT RAISE(ABORT,'Immutable outcome definition'); END;
        CREATE TRIGGER immutable_training_definition_delete BEFORE DELETE ON training_outcome_definitions
        BEGIN SELECT RAISE(ABORT,'Immutable outcome definition'); END;
        CREATE TRIGGER immutable_training_dataset_update BEFORE UPDATE ON training_dataset_versions
        BEGIN SELECT RAISE(ABORT,'Immutable training dataset'); END;
        CREATE TRIGGER immutable_training_dataset_delete BEFORE DELETE ON training_dataset_versions
        BEGIN SELECT RAISE(ABORT,'Immutable training dataset'); END;
        CREATE TRIGGER immutable_training_feature_update BEFORE UPDATE ON training_feature_observations
        BEGIN SELECT RAISE(ABORT,'Immutable feature observation'); END;
        CREATE TRIGGER immutable_training_feature_delete BEFORE DELETE ON training_feature_observations
        BEGIN SELECT RAISE(ABORT,'Immutable feature observation'); END;
        CREATE TRIGGER immutable_training_label_update BEFORE UPDATE ON training_outcome_labels
        BEGIN SELECT RAISE(ABORT,'Immutable outcome label'); END;
        CREATE TRIGGER immutable_training_label_delete BEFORE DELETE ON training_outcome_labels
        BEGIN SELECT RAISE(ABORT,'Immutable outcome label'); END;
        """;
    internal const string InsertSchemaSql = """
        INSERT INTO training_feature_schemas(id,feature_count,payload_json,content_hash)
        VALUES($id,$count,$json,$hash) ON CONFLICT(id) DO NOTHING;
        """;
    internal const string ReadSchemaSql = "SELECT payload_json FROM training_feature_schemas WHERE id=$id AND content_hash=$hash;";
    internal const string InsertDefinitionSql = """
        INSERT INTO training_outcome_definitions(id,horizon_days,payload_json,content_hash)
        VALUES($id,$horizon,$json,$hash) ON CONFLICT(id) DO NOTHING;
        """;
    internal const string ReadDefinitionSql = "SELECT payload_json FROM training_outcome_definitions WHERE id=$id AND content_hash=$hash;";
    internal const string InsertDatasetSql = """
        INSERT INTO training_dataset_versions(id,catalog_version,instrument_id,category,schema_id,definition_id,payload_json,content_hash,created_at)
        VALUES($id,$catalog,$instrument,$category,$schema,$definition,$json,$hash,$created) ON CONFLICT(id) DO NOTHING;
        """;
    internal const string ReadDatasetSql = "SELECT payload_json,content_hash FROM training_dataset_versions WHERE id=$id;";
    internal const string ReadMatchingDatasetSql = "SELECT payload_json FROM training_dataset_versions WHERE id=$id AND content_hash=$hash;";
    internal const string InsertFeatureSql = """
        INSERT INTO training_feature_observations(dataset_id,event_id,as_of_ticks,available_ticks,values_json)
        VALUES($dataset,$event,$asof,$available,$values);
        """;
    internal const string InsertLabelSql = """
        INSERT INTO training_outcome_labels(dataset_id,event_id,as_of_ticks,known_ticks,available_ticks,occurred,forward_return,evidence_url)
        VALUES($dataset,$event,$asof,$known,$available,$occurred,$return,$evidence);
        """;
}
