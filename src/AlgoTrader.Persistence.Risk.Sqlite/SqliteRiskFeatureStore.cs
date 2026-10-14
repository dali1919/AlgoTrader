using AlgoTrader.DocumentProcessing;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteRiskFeatureStore(string connectionString) : AlgoTrader.Persistence.Risk.IRiskFeatureStore
{
    private const string Schema = """
        CREATE TABLE risk_feature_versions(id TEXT PRIMARY KEY,snapshot_id TEXT NOT NULL REFERENCES analysis_workflows(id),
            payload_json TEXT NOT NULL CHECK(json_valid(payload_json)),content_hash TEXT NOT NULL CHECK(LENGTH(content_hash)=64));
        CREATE TRIGGER risk_feature_no_update BEFORE UPDATE ON risk_feature_versions BEGIN SELECT RAISE(ABORT,'Immutable risk features'); END;
        CREATE TRIGGER risk_feature_no_delete BEFORE DELETE ON risk_feature_versions BEGIN SELECT RAISE(ABORT,'Immutable risk features'); END;
        """;

    public Task InitializeAsync(CancellationToken cancellationToken) =>
        SqliteDataModelMigration.ApplyAsync(connectionString, "risk-agent", 1, Schema, cancellationToken);

    public async Task SaveAsync(string id, string snapshotId, string json, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(snapshotId);
        if (json.Length > 1_000_000)
        {
            throw new ArgumentException("Risk feature payload exceeds the bounded profile.");
        }
        await using var db = new SqliteConnection(new SqliteConnectionStringBuilder(connectionString) { ForeignKeys = true }.ToString());
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = "INSERT INTO risk_feature_versions VALUES($id,$snapshot,$json,$hash) ON CONFLICT(id) DO NOTHING";
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$snapshot", snapshotId);
        command.Parameters.AddWithValue("$json", json);
        command.Parameters.AddWithValue("$hash", ContentFingerprint.ComputeSha256Hex(json));
        if (await command.ExecuteNonQueryAsync(cancellationToken) == 0)
        {
            command.CommandText = "SELECT snapshot_id || ':' || content_hash FROM risk_feature_versions WHERE id=$id";
            if (await command.ExecuteScalarAsync(cancellationToken) as string != snapshotId + ":" + ContentFingerprint.ComputeSha256Hex(json))
            {
                throw new InvalidOperationException("Risk feature identities are immutable.");
            }
        }
    }

    public async Task<string?> ReadAsync(string id, CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT payload_json,content_hash FROM risk_feature_versions WHERE id=$id";
        command.Parameters.AddWithValue("$id", id);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }
        var json = reader.GetString(0);
        if (ContentFingerprint.ComputeSha256Hex(json) != reader.GetString(1))
        {
            throw new InvalidDataException("Risk feature checksum mismatch.");
        }
        return json;
    }
}
