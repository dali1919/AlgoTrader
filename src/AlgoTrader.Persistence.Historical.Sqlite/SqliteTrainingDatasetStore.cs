using System.Text.Json;
using AlgoTrader.Application.Ports;
using AlgoTrader.DocumentProcessing;
using AlgoTrader.Domain;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteTrainingDatasetStore(string connectionString) : ITrainingDatasetStore
{
    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await new SqliteInstrumentCatalogStore(connectionString).InitializeAsync(cancellationToken);
        await SqliteDataModelMigration.ApplyAsync(connectionString, "training-datasets", 1,
            TrainingDatasetSql.SchemaSql, cancellationToken);
        await new SqliteEventEvidenceStore(connectionString).InitializeAsync(cancellationToken);
        await SqliteDataModelMigration.ApplyAsync(connectionString, "training-datasets", 2,
            TrainingEvidenceSql.SchemaSql, cancellationToken);
    }

    public async Task SaveAsync(TrainingDatasetSnapshot snapshot, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var canonical = TrainingDatasetIntegrity.Canonicalize(snapshot);
        var options = new SqliteConnectionStringBuilder(connectionString) { ForeignKeys = true };
        await using var db = new SqliteConnection(options.ToString());
        await db.OpenAsync(cancellationToken);
        HistoricalDocumentResearchSql.RegisterTimestampFunctions(db);
        await using var transaction = (SqliteTransaction)await db.BeginTransactionAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.Transaction = transaction;
        await VerifyEvidenceAsync(command, canonical, cancellationToken);
        command.Parameters.Clear();
        command.Parameters.AddWithValue("$count", canonical.FeatureSchema.FeatureNames.Length);
        await InsertImmutableAsync(command, TrainingDatasetSql.InsertSchemaSql, TrainingDatasetSql.ReadSchemaSql,
            canonical.FeatureSchema.Id, JsonSerializer.Serialize(canonical.FeatureSchema), cancellationToken);
        command.Parameters.Clear();
        command.Parameters.AddWithValue("$horizon", canonical.OutcomeDefinition.HorizonDays);
        await InsertImmutableAsync(command, TrainingDatasetSql.InsertDefinitionSql, TrainingDatasetSql.ReadDefinitionSql,
            canonical.OutcomeDefinition.Id, JsonSerializer.Serialize(canonical.OutcomeDefinition), cancellationToken);
        command.Parameters.Clear();
        command.Parameters.AddWithValue("$catalog", canonical.CatalogVersionId);
        command.Parameters.AddWithValue("$instrument", canonical.InstrumentId);
        command.Parameters.AddWithValue("$category", canonical.Category);
        command.Parameters.AddWithValue("$schema", canonical.FeatureSchema.Id);
        command.Parameters.AddWithValue("$definition", canonical.OutcomeDefinition.Id);
        command.Parameters.AddWithValue("$created", DateTimeOffset.UtcNow.ToString("O"));
        bool inserted;
        try
        {
            inserted = await InsertImmutableAsync(command, TrainingDatasetSql.InsertDatasetSql, TrainingDatasetSql.ReadMatchingDatasetSql,
                canonical.Id, JsonSerializer.Serialize(canonical), cancellationToken);
        }
        catch (SqliteException exception) when (exception.SqliteExtendedErrorCode == 787)
        {
            throw new ArgumentException("Dataset instrument must exist in the referenced catalog version.", nameof(snapshot), exception);
        }
        if (inserted)
        {
            await InsertObservationsAsync(command, canonical, cancellationToken);
            if (canonical.EvidenceLinks is not null)
            {
                command.Parameters.Clear();
                command.CommandText = TrainingEvidenceSql.InsertSql;
                command.Parameters.AddWithValue("$dataset", canonical.Id);
                command.Parameters.AddWithValue("$links", JsonSerializer.Serialize(canonical.EvidenceLinks));
                await command.ExecuteNonQueryAsync(cancellationToken);
            }
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<TrainingDatasetSnapshot?> GetAsync(string id, CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = TrainingDatasetSql.ReadDatasetSql;
        command.Parameters.AddWithValue("$id", id);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        var json = reader.GetString(0);
        if (ContentFingerprint.ComputeSha256Hex(json) != reader.GetString(1))
        {
            throw new InvalidDataException("Training dataset checksum mismatch.");
        }

        var snapshot = JsonSerializer.Deserialize<TrainingDatasetSnapshot>(json)
            ?? throw new InvalidDataException("Training dataset is empty.");
        return TrainingDatasetIntegrity.Canonicalize(snapshot);
    }

    private static async Task VerifyEvidenceAsync(SqliteCommand command, TrainingDatasetSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        var validations = snapshot.EvidenceLinks?.Select(link => link.Validation).DistinctBy(item => item.Id)
            ?? Enumerable.Empty<EventEvidenceValidation>();
        foreach (var validation in validations)
        {
            command.Parameters.Clear();
            command.CommandText = EventEvidenceSql.ReadSql;
            command.Parameters.AddWithValue("$id", validation.Id);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                throw new ArgumentException("Dataset evidence validation version is not registered.");
            }

            var stored = SqliteEventEvidenceStore.Decode(reader.GetString(0), reader.GetString(1));
            if (JsonSerializer.Serialize(stored) != JsonSerializer.Serialize(validation))
            {
                throw new ArgumentException("Dataset evidence does not match its registered validation version.");
            }
        }
    }

    private static async Task<bool> InsertImmutableAsync(SqliteCommand command, string insertSql, string readSql,
        string id, string json, CancellationToken cancellationToken)
    {
        command.CommandText = insertSql;
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$json", json);
        command.Parameters.AddWithValue("$hash", ContentFingerprint.ComputeSha256Hex(json));
        if (await command.ExecuteNonQueryAsync(cancellationToken) != 0)
        {
            return true;
        }

        command.CommandText = readSql;
        if (await command.ExecuteScalarAsync(cancellationToken) as string != json)
        {
            throw new InvalidOperationException("Training dataset, schema and outcome definition IDs are immutable; create a new version.");
        }

        return false;
    }

    private static async Task InsertObservationsAsync(SqliteCommand command, TrainingDatasetSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        command.Parameters.Clear();
        command.CommandText = TrainingDatasetSql.InsertFeatureSql;
        command.Parameters.AddWithValue("$dataset", snapshot.Id);
        var eventId = command.Parameters.Add("$event", SqliteType.Text);
        var asOf = command.Parameters.Add("$asof", SqliteType.Integer);
        var available = command.Parameters.Add("$available", SqliteType.Integer);
        var values = command.Parameters.Add("$values", SqliteType.Text);
        foreach (var observation in snapshot.Observations)
        {
            eventId.Value = observation.EventId;
            asOf.Value = observation.AsOf.UtcTicks;
            available.Value = observation.AvailableAt.UtcTicks;
            values.Value = JsonSerializer.Serialize(observation.Values);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        command.Parameters.Clear();
        command.CommandText = TrainingDatasetSql.InsertLabelSql;
        command.Parameters.AddWithValue("$dataset", snapshot.Id);
        eventId = command.Parameters.Add("$event", SqliteType.Text);
        asOf = command.Parameters.Add("$asof", SqliteType.Integer);
        available = command.Parameters.Add("$available", SqliteType.Integer);
        var known = command.Parameters.Add("$known", SqliteType.Integer);
        var occurred = command.Parameters.Add("$occurred", SqliteType.Integer);
        var forwardReturn = command.Parameters.Add("$return", SqliteType.Real);
        var evidence = command.Parameters.Add("$evidence", SqliteType.Text);
        foreach (var label in snapshot.Labels)
        {
            eventId.Value = label.EventId;
            asOf.Value = label.AsOf.UtcTicks;
            known.Value = label.OutcomeKnownAt.UtcTicks;
            available.Value = label.AvailableAt.UtcTicks;
            occurred.Value = label.Occurred ? 1 : 0;
            forwardReturn.Value = (object?)label.ForwardReturn ?? DBNull.Value;
            evidence.Value = (object?)label.EvidenceUrl ?? DBNull.Value;
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
    }
}
