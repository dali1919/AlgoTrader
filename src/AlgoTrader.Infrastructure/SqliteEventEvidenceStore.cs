using System.Globalization;
using System.Text.Json;
using AlgoTrader.Application.Ports;
using AlgoTrader.DocumentProcessing;
using AlgoTrader.Domain;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteEventEvidenceStore(string connectionString, TimeProvider? clock = null, IDocumentEvidenceResolver? documentaryEvidence = null) : IEventEvidenceStore
{
    public Task InitializeAsync(CancellationToken cancellationToken) =>
        SqliteDataModelMigration.ApplyAsync(connectionString, "event-evidence", 1, EventEvidenceSql.SchemaSql, cancellationToken);

    public async Task<EventEvidenceValidation> SaveAsync(EventValidationRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var canonical = EventEvidenceIntegrity.Canonicalize(request);
        var recordedAt = (clock ?? TimeProvider.System).GetUtcNow();
        if (canonical.ReviewedAt > recordedAt)
        {
            throw new ArgumentException("Event review cannot be in the future.", nameof(request));
        }

        var options = new SqliteConnectionStringBuilder(connectionString) { ForeignKeys = true };
        await using var db = new SqliteConnection(options.ToString());
        await db.OpenAsync(cancellationToken);
        HistoricalDocumentResearchSql.RegisterTimestampFunctions(db);
        await using var transaction = (SqliteTransaction)await db.BeginTransactionAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = EventEvidenceSql.ReadSql;
        command.Parameters.AddWithValue("$id", canonical.Id);
        var requestJson = JsonSerializer.Serialize(canonical);
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            if (await reader.ReadAsync(cancellationToken))
            {
                if (reader.GetString(2) != requestJson)
                {
                    throw new InvalidOperationException("Event validation version IDs are immutable; create a new version.");
                }

                return Decode(reader.GetString(0), reader.GetString(1));
            }
        }

        var evidence = new List<FrozenDocumentEvidence>();
        foreach (var reference in canonical.Evidence)
        {
            evidence.Add(documentaryEvidence is null
                ? await TryResolveAsync(command, reference, canonical.ReviewedAt, cancellationToken)
                    ?? throw new ArgumentException("Document version is missing, incomplete or unavailable at review.")
                : await documentaryEvidence.ResolveAsync(reference, canonical.ReviewedAt, cancellationToken));
        }

        var validation = EventEvidenceIntegrity.Canonicalize(new EventEvidenceValidation(canonical.Id, canonical.EventId,
            canonical.Category, canonical.Occurred, canonical.ReviewedAt, recordedAt, canonical.Reviewer, canonical.Method,
            canonical.Rationale, evidence.ToArray()));
        var json = JsonSerializer.Serialize(validation);
        command.Parameters.Clear();
        command.CommandText = EventEvidenceSql.InsertSql;
        command.Parameters.AddWithValue("$id", validation.Id);
        command.Parameters.AddWithValue("$event", validation.EventId);
        command.Parameters.AddWithValue("$category", validation.Category);
        command.Parameters.AddWithValue("$occurred", validation.Occurred ? 1 : 0);
        command.Parameters.AddWithValue("$reviewed", validation.ReviewedAt.UtcTicks);
        command.Parameters.AddWithValue("$recorded", validation.RecordedAt.UtcTicks);
        command.Parameters.AddWithValue("$request", requestJson);
        command.Parameters.AddWithValue("$payload", json);
        command.Parameters.AddWithValue("$hash", ContentFingerprint.ComputeSha256Hex(json));
        await command.ExecuteNonQueryAsync(cancellationToken);
        command.CommandText = EventEvidenceSql.InsertEvidenceSql;
        await command.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return validation;
    }

    public async Task<EventEvidenceValidation?> GetAsync(string id, CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = EventEvidenceSql.ReadSql;
        command.Parameters.AddWithValue("$id", id);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? Decode(reader.GetString(0), reader.GetString(1)) : null;
    }

    internal static EventEvidenceValidation Decode(string json, string hash)
    {
        if (ContentFingerprint.ComputeSha256Hex(json) != hash)
        {
            throw new InvalidDataException("Event evidence validation checksum mismatch.");
        }

        var validation = JsonSerializer.Deserialize<EventEvidenceValidation>(json)
            ?? throw new InvalidDataException("Event evidence validation is empty.");
        return EventEvidenceIntegrity.Canonicalize(validation);
    }

    internal static async Task<FrozenDocumentEvidence?> TryResolveAsync(SqliteCommand command, EvidenceExcerptRequest reference,
        DateTimeOffset reviewedAt, CancellationToken cancellationToken)
    {
        command.Parameters.Clear();
        command.CommandText = EventEvidenceSql.ReadSourceSql;
        command.Parameters.AddWithValue("$document", reference.DocumentVersionId);
        command.Parameters.AddWithValue("$reviewed", reviewedAt.UtcTicks);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        string text;
        try
        {
            text = await new VerifiedDocumentContentReader(command.Connection?.ConnectionString
                ?? throw new InvalidOperationException("Evidence transaction connection is absent."))
                .ReadTextAsync(reference.DocumentVersionId, cancellationToken);
        }
        catch (InvalidDataException exception)
        {
            throw new ArgumentException("Document checksum does not match the registered version.", exception);
        }
        var actualHash = ContentFingerprint.ComputeSha256Hex(text);
        if (actualHash != reference.ExpectedContentHash || actualHash != reader.GetString(5).ToUpperInvariant()
            || !text.Contains(reference.Excerpt, StringComparison.Ordinal))
        {
            throw new ArgumentException("Document checksum or quoted excerpt does not match the registered version.");
        }

        var result = new FrozenDocumentEvidence(reader.GetString(0), reader.GetString(1),
            DateTimeOffset.Parse(reader.GetString(2), CultureInfo.InvariantCulture),
            DateTimeOffset.Parse(reader.GetString(3), CultureInfo.InvariantCulture), actualHash, reference.Excerpt);
        if (await reader.ReadAsync(cancellationToken))
        {
            throw new ArgumentException("Ambiguous documentary version identity.");
        }

        return result;
    }
}
