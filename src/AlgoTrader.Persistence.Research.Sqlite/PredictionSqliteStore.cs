using System.Text.Json;
using AlgoTrader.Prediction;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.HostV6;

public sealed class PredictionSqliteStore(string connection) : IPredictionStore
{
    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = """
        CREATE TABLE IF NOT EXISTS ai_training_rows(event_id TEXT PRIMARY KEY,as_of TEXT NOT NULL,outcome_known_at TEXT NOT NULL,category TEXT NOT NULL,features_json TEXT NOT NULL,occurred INTEGER NOT NULL,forward_return REAL NULL,evidence_url TEXT NULL);
        CREATE INDEX IF NOT EXISTS idx_ai_training_category_asof ON ai_training_rows(category,as_of);
        CREATE TABLE IF NOT EXISTS ai_models(id TEXT PRIMARY KEY,category TEXT NOT NULL,trained_at TEXT NOT NULL,cutoff TEXT NOT NULL,model_json TEXT NOT NULL);
        CREATE INDEX IF NOT EXISTS idx_ai_models_category ON ai_models(category,trained_at);
        CREATE TABLE IF NOT EXISTS ai_forecasts(id TEXT PRIMARY KEY,model_id TEXT NOT NULL,as_of TEXT NOT NULL,forecast_json TEXT NOT NULL,created_at TEXT NOT NULL);
        """;
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<int> UpsertRowsAsync(EventFeatureRow[] rows, CancellationToken cancellationToken)
    {
        if (rows.Length > 5000)
        {
            throw new ArgumentException("Batch exceeds 5000 rows");
        }

        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using var tx = (SqliteTransaction)await db.BeginTransactionAsync(cancellationToken);
        await using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
        INSERT INTO ai_training_rows(event_id,as_of,outcome_known_at,category,features_json,occurred,forward_return,evidence_url)
        VALUES($id,$asof,$known,$category,$features,$occurred,$ret,$url)
        ON CONFLICT(event_id) DO UPDATE SET as_of=excluded.as_of,outcome_known_at=excluded.outcome_known_at,category=excluded.category,features_json=excluded.features_json,occurred=excluded.occurred,forward_return=excluded.forward_return,evidence_url=excluded.evidence_url
        """;
        var id = cmd.Parameters.Add("$id", SqliteType.Text);
        var asof = cmd.Parameters.Add("$asof", SqliteType.Text);
        var known = cmd.Parameters.Add("$known", SqliteType.Text);
        var cat = cmd.Parameters.Add("$category", SqliteType.Text);
        var features = cmd.Parameters.Add("$features", SqliteType.Text);
        var occurred = cmd.Parameters.Add("$occurred", SqliteType.Integer);
        var ret = cmd.Parameters.Add("$ret", SqliteType.Real);
        var url = cmd.Parameters.Add("$url", SqliteType.Text);
        foreach (var row in rows)
        {
            if (string.IsNullOrWhiteSpace(row.EventId) || row.EventId.Length > 150 ||
                string.IsNullOrWhiteSpace(row.EventCategory) || row.EventCategory.Length > 100 ||
                row.Features is null || row.Features.Length is < 1 or > 128 ||
                row.Features.Any(value => !double.IsFinite(value)) ||
                row.ForwardAbnormalReturn is { } forwardReturn && !double.IsFinite(forwardReturn) ||
                row.OutcomeKnownAt < row.AsOf)
            {
                throw new ArgumentException("Invalid training row");
            }

            id.Value = row.EventId;
            asof.Value = row.AsOf.ToUniversalTime().ToString("O");
            known.Value = row.OutcomeKnownAt.ToUniversalTime().ToString("O");
            cat.Value = row.EventCategory;
            features.Value = JsonSerializer.Serialize(row.Features);
            occurred.Value = row.EventOccurred ? 1 : 0;
            ret.Value = row.ForwardAbnormalReturn.HasValue ? row.ForwardAbnormalReturn.Value : DBNull.Value;
            url.Value = (object?)row.EvidenceUrl ?? DBNull.Value;
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }

        await tx.CommitAsync(cancellationToken);
        return rows.Length;
    }

    public async Task<EventFeatureRow[]> GetMatureRowsAsync(string category, DateTimeOffset cutoff, CancellationToken cancellationToken)
    {
        var result = new List<EventFeatureRow>();
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT event_id,as_of,outcome_known_at,category,features_json,occurred,forward_return,evidence_url FROM ai_training_rows WHERE category=$cat AND outcome_known_at<=$cutoff ORDER BY as_of,event_id LIMIT 100000";
        cmd.Parameters.AddWithValue("$cat", category);
        cmd.Parameters.AddWithValue("$cutoff", cutoff.ToUniversalTime().ToString("O"));
        await using var r = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await r.ReadAsync(cancellationToken))
        {
            result.Add(new(r.GetString(0), DateTimeOffset.Parse(r.GetString(1)), DateTimeOffset.Parse(r.GetString(2)), r.GetString(3), JsonSerializer.Deserialize<double[]>(r.GetString(4))!, r.GetInt32(5) == 1, r.IsDBNull(6) ? null : r.GetDouble(6), r.IsDBNull(7) ? null : r.GetString(7)));
        }

        return result.ToArray();
    }

    public async Task SaveModelAsync(ModelArtifact model, CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "INSERT INTO ai_models(id,category,trained_at,cutoff,model_json) VALUES($id,$cat,$trained,$cutoff,$json)";
        cmd.Parameters.AddWithValue("$id", model.Id);
        cmd.Parameters.AddWithValue("$cat", model.Category);
        cmd.Parameters.AddWithValue("$trained", model.TrainedAt.ToString("O"));
        cmd.Parameters.AddWithValue("$cutoff", model.TrainingCutoff.ToString("O"));
        cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(model));
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<ModelArtifact?> GetModelAsync(string id, CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT model_json FROM ai_models WHERE id=$id";
        cmd.Parameters.AddWithValue("$id", id);
        var json = await cmd.ExecuteScalarAsync(cancellationToken) as string;
        return json is null ? null : JsonSerializer.Deserialize<ModelArtifact>(json);
    }

    public async Task SaveForecastAsync(EventProbabilityForecast forecast, CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "INSERT INTO ai_forecasts(id,model_id,as_of,forecast_json,created_at) VALUES($id,$model,$asof,$json,$created)";
        cmd.Parameters.AddWithValue("$id", Guid.NewGuid().ToString("N"));
        cmd.Parameters.AddWithValue("$model", forecast.ModelId);
        cmd.Parameters.AddWithValue("$asof", forecast.AsOf.ToString("O"));
        cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(forecast));
        cmd.Parameters.AddWithValue("$created", DateTimeOffset.UtcNow.ToString("O"));
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }
}

