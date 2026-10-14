using System.Text.Json;
using AlgoTrader.Application.Ports;
using AlgoTrader.DocumentProcessing;
using AlgoTrader.Domain;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteAgentContractStore(string connectionString, TimeProvider? clock = null) : IAgentContractStore
{
    private const string Schema = """
        CREATE TABLE analysis_workflows(id TEXT PRIMARY KEY,request_json TEXT NOT NULL CHECK(json_valid(request_json)),
            context_hash TEXT NOT NULL CHECK(LENGTH(context_hash)=64),recorded_ticks INTEGER NOT NULL);
        CREATE TABLE agent_runs(id TEXT PRIMARY KEY,workflow_id TEXT NOT NULL REFERENCES analysis_workflows(id),
            agent TEXT NOT NULL,recorded_ticks INTEGER NOT NULL);
        CREATE TABLE agent_results(id TEXT PRIMARY KEY REFERENCES agent_runs(id),request_json TEXT NOT NULL CHECK(json_valid(request_json)),
            payload_json TEXT NOT NULL CHECK(json_valid(payload_json)),content_hash TEXT NOT NULL CHECK(LENGTH(content_hash)=64));
        CREATE TABLE agent_result_dependencies(result_id TEXT NOT NULL REFERENCES agent_results(id),
            parent_id TEXT NOT NULL REFERENCES agent_results(id),PRIMARY KEY(result_id,parent_id),CHECK(result_id!=parent_id));
        CREATE TRIGGER sealed_agent_dependency BEFORE INSERT ON agent_result_dependencies
        WHEN (SELECT COUNT(*) FROM agent_result_dependencies WHERE result_id=NEW.result_id) >=
            (SELECT json_array_length(payload_json,'$.ParentResultIds') FROM agent_results WHERE id=NEW.result_id)
        BEGIN SELECT RAISE(ABORT,'Completed result dependencies are immutable'); END;
        """;

    public Task InitializeAsync(CancellationToken cancellationToken)
    {
        var immutable = string.Join("\n", new[] { "analysis_workflows", "agent_runs", "agent_results", "agent_result_dependencies" }
            .SelectMany(table => new[] { "UPDATE", "DELETE" }.Select(operation =>
                $"CREATE TRIGGER immutable_{table}_{operation} BEFORE {operation} ON {table} BEGIN SELECT RAISE(ABORT,'Immutable analysis contract'); END;")));
        return SqliteDataModelMigration.ApplyAsync(connectionString, "analysis-contracts", 1, Schema + immutable, cancellationToken);
    }

    public async Task SaveContextAsync(AnalysisContext context, CancellationToken cancellationToken)
    {
        var canonical = AnalysisContractIntegrity.Canonicalize(context);
        var json = JsonSerializer.Serialize(canonical);
        await using var db = await OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = "INSERT INTO analysis_workflows VALUES($id,$json,$hash,$now) ON CONFLICT(id) DO NOTHING";
        command.Parameters.AddWithValue("$id", canonical.RequestKey);
        command.Parameters.AddWithValue("$json", json);
        command.Parameters.AddWithValue("$hash", ContentFingerprint.ComputeSha256Hex(json));
        command.Parameters.AddWithValue("$now", (clock ?? TimeProvider.System).GetUtcNow().UtcTicks);
        if (await command.ExecuteNonQueryAsync(cancellationToken) == 0)
        {
            command.CommandText = "SELECT request_json FROM analysis_workflows WHERE id=$id";
            if (await command.ExecuteScalarAsync(cancellationToken) as string != json)
            {
                throw new InvalidOperationException("Analysis request keys are immutable; use a new key.");
            }
        }
    }

    public async Task SaveResultAsync(AgentResultEnvelope result, CancellationToken cancellationToken)
    {
        var canonical = AnalysisContractIntegrity.Canonicalize(result);
        var requestJson = JsonSerializer.Serialize(canonical with
        {
            RecordedAtUtc = DateTimeOffset.UnixEpoch
        });
        await using var db = await OpenAsync(cancellationToken);
        await using var transaction = (SqliteTransaction)await db.BeginTransactionAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$id", canonical.Id);
        command.CommandText = "SELECT request_json FROM agent_results WHERE id=$id";
        var existing = await command.ExecuteScalarAsync(cancellationToken) as string;
        if (existing is not null)
        {
            if (existing != requestJson)
            {
                throw new InvalidOperationException("Analysis result IDs are immutable; use a new result version.");
            }
            await transaction.CommitAsync(cancellationToken);
            return;
        }
        command.Parameters.AddWithValue("$workflow", canonical.Context.RequestKey);
        command.CommandText = "SELECT request_json,context_hash FROM analysis_workflows WHERE id=$workflow";
        await using (var context = await command.ExecuteReaderAsync(cancellationToken))
        {
            if (!await context.ReadAsync(cancellationToken) || context.GetString(0) != JsonSerializer.Serialize(canonical.Context)
                || ContentFingerprint.ComputeSha256Hex(context.GetString(0)) != context.GetString(1))
            {
                throw new ArgumentException("Result does not match a registered analysis context.");
            }
        }
        if (canonical.Context.TemporalPolicyVersion.StartsWith("native-source-", StringComparison.Ordinal))
        {
            command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='agent_input_manifests'";
            if (Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken)) != 1)
            {
                throw new ArgumentException("Native-source results require a frozen input snapshot.");
            }
            command.CommandText = "SELECT context_json,content_hash FROM agent_input_manifests WHERE id=$workflow";
            await using var snapshot = await command.ExecuteReaderAsync(cancellationToken);
            if (!await snapshot.ReadAsync(cancellationToken) || snapshot.GetString(0) != JsonSerializer.Serialize(canonical.Context)
                || ContentFingerprint.ComputeSha256Hex(snapshot.GetString(0)) != snapshot.GetString(1))
            {
                throw new ArgumentException("Native-source result differs from its verified frozen input snapshot.");
            }
        }
        foreach (var parentId in canonical.ParentResultIds)
        {
            command.Parameters.AddWithValue("$parent", parentId);
            command.CommandText = "SELECT payload_json,content_hash FROM agent_results WHERE id=$parent";
            await using var parent = await command.ExecuteReaderAsync(cancellationToken);
            if (!await parent.ReadAsync(cancellationToken)
                || !AnalysisContractIntegrity.Compatible(Decode(parent.GetString(0), parent.GetString(1)).Context, canonical.Context))
            {
                throw new ArgumentException("Parent result is missing or incompatible with this analysis context.");
            }
            command.Parameters.RemoveAt("$parent");
        }
        canonical = canonical with
        {
            RecordedAtUtc = (clock ?? TimeProvider.System).GetUtcNow()
        };
        canonical = AnalysisContractIntegrity.Canonicalize(canonical);
        var json = JsonSerializer.Serialize(canonical);
        command.CommandText = "INSERT INTO agent_runs VALUES($id,$workflow,$agent,$now); INSERT INTO agent_results VALUES($id,$request,$json,$hash)";
        command.Parameters.AddWithValue("$agent", canonical.Agent);
        command.Parameters.AddWithValue("$now", canonical.RecordedAtUtc.UtcTicks);
        command.Parameters.AddWithValue("$request", requestJson);
        command.Parameters.AddWithValue("$json", json);
        command.Parameters.AddWithValue("$hash", ContentFingerprint.ComputeSha256Hex(json));
        await command.ExecuteNonQueryAsync(cancellationToken);
        foreach (var parentId in canonical.ParentResultIds)
        {
            command.CommandText = "INSERT INTO agent_result_dependencies VALUES($id,$parent)";
            command.Parameters.AddWithValue("$parent", parentId);
            await command.ExecuteNonQueryAsync(cancellationToken);
            command.Parameters.RemoveAt("$parent");
        }
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<AgentResultEnvelope?> GetResultAsync(string id, CancellationToken cancellationToken)
    {
        await using var db = await OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT payload_json,content_hash FROM agent_results WHERE id=$id";
        command.Parameters.AddWithValue("$id", id);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? Decode(reader.GetString(0), reader.GetString(1)) : null;
    }

    private static AgentResultEnvelope Decode(string json, string hash)
    {
        if (ContentFingerprint.ComputeSha256Hex(json) != hash)
        {
            throw new InvalidDataException("Analysis result checksum mismatch.");
        }
        return AnalysisContractIntegrity.Canonicalize(JsonSerializer.Deserialize<AgentResultEnvelope>(json)
            ?? throw new InvalidDataException("Analysis result is absent."));
    }

    private async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder(connectionString) { ForeignKeys = true }.ToString());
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
}
