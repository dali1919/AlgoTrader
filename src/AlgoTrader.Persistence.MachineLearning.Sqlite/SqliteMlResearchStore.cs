using System.Text.Json;
using AlgoTrader.MachineLearning;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Persistence.MachineLearning.Sqlite;

public sealed class SqliteMlResearchStore(string connectionString, string engineId, string? registryScope = null) : IMlResearchStore
{
    private string RegistryKey => registryScope is null ? engineId : MlContentIdentity.Compute(new { engineId, registryScope });
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(engineId);
        await using var db = await OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS ml_features(id TEXT PRIMARY KEY, engine TEXT NOT NULL, payload TEXT NOT NULL, hash TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS ml_models(id TEXT PRIMARY KEY, engine TEXT NOT NULL, payload TEXT NOT NULL, hash TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS ml_registry(engine TEXT PRIMARY KEY, current_id TEXT, previous_id TEXT, candidate_id TEXT, last_attempt TEXT);
            CREATE TABLE IF NOT EXISTS ml_events(id INTEGER PRIMARY KEY, engine TEXT NOT NULL, recorded_at TEXT NOT NULL, payload TEXT NOT NULL);
            CREATE TRIGGER IF NOT EXISTS ml_features_immutable BEFORE UPDATE ON ml_features BEGIN SELECT RAISE(ABORT,'Immutable ML features'); END;
            CREATE TRIGGER IF NOT EXISTS ml_features_no_delete BEFORE DELETE ON ml_features BEGIN SELECT RAISE(ABORT,'Immutable ML features'); END;
            CREATE TRIGGER IF NOT EXISTS ml_models_immutable BEFORE UPDATE ON ml_models BEGIN SELECT RAISE(ABORT,'Immutable ML model'); END;
            CREATE TRIGGER IF NOT EXISTS ml_models_no_delete BEFORE DELETE ON ml_models BEGIN SELECT RAISE(ABORT,'Immutable ML model'); END;
            CREATE TRIGGER IF NOT EXISTS ml_events_immutable BEFORE UPDATE ON ml_events BEGIN SELECT RAISE(ABORT,'Immutable ML lifecycle'); END;
            CREATE TRIGGER IF NOT EXISTS ml_events_no_delete BEFORE DELETE ON ml_events BEGIN SELECT RAISE(ABORT,'Immutable ML lifecycle'); END;
            INSERT INTO ml_registry(engine) VALUES($engine) ON CONFLICT(engine) DO NOTHING;
            """;
        command.Parameters.AddWithValue("$engine", RegistryKey);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task SaveFeaturesAsync(MlFeatureSnapshot snapshot, CancellationToken cancellationToken = default)
    {
        snapshot.Validate();
        RequireEngine(snapshot.EngineId);
        await using var db = await OpenAsync(cancellationToken);
        await SaveAsync(db, null, "ml_features", snapshot.Id, snapshot, cancellationToken);
    }

    public async Task<MlFeatureSnapshot?> ReadFeaturesAsync(string id, DateTimeOffset knowledgeCutoff, CancellationToken cancellationToken = default)
    {
        await using var db = await OpenAsync(cancellationToken);
        var row = await ReadAsync<MlFeatureSnapshot>(db, null, "ml_features", id, cancellationToken);
        row?.Validate();
        return row is not null && row.AsOf <= knowledgeCutoff && row.RecordedAt <= knowledgeCutoff ? row : null;
    }

    public async Task StageCandidateAsync(MlModelArtifact artifact, DateTimeOffset asOf, CancellationToken cancellationToken = default)
    {
        artifact.Validate();
        RequireEngine(artifact.EngineId);
        if (artifact.KnowledgeThrough >= asOf || registryScope is not null && artifact.TargetId != registryScope)
        {
            throw new ArgumentException("A candidate must be fully trained before its registry timestamp.");
        }
        await using var db = await OpenAsync(cancellationToken);
        using var transaction = db.BeginTransaction();
        var state = await RegistryAsync(db, transaction, cancellationToken);
        if (state.LastAttemptAt > asOf)
        {
            throw new InvalidOperationException("Registry time cannot move backwards.");
        }
        await SaveAsync(db, transaction, "ml_models", artifact.Id, artifact, cancellationToken);
        await UpdateAsync(db, transaction, state with
        {
            CandidateId = artifact.Id,
            LastAttemptAt = asOf
        }, cancellationToken);
        await EventAsync(db, transaction, asOf, new
        {
            Action = "CandidateStaged",
            artifact.Id
        }, cancellationToken);
        transaction.Commit();
    }

    public async Task<MlModelArtifact?> ReadArtifactAsync(string id, CancellationToken cancellationToken = default)
    {
        await using var db = await OpenAsync(cancellationToken);
        var model = await ReadAsync<MlModelArtifact>(db, null, "ml_models", id, cancellationToken);
        model?.Validate();
        return model;
    }

    public async Task<MlRegistryState> ReadRegistryAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await OpenAsync(cancellationToken);
        return await RegistryAsync(db, null, cancellationToken);
    }

    public async Task PromoteAsync(MlPromotionDecision decision, string? expectedCurrentId, DateTimeOffset asOf, CancellationToken cancellationToken = default)
    {
        await using var db = await OpenAsync(cancellationToken);
        using var transaction = db.BeginTransaction();
        var state = await RegistryAsync(db, transaction, cancellationToken);
        var candidate = await ReadAsync<MlModelArtifact>(db, transaction, "ml_models", decision.CandidateId, cancellationToken);
        if (!decision.Approved || candidate is null || state.CandidateId != decision.CandidateId || state.CurrentId != expectedCurrentId
            || decision.CurrentId != state.CurrentId || decision.TargetId != candidate.TargetId || decision.SchemaId != candidate.SchemaId
            || candidate.KnowledgeThrough >= decision.ValidationStart || decision.ValidationKnownThrough > asOf
            || decision.ValidationKnownThrough <= decision.ValidationStart || state.LastAttemptAt > asOf
            || decision.FrequencyImprovementLower95 <= 0 || !double.IsFinite(decision.FrequencyImprovementLower95)
            || state.CurrentId is not null && (decision.CurrentImprovementLower95 is null || !double.IsFinite(decision.CurrentImprovementLower95.Value) || decision.CurrentImprovementLower95 <= 0))
        {
            throw new InvalidOperationException("Promotion requires a passing paired research validation and the exact current/candidate lease.");
        }
        candidate.Validate();
        await UpdateAsync(db, transaction, state with
        {
            PreviousId = state.CurrentId,
            CurrentId = candidate.Id,
            CandidateId = null
        }, cancellationToken);
        await EventAsync(db, transaction, asOf, new
        {
            Action = "ResearchCurrentPromoted",
            Decision = decision
        }, cancellationToken);
        transaction.Commit();
    }

    public async Task RollbackAsync(string expectedCurrentId, DateTimeOffset asOf, CancellationToken cancellationToken = default)
    {
        await using var db = await OpenAsync(cancellationToken);
        using var transaction = db.BeginTransaction();
        var state = await RegistryAsync(db, transaction, cancellationToken);
        if (state.CurrentId != expectedCurrentId || state.PreviousId is null || state.LastAttemptAt > asOf)
        {
            throw new InvalidOperationException("Rollback requires the current lease and a previously accepted model.");
        }
        await UpdateAsync(db, transaction, state with
        {
            CurrentId = state.PreviousId,
            PreviousId = state.CurrentId
        }, cancellationToken);
        await EventAsync(db, transaction, asOf, new
        {
            Action = "ResearchRollback",
            From = state.CurrentId,
            To = state.PreviousId
        }, cancellationToken);
        transaction.Commit();
    }

    private async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var db = new SqliteConnection(connectionString);
        try
        {
            await db.OpenAsync(cancellationToken);
            return db;
        }
        catch
        {
            await db.DisposeAsync();
            throw;
        }
    }

    private void RequireEngine(string value)
    {
        if (value != engineId)
        {
            throw new ArgumentException("Engine-scoped ML storage cannot mix feature/model ownership.");
        }
    }

    private async Task SaveAsync<T>(SqliteConnection db, SqliteTransaction? transaction, string table, string id, T payload, CancellationToken cancellationToken)
    {
        // Table identifiers are internal constants; all content and keys are bound parameters.
        var json = JsonSerializer.Serialize(payload);
        await using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"INSERT INTO {table} VALUES($id,$engine,$payload,$hash) ON CONFLICT(id) DO NOTHING";
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$engine", engineId);
        command.Parameters.AddWithValue("$payload", json);
        command.Parameters.AddWithValue("$hash", MlContentIdentity.Compute(json));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task<T?> ReadAsync<T>(SqliteConnection db, SqliteTransaction? transaction, string table, string id, CancellationToken cancellationToken)
    {
        await using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"SELECT payload,hash FROM {table} WHERE id=$id AND engine=$engine";
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$engine", engineId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return default;
        }
        var json = reader.GetString(0);
        if (MlContentIdentity.Compute(json) != reader.GetString(1))
        {
            throw new InvalidDataException("ML storage payload integrity failed.");
        }
        return JsonSerializer.Deserialize<T>(json) ?? throw new InvalidDataException("ML storage payload is empty.");
    }

    private async Task<MlRegistryState> RegistryAsync(SqliteConnection db, SqliteTransaction? transaction, CancellationToken cancellationToken)
    {
        await using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT current_id,previous_id,candidate_id,last_attempt FROM ml_registry WHERE engine=$engine";
        command.Parameters.AddWithValue("$engine", RegistryKey);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new InvalidOperationException("Initialize ML storage before use.");
        }
        return new(reader.IsDBNull(0) ? null : reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1),
            reader.IsDBNull(2) ? null : reader.GetString(2), reader.IsDBNull(3) ? null : DateTimeOffset.Parse(reader.GetString(3), System.Globalization.CultureInfo.InvariantCulture));
    }

    private async Task UpdateAsync(SqliteConnection db, SqliteTransaction transaction, MlRegistryState state, CancellationToken cancellationToken)
    {
        await using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "UPDATE ml_registry SET current_id=$current,previous_id=$previous,candidate_id=$candidate,last_attempt=$attempt WHERE engine=$engine";
        command.Parameters.AddWithValue("$engine", RegistryKey);
        command.Parameters.AddWithValue("$current", (object?)state.CurrentId ?? DBNull.Value);
        command.Parameters.AddWithValue("$previous", (object?)state.PreviousId ?? DBNull.Value);
        command.Parameters.AddWithValue("$candidate", (object?)state.CandidateId ?? DBNull.Value);
        command.Parameters.AddWithValue("$attempt", (object?)state.LastAttemptAt?.ToString("O", System.Globalization.CultureInfo.InvariantCulture) ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task EventAsync<T>(SqliteConnection db, SqliteTransaction transaction, DateTimeOffset asOf, T payload, CancellationToken cancellationToken)
    {
        await using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO ml_events(engine,recorded_at,payload) VALUES($engine,$at,$payload)";
        command.Parameters.AddWithValue("$engine", RegistryKey);
        command.Parameters.AddWithValue("$at", asOf.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$payload", JsonSerializer.Serialize(payload));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
