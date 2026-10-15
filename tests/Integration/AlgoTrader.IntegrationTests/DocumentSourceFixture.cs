using System.Text;
using AlgoTrader.Domain;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.IntegrationTests;

public static class DocumentSourceFixture
{
    public static async Task<AnalysisDocumentSource> SeedAsync(string connection, DateTimeOffset at, DocumentTextStorageOptions? storageOptions = null)
    {
        await new SqliteDocumentCollectionStore(connection).InitializeAsync(CancellationToken.None);
        const string url = "https://example.org/report";
        const string text = "The retained central bank report contains complete evidence.";
        var provenance = new SqliteDocumentProvenanceStore(connection);
        var attempt = await provenance.BeginAttemptAsync(url, "fixture-v1", at, CancellationToken.None);
        await provenance.SaveCaptureAsync(new("capture", url, url, at, 200, "text/html", null, null, Encoding.UTF8.GetBytes(text), true, null), CancellationToken.None);
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync();
        await using var transaction = (SqliteTransaction)await db.BeginTransactionAsync();
        await using var seed = db.CreateCommand();
        seed.Transaction = transaction;
        seed.CommandText = "INSERT INTO historical_documents(id,provider,source_url,published_at,first_available_at,discovered_at,text,publisher) VALUES('document','fixture',$url,$at,$at,$at,$text,'fixture')";
        seed.Parameters.AddWithValue("$url", url);
        seed.Parameters.AddWithValue("$at", at.ToString("O"));
        seed.Parameters.AddWithValue("$text", text);
        await seed.ExecuteNonQueryAsync();
        var version = await DocumentVersionWriter.AppendAsync(db, transaction, "document", url, at, at, text, "article", "complete", "fixture-v1", "capture", attempt,
            "live-capture", "document-extracted", "capture", CancellationToken.None,
            storageOptions: storageOptions, extractionManifest: new("html", true, null, null, 0, 0, false, new string('A', 64), []));
        await transaction.CommitAsync();
        return await new SqliteDocumentSourceReader(connection).GetDocumentAsync("document:extraction:" + version, CancellationToken.None);
    }

}
