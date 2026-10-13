using AlgoTrader.Domain;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

public sealed class ArchiveDocumentProjectionStore(string connectionString)
{
    public async Task<int> SaveAsync(DocumentArchiveInput input, string documentId, string provider, string url,
        DateTimeOffset availableAt, string text, string publisher, string extractor, bool versioned, CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(new SqliteConnectionStringBuilder(connectionString) { ForeignKeys = true }.ToString());
        await db.OpenAsync(cancellationToken);
        await using var transaction = (SqliteTransaction)await db.BeginTransactionAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO historical_documents(id,provider,source_url,published_at,first_available_at,discovered_at,text,publisher,verified)
            VALUES($id,$provider,$url,$at,$at,$now,$text,$publisher,0) ON CONFLICT(id) DO NOTHING;
            """;
        command.Parameters.AddWithValue("$id", documentId);
        command.Parameters.AddWithValue("$provider", provider);
        command.Parameters.AddWithValue("$url", url);
        command.Parameters.AddWithValue("$at", availableAt.ToUniversalTime().ToString("O"));
        command.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("$text", text);
        command.Parameters.AddWithValue("$publisher", publisher);
        var inserted = await command.ExecuteNonQueryAsync(cancellationToken);
        if (inserted == 0 && !versioned)
        {
            command.CommandText = """
                SELECT COUNT(*) FROM historical_documents WHERE id=$id AND provider=$provider AND source_url=$url
                    AND published_at=$at AND first_available_at=$at AND text=$text AND publisher=$publisher;
                """;
            if (Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken)) != 1)
            {
                throw new InvalidDataException("ConflictingStoredDocument");
            }
        }
        long? versionId = null;
        if (versioned)
        {
            versionId = await DocumentVersionWriter.AppendAsync(db, transaction, documentId, url, availableAt,
                availableAt, text, "article", "complete", extractor, input.Capture.Id, input.AttemptId,
                "archive-capture-reconstruction", "archive-capture-not-publication", input.Capture.Id,
                cancellationToken, provider, publisher);
            await SqliteDocumentProvenanceStore.CompleteInTransactionAsync(db, transaction,
                new(input.AttemptId, input.Capture.Id, DateTimeOffset.UtcNow, "complete", null, versionId), cancellationToken);
        }
        await SqliteDocumentIngestionStore.CompleteInTransactionAsync(db, transaction, input.ItemId, "accepted", null,
            cancellationToken, documentId, versionId);
        await transaction.CommitAsync(cancellationToken);
        return inserted;
    }
}
