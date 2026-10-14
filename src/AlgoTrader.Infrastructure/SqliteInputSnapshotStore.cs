using System.Text.Json;
using AlgoTrader.Application.Ports;
using AlgoTrader.DocumentProcessing;
using AlgoTrader.Domain;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteInputSnapshotStore(string connectionString) : IInputSnapshotStore
{
    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await new SqliteAgentContractStore(connectionString).InitializeAsync(cancellationToken);
        await SqliteDataModelMigration.ApplyAsync(connectionString, "agent-input-manifests", 1, InputSnapshotSql.Schema, cancellationToken);
    }

    public async Task<VerifiedInputSnapshot> FreezeAsync(AnalysisContext context, CancellationToken cancellationToken)
    {
        var canonical = AnalysisContractIntegrity.Canonicalize(context);
        if (canonical.Inputs.Length == 0)
        {
            throw new ArgumentException("A verified snapshot requires native input versions.");
        }
        var json = JsonSerializer.Serialize(canonical);
        var hash = ContentFingerprint.ComputeSha256Hex(json);
        await using var db = new SqliteConnection(new SqliteConnectionStringBuilder(connectionString) { ForeignKeys = true }.ToString());
        await db.OpenAsync(cancellationToken);
        await using var transaction = (SqliteTransaction)await db.BeginTransactionAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT context_json,content_hash,recorded_ticks FROM agent_input_manifests WHERE id=$id";
        command.Parameters.AddWithValue("$id", canonical.RequestKey);
        await using (var prior = await command.ExecuteReaderAsync(cancellationToken))
        {
            if (await prior.ReadAsync(cancellationToken))
            {
                var snapshot = Decode(canonical.RequestKey, prior.GetString(0), prior.GetString(1), prior.GetInt64(2));
                if (snapshot.ContentHash != hash)
                {
                    throw new InvalidOperationException("Snapshot request keys are immutable.");
                }
                await transaction.CommitAsync(cancellationToken);
                return snapshot;
            }
        }
        // Keep only requested event hashes and reuse proof within this transaction, never across freezes.
        var archiveProofs = new Dictionary<string, (DateTimeOffset CapturedAt, HashSet<string> Rows)>(StringComparer.Ordinal);
        var wantedNewsVersions = canonical.Inputs.Where(input => input.Family == "news-event").Select(input => input.VersionId).ToHashSet(StringComparer.Ordinal);
        foreach (var input in canonical.Inputs)
        {
            await NativeSourceVerifier.VerifyAsync(db, transaction, connectionString, canonical, input, cancellationToken, archiveProofs, wantedNewsVersions);
        }
        var now = DateTimeOffset.UtcNow;
        command.CommandText = "INSERT INTO analysis_workflows VALUES($id,$json,$hash,$now) ON CONFLICT(id) DO NOTHING";
        command.Parameters.AddWithValue("$json", json);
        command.Parameters.AddWithValue("$hash", hash);
        command.Parameters.AddWithValue("$now", now.UtcTicks);
        await command.ExecuteNonQueryAsync(cancellationToken);
        command.CommandText = "SELECT request_json,context_hash FROM analysis_workflows WHERE id=$id";
        await using (var workflow = await command.ExecuteReaderAsync(cancellationToken))
        {
            if (!await workflow.ReadAsync(cancellationToken) || workflow.GetString(0) != json || workflow.GetString(1) != hash)
            {
                throw new InvalidOperationException("Workflow differs from its verified source snapshot.");
            }
        }
        command.CommandText = "INSERT INTO agent_input_manifests VALUES($id,$json,$hash,$now)";
        await command.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new(canonical.RequestKey, canonical, hash, now);
    }

    public async Task<VerifiedInputSnapshot?> ReadAsync(string id, CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT context_json,content_hash,recorded_ticks FROM agent_input_manifests WHERE id=$id";
        command.Parameters.AddWithValue("$id", id);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? Decode(id, reader.GetString(0), reader.GetString(1), reader.GetInt64(2)) : null;
    }

    private static VerifiedInputSnapshot Decode(string id, string json, string hash, long ticks)
    {
        if (ContentFingerprint.ComputeSha256Hex(json) != hash)
        {
            throw new InvalidDataException("Verified input snapshot checksum mismatch.");
        }
        var context = AnalysisContractIntegrity.Canonicalize(JsonSerializer.Deserialize<AnalysisContext>(json)
            ?? throw new InvalidDataException("Snapshot context is absent."));
        if (context.RequestKey != id)
        {
            throw new InvalidDataException("Snapshot identity differs from its context.");
        }
        return new(id, context, hash, new(ticks, TimeSpan.Zero));
    }
}
