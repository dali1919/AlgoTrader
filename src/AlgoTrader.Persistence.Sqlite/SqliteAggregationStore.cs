using System.Text.Json;
using AlgoTrader.Application.Ports;
using AlgoTrader.DocumentProcessing;
using AlgoTrader.Domain;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteAggregationStore(string connectionString) : IAggregationStore
{
    public Task InitializeAsync(CancellationToken cancellationToken) => SqliteDataModelMigration.ApplyAsync(connectionString, "aggregation", 1, """
        CREATE TABLE aggregation_results(request_key TEXT PRIMARY KEY,request_hash TEXT NOT NULL CHECK(length(request_hash)=64),
            result_id TEXT NOT NULL UNIQUE,payload_json TEXT NOT NULL CHECK(json_valid(payload_json)),
            content_hash TEXT NOT NULL CHECK(length(content_hash)=64));
        CREATE TRIGGER immutable_aggregation_update BEFORE UPDATE ON aggregation_results
        BEGIN SELECT RAISE(ABORT,'Immutable aggregation'); END;
        CREATE TRIGGER immutable_aggregation_delete BEFORE DELETE ON aggregation_results
        BEGIN SELECT RAISE(ABORT,'Immutable aggregation'); END;
        """, cancellationToken);

    public async Task SaveAsync(StoredAggregation aggregation, CancellationToken cancellationToken)
    {
        Validate(aggregation);
        var json = JsonSerializer.Serialize(aggregation);
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = "INSERT INTO aggregation_results VALUES($key,$request,$id,$json,$hash) ON CONFLICT(request_key) DO NOTHING";
        command.Parameters.AddWithValue("$key", aggregation.Result.Context.RequestKey);
        command.Parameters.AddWithValue("$request", aggregation.RequestHash);
        command.Parameters.AddWithValue("$id", aggregation.Result.Id);
        command.Parameters.AddWithValue("$json", json);
        command.Parameters.AddWithValue("$hash", ContentFingerprint.ComputeSha256Hex(json));
        if (await command.ExecuteNonQueryAsync(cancellationToken) == 0)
        {
            var existing = await ReadAsync(aggregation.Result.Context.RequestKey, cancellationToken);
            var sameComputation = aggregation with
            {
                Result = aggregation.Result with
                {
                    RecordedAtUtc = existing!.Result.RecordedAtUtc
                }
            };
            if (JsonSerializer.Serialize(existing) != JsonSerializer.Serialize(sameComputation))
            {
                throw new InvalidOperationException("Aggregation request keys and retained parents are immutable.");
            }
        }
    }

    public async Task<StoredAggregation?> ReadAsync(string requestKey, CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT payload_json,content_hash,request_hash,result_id FROM aggregation_results WHERE request_key=$key";
        command.Parameters.AddWithValue("$key", requestKey);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }
        var json = reader.GetString(0);
        if (ContentFingerprint.ComputeSha256Hex(json) != reader.GetString(1))
        {
            throw new InvalidDataException("Aggregation checksum mismatch.");
        }
        var stored = JsonSerializer.Deserialize<StoredAggregation>(json) ?? throw new InvalidDataException("Aggregation payload is absent.");
        Validate(stored);
        if (stored.RequestHash != reader.GetString(2) || stored.Result.Id != reader.GetString(3) || stored.Result.Context.RequestKey != requestKey)
        {
            throw new InvalidDataException("Aggregation storage identity mismatch.");
        }
        return stored;
    }

    private static void Validate(StoredAggregation aggregation)
    {
        var result = AnalysisContractIntegrity.Canonicalize(aggregation.Result);
        if (result.Agent != "Aggregation" || result.PayloadSchema != "Aggregation/2"
            || aggregation.RequestHash.Length != 64 || !aggregation.RequestHash.All(Uri.IsHexDigit)
            || result.Id != "Aggregation:" + aggregation.RequestHash
            || aggregation.Parents is not { Length: > 0 and <= 12 }
            || result.Context.Inputs.Length != aggregation.Parents.Length
            || !aggregation.Parents.Select(parent => parent.Result.Id).OrderBy(id => id, StringComparer.Ordinal).SequenceEqual(result.ParentResultIds))
        {
            throw new ArgumentException("Invalid aggregation lineage.");
        }
        foreach (var parent in aggregation.Parents)
        {
            var canonical = AnalysisContractIntegrity.Canonicalize(parent.Result);
            var json = JsonSerializer.Serialize(canonical.Context);
            var reference = result.Context.Inputs.SingleOrDefault(input => input.VersionId == canonical.Id && input.Family == "agent-result");
            if (reference is null || reference.ContentHash != ContentFingerprint.ComputeSha256Hex(JsonSerializer.Serialize(canonical))
                || reference.AvailableAtUtc != canonical.Context.AsOfUtc || canonical.Context.AsOfUtc > result.Context.AsOfUtc
                || parent.Snapshot.Id != canonical.Context.RequestKey || JsonSerializer.Serialize(parent.Snapshot.Context) != json
                || parent.Snapshot.ContentHash != ContentFingerprint.ComputeSha256Hex(json))
            {
                throw new InvalidDataException("Aggregation parent proof is inconsistent.");
            }
        }
    }
}
