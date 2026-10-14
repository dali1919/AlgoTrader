using System.Text.Json;
using AlgoTrader.Application.Ports;
using AlgoTrader.DocumentProcessing;
using AlgoTrader.Domain;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteInstrumentCatalogStore(string connectionString) : IInstrumentCatalogStore
{
    public Task InitializeAsync(CancellationToken cancellationToken)
    {
        return SqliteDataModelMigration.ApplyAsync(connectionString, "instrument-catalog", 1,
            InstrumentCatalogSql.SchemaSql, cancellationToken);
    }

    public async Task SaveAsync(InstrumentCatalogSnapshot snapshot, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var canonical = InstrumentCatalog.Canonicalize(snapshot);
        var json = JsonSerializer.Serialize(canonical);
        var hash = ContentFingerprint.ComputeSha256Hex(json);
        var options = new SqliteConnectionStringBuilder(connectionString) { ForeignKeys = true };
        await using var db = new SqliteConnection(options.ToString());
        await db.OpenAsync(cancellationToken);
        await using var transaction = (SqliteTransaction)await db.BeginTransactionAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = InstrumentCatalogSql.InsertVersionSql;
        command.Parameters.AddWithValue("$id", canonical.Id);
        command.Parameters.AddWithValue("$json", json);
        command.Parameters.AddWithValue("$hash", hash);
        command.Parameters.AddWithValue("$created", DateTimeOffset.UtcNow.ToString("O"));
        if (await command.ExecuteNonQueryAsync(cancellationToken) == 0)
        {
            command.CommandText = InstrumentCatalogSql.ReadVersionSql;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken) || reader.GetString(1) != hash)
            {
                throw new InvalidOperationException("Catalog version IDs are immutable; create a new version.");
            }
        }
        else
        {
            command.CommandText = InstrumentCatalogSql.InsertRelationsSql;
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<InstrumentCatalogSnapshot?> GetAsync(string id, CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = InstrumentCatalogSql.ReadVersionSql;
        command.Parameters.AddWithValue("$id", id);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        var json = reader.GetString(0);
        if (ContentFingerprint.ComputeSha256Hex(json) != reader.GetString(1))
        {
            throw new InvalidDataException("Catalog snapshot checksum mismatch.");
        }

        var snapshot = JsonSerializer.Deserialize<InstrumentCatalogSnapshot>(json)
            ?? throw new InvalidDataException("Catalog snapshot is empty.");
        InstrumentCatalog.Validate(snapshot);
        return snapshot;
    }
}
