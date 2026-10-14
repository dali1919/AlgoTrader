namespace AlgoTrader.Infrastructure;

internal static class InputSnapshotSql
{
    internal const string Schema = """
        CREATE TABLE agent_input_manifests(id TEXT PRIMARY KEY REFERENCES analysis_workflows(id),
            context_json TEXT NOT NULL CHECK(json_valid(context_json)),content_hash TEXT NOT NULL CHECK(LENGTH(content_hash)=64),recorded_ticks INTEGER NOT NULL);
        CREATE TRIGGER immutable_input_manifest_update BEFORE UPDATE ON agent_input_manifests
        BEGIN SELECT RAISE(ABORT,'Immutable verified input snapshot'); END;
        CREATE TRIGGER immutable_input_manifest_delete BEFORE DELETE ON agent_input_manifests
        BEGIN SELECT RAISE(ABORT,'Immutable verified input snapshot'); END;
        """;
}
