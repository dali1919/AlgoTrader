using System.Text.Json;
using AlgoTrader.MachineLearning;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Persistence.MachineLearning.Sqlite;

public sealed class SqliteMlInferenceStore(string connectionString, string engineId) : IMlInferenceStore
{
    private async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var db = new SqliteConnection(connectionString);
        try
        {
            await db.OpenAsync(cancellationToken);
            await using var command = db.CreateCommand();
            command.CommandText = """
                CREATE TABLE IF NOT EXISTS ml_inferences(engine TEXT NOT NULL, request_id TEXT NOT NULL,
                    request_hash TEXT NOT NULL, payload TEXT NOT NULL, hash TEXT NOT NULL, PRIMARY KEY(engine,request_id));
                CREATE TRIGGER IF NOT EXISTS ml_inferences_immutable BEFORE UPDATE ON ml_inferences
                    BEGIN SELECT RAISE(ABORT,'Immutable ML inference'); END;
                CREATE TRIGGER IF NOT EXISTS ml_inferences_no_delete BEFORE DELETE ON ml_inferences
                    BEGIN SELECT RAISE(ABORT,'Immutable ML inference'); END;
                """;
            await command.ExecuteNonQueryAsync(cancellationToken);
            return db;
        }
        catch
        {
            await db.DisposeAsync();
            throw;
        }
    }

    public async Task<MlInferenceRecord?> ReadAsync(string requestId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);
        await using var db = await OpenAsync(cancellationToken);
        return await ReadAsync(db, requestId, cancellationToken);
    }

    public async Task<MlInferenceRecord> SaveAsync(MlInferenceRecord record, CancellationToken cancellationToken)
    {
        record.Validate();
        if (record.EngineId != engineId)
        {
            throw new ArgumentException("Inference ownership differs from the selected engine.");
        }
        await using var db = await OpenAsync(cancellationToken);
        var json = JsonSerializer.Serialize(record);
        await using var command = db.CreateCommand();
        command.CommandText = "INSERT INTO ml_inferences VALUES($engine,$id,$request,$payload,$hash) ON CONFLICT(engine,request_id) DO NOTHING";
        command.Parameters.AddWithValue("$engine", engineId);
        command.Parameters.AddWithValue("$id", record.RequestId);
        command.Parameters.AddWithValue("$request", record.RequestSha256);
        command.Parameters.AddWithValue("$payload", json);
        command.Parameters.AddWithValue("$hash", MlContentIdentity.Compute(json));
        await command.ExecuteNonQueryAsync(cancellationToken);
        var saved = await ReadAsync(db, record.RequestId, cancellationToken)
            ?? throw new InvalidDataException("Persisted inference is absent.");
        if (saved.RequestSha256 != record.RequestSha256)
        {
            throw new InvalidOperationException("The request ID is bound to different inference parameters.");
        }
        return saved;
    }

    private async Task<MlInferenceRecord?> ReadAsync(SqliteConnection db, string requestId, CancellationToken cancellationToken)
    {
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT payload,hash,request_hash FROM ml_inferences WHERE engine=$engine AND request_id=$id";
        command.Parameters.AddWithValue("$engine", engineId);
        command.Parameters.AddWithValue("$id", requestId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }
        var json = reader.GetString(0);
        if (MlContentIdentity.Compute(json) != reader.GetString(1))
        {
            throw new InvalidDataException("Inference storage checksum mismatch.");
        }
        var record = JsonSerializer.Deserialize<MlInferenceRecord>(json) ?? throw new InvalidDataException("Inference payload is absent.");
        record.Validate();
        if (record.EngineId != engineId || record.RequestId != requestId || record.RequestSha256 != reader.GetString(2))
        {
            throw new InvalidDataException("Inference storage identity mismatch.");
        }
        return record;
    }
}
