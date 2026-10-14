using AlgoTrader.Domain;
using AlgoTrader.DocumentProcessing;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

internal static class OfficialFilingDocumentWriter
{
    internal static async Task<string> SaveAsync(string connectionString, DocumentArchiveInput input, SecFilingDescriptor filing,
        string text, DocumentExtractionManifest manifest, string status, CancellationToken cancellationToken)
    {
        var documentId = "sec:" + filing.IssuerCik + ":" + filing.Accession;
        await using var db = new SqliteConnection(new SqliteConnectionStringBuilder(connectionString) { ForeignKeys = true }.ToString());
        await db.OpenAsync(cancellationToken);
        await using var transaction = (SqliteTransaction)await db.BeginTransactionAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO historical_documents(id,provider,source_url,published_at,first_available_at,discovered_at,text,publisher)
            VALUES($id,'SEC',$url,$published,$published,$observed,'','SEC') ON CONFLICT(id) DO NOTHING;
            """;
        command.Parameters.AddWithValue("$id", documentId);
        command.Parameters.AddWithValue("$url", filing.PrimaryUrl);
        command.Parameters.AddWithValue("$published", filing.PublishedAtUtc.ToString("O"));
        command.Parameters.AddWithValue("$observed", input.Capture.CapturedAt.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken);
        var version = await DocumentVersionWriter.AppendAsync(db, transaction, documentId, filing.PrimaryUrl, filing.PublishedAtUtc,
            filing.PublishedAtUtc, text, "financial-report", status, "sec-full-v1", input.Capture.Id, input.AttemptId,
            "official-filing-reconstruction", filing.PublicationBasis, input.Capture.Id, cancellationToken, "SEC", "SEC",
            new DocumentTextStorageOptions { EnableExternalTextWrites = true }, manifest);
        await SqliteDocumentProvenanceStore.CompleteInTransactionAsync(db, transaction,
            new(input.AttemptId, input.Capture.Id, DateTimeOffset.UtcNow, status, status == "complete" ? null : "IncompleteFilingExtraction", version), cancellationToken);
        await SqliteDocumentIngestionStore.CompleteInTransactionAsync(db, transaction, input.ItemId, "accepted", null, cancellationToken, documentId, version);
        await transaction.CommitAsync(cancellationToken);
        return documentId + ":extraction:" + version;
    }
}
