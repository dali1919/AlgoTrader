using System.Text.Json;
using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteDocumentIngestionStore(string connectionString) : IDocumentIngestionStore
{
    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await SqliteDataModelMigration.ApplyAsync(connectionString, "document-ingestion", 1, DocumentIngestionSql.SchemaSql, cancellationToken);
        await SqliteDataModelMigration.ApplyAsync(connectionString, "document-ingestion", 2, DocumentIngestionSql.SealOutputsSql, cancellationToken);
    }

    public async Task<string> BeginRunAsync(string provider, string operation, string settingsJson,
        CancellationToken cancellationToken, string? id = null)
    {
        ValidateText(provider);
        ValidateText(operation);
        ValidateJson(settingsJson);
        id ??= Guid.NewGuid().ToString("N");
        ValidateText(id);
        await using var db = await OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = """
            INSERT INTO document_ingestion_runs VALUES($id,$provider,$operation,$settings,$at)
            ON CONFLICT(id) DO NOTHING;
            """;
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$provider", provider);
        command.Parameters.AddWithValue("$operation", operation);
        command.Parameters.AddWithValue("$settings", settingsJson);
        command.Parameters.AddWithValue("$at", DateTimeOffset.UtcNow.UtcTicks);
        if (await command.ExecuteNonQueryAsync(cancellationToken) == 0)
        {
            command.CommandText = "SELECT COUNT(*) FROM document_ingestion_runs WHERE id=$id AND provider=$provider AND operation=$operation AND settings_json=$settings";
            if (Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken)) != 1)
            {
                throw new InvalidOperationException("Run ID already has different inputs.");
            }
        }
        return id;
    }

    public async Task<string> BeginItemAsync(string runId, string kind, string sourceUrl, string payloadJson,
        CancellationToken cancellationToken, string? parentItemId = null, string? id = null)
    {
        ValidateText(kind);
        ValidateJson(payloadJson);
        if (!Uri.TryCreate(sourceUrl, UriKind.Absolute, out var uri) || uri.Scheme != "https" || uri.UserInfo.Length != 0 || sourceUrl.Length > 4000)
        {
            throw new ArgumentException("Journal source must be an HTTPS URL without credentials.");
        }
        id ??= Guid.NewGuid().ToString("N");
        ValidateText(id);
        await using var db = await OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = "INSERT INTO document_ingestion_items VALUES($id,$run,$kind,$url,$payload,$parent,$at)";
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$run", runId);
        command.Parameters.AddWithValue("$kind", kind);
        command.Parameters.AddWithValue("$url", sourceUrl);
        command.Parameters.AddWithValue("$payload", payloadJson);
        command.Parameters.AddWithValue("$parent", (object?)parentItemId ?? DBNull.Value);
        command.Parameters.AddWithValue("$at", DateTimeOffset.UtcNow.UtcTicks);
        await command.ExecuteNonQueryAsync(cancellationToken);
        return id;
    }

    public async Task AttachCaptureAsync(string itemId, string captureId, CancellationToken cancellationToken)
    {
        await using var db = await OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = "INSERT INTO document_ingestion_captures VALUES($item,$capture) ON CONFLICT(item_id) DO NOTHING";
        command.Parameters.AddWithValue("$item", itemId);
        command.Parameters.AddWithValue("$capture", captureId);
        if (await command.ExecuteNonQueryAsync(cancellationToken) == 0)
        {
            command.CommandText = "SELECT capture_id FROM document_ingestion_captures WHERE item_id=$item";
            if (await command.ExecuteScalarAsync(cancellationToken) as string != captureId)
            {
                throw new InvalidOperationException("Item capture cannot be replaced.");
            }
        }
    }

    public async Task CompleteItemAsync(string itemId, string status, string? reason, CancellationToken cancellationToken)
    {
        await using var db = await OpenAsync(cancellationToken);
        await using var transaction = (SqliteTransaction)await db.BeginTransactionAsync(cancellationToken);
        await CompleteInTransactionAsync(db, transaction, itemId, status, reason, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public static async Task CompleteInTransactionAsync(SqliteConnection db, SqliteTransaction transaction,
        string itemId, string status, string? reason, CancellationToken cancellationToken, string? documentId = null, long? versionId = null)
    {
        if (status is not ("accepted" or "quarantined" or "empty" or "capped")
            || status != "accepted" && string.IsNullOrWhiteSpace(reason) || reason is { Length: > 4000 }
            || documentId is not null && status != "accepted" || versionId.HasValue && documentId is null)
        {
            throw new ArgumentException("Invalid ingestion outcome.");
        }
        await using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$item", itemId);
        if (documentId is not null)
        {
            command.CommandText = "INSERT INTO document_ingestion_outputs VALUES($item,$document,$version) ON CONFLICT(item_id,document_id) DO NOTHING";
            command.Parameters.AddWithValue("$document", documentId);
            command.Parameters.AddWithValue("$version", (object?)versionId ?? DBNull.Value);
            if (await command.ExecuteNonQueryAsync(cancellationToken) == 0)
            {
                command.CommandText = "SELECT COUNT(*) FROM document_ingestion_outputs WHERE item_id=$item AND document_id=$document AND version_id IS $version";
                if (Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken)) != 1)
                {
                    throw new InvalidOperationException("Output lineage is immutable.");
                }
            }
        }
        command.CommandText = "INSERT INTO document_ingestion_outcomes VALUES($item,$status,$reason,$at) ON CONFLICT(item_id) DO NOTHING";
        command.Parameters.AddWithValue("$status", status);
        command.Parameters.AddWithValue("$reason", (object?)reason ?? DBNull.Value);
        command.Parameters.AddWithValue("$at", DateTimeOffset.UtcNow.UtcTicks);
        if (await command.ExecuteNonQueryAsync(cancellationToken) == 0)
        {
            command.CommandText = "SELECT COUNT(*) FROM document_ingestion_outcomes WHERE item_id=$item AND status=$status AND reason IS $reason";
            if (Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken)) != 1)
            {
                throw new InvalidOperationException("Outcome is immutable; create a new attempt.");
            }
        }
    }

    public async Task FinishRunAsync(string runId, CancellationToken cancellationToken)
    {
        await using var db = await OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = "INSERT INTO document_ingestion_run_results VALUES($run,$at) ON CONFLICT(run_id) DO NOTHING";
        command.Parameters.AddWithValue("$run", runId);
        command.Parameters.AddWithValue("$at", DateTimeOffset.UtcNow.UtcTicks);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<DocumentIngestionItem?> GetItemAsync(string itemId, CancellationToken cancellationToken)
    {
        await using var db = await OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = DocumentIngestionSql.ItemSelectSql + " WHERE i.id=$id";
        command.Parameters.AddWithValue("$id", itemId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadItem(reader) : null;
    }

    public async Task<DocumentIngestionItem[]> ReadItemsAsync(string runId, bool issuesOnly, int limit, CancellationToken cancellationToken, int offset = 0)
    {
        if (limit is < 1 or > 1000 || offset < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(limit));
        }
        await using var db = await OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = DocumentIngestionSql.ItemSelectSql + " WHERE i.run_id=$run AND ($all=1 OR o.status IS NULL OR o.status!='accepted') ORDER BY i.started_ticks,i.id LIMIT $n OFFSET $offset";
        command.Parameters.AddWithValue("$run", runId);
        command.Parameters.AddWithValue("$all", issuesOnly ? 0 : 1);
        command.Parameters.AddWithValue("$n", limit);
        command.Parameters.AddWithValue("$offset", offset);
        var items = new List<DocumentIngestionItem>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            items.Add(ReadItem(reader));
        }
        return items.ToArray();
    }

    public async Task<DocumentIngestionRun?> GetRunAsync(string runId, CancellationToken cancellationToken)
    {
        await using var db = await OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = """
            SELECT r.id,r.provider,r.operation,r.settings_json,r.started_ticks,z.finished_ticks,
                (SELECT COUNT(*) FROM document_ingestion_items i WHERE i.run_id=r.id),
                (SELECT COUNT(*) FROM document_ingestion_items i WHERE i.run_id=r.id AND NOT EXISTS(SELECT 1 FROM document_ingestion_outcomes o WHERE o.item_id=i.id)),
                (SELECT COUNT(*) FROM document_ingestion_items i JOIN document_ingestion_outcomes o ON o.item_id=i.id WHERE i.run_id=r.id AND o.status='quarantined')
            FROM document_ingestion_runs r LEFT JOIN document_ingestion_run_results z ON z.run_id=r.id WHERE r.id=$run;
            """;
        command.Parameters.AddWithValue("$run", runId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }
        return new(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
            new(reader.GetInt64(4), TimeSpan.Zero), reader.IsDBNull(5) ? null : new DateTimeOffset(reader.GetInt64(5), TimeSpan.Zero),
            reader.GetInt32(6), reader.GetInt32(7), reader.GetInt32(8));
    }

    public async Task<DocumentIngestionRun[]> ReadRunsAsync(int limit, CancellationToken cancellationToken)
    {
        if (limit is < 1 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(limit));
        }
        var ids = new List<string>();
        await using (var db = await OpenAsync(cancellationToken))
        {
            await using var command = db.CreateCommand();
            command.CommandText = "SELECT id FROM document_ingestion_runs ORDER BY started_ticks DESC,id LIMIT $n";
            command.Parameters.AddWithValue("$n", limit);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                ids.Add(reader.GetString(0));
            }
        }
        var runs = new List<DocumentIngestionRun>();
        foreach (var id in ids)
        {
            runs.Add((await GetRunAsync(id, cancellationToken))!);
        }
        return runs.ToArray();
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

    private static DocumentIngestionItem ReadItem(SqliteDataReader reader) => new(reader.GetString(0), reader.GetString(1),
        reader.GetString(2), reader.GetString(3), reader.GetString(4), reader.IsDBNull(5) ? null : reader.GetString(5),
        reader.IsDBNull(6) ? null : reader.GetString(6), reader.GetString(7), reader.IsDBNull(8) ? null : reader.GetString(8));

    private static void ValidateText(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        if (value.Length > 128)
        {
            throw new ArgumentException("Journal identifier exceeds limit.");
        }
    }

    private static void ValidateJson(string value)
    {
        if (value.Length > 131072)
        {
            throw new ArgumentException("Journal payload exceeds limit.");
        }
        using var document = JsonDocument.Parse(value);
    }
}
