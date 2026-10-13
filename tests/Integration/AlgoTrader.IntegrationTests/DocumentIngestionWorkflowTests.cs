using System.IO.Compression;
using System.Net;
using System.Text;
using AlgoTrader.HostV6;
using AlgoTrader.Domain;
using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace AlgoTrader.IntegrationTests;

public sealed class DocumentIngestionWorkflowTests
{
    [Test]
    public async Task ReplayAsync_CappedArchiveAfterRestart_UsesStoredBytesAndIsIdempotent()
    {
        await using var database = SqliteTestDatabase.Create(nameof(DocumentIngestionWorkflowTests));
        var handler = new ResponseHandler(CreateArchive(2));
        using var http = new HttpClient(handler);
        var adapter = new HistoricalDocumentAdapters(http, database.ConnectionString, NullLogger<HistoricalDocumentAdapters>.Instance);
        await adapter.InitializeAsync(CancellationToken.None);
        var first = await adapter.ImportGdeltDailyAsync(new(new(2020, 1, 2), new(2020, 1, 2), MaxRowsPerDay: 1), CancellationToken.None);
        var store = new SqliteDocumentIngestionStore(database.ConnectionString);
        var original = (await store.ReadItemsAsync(first.RunId!, false, 10, CancellationToken.None)).Single(item => item.Kind == "gdelt-archive");
        var replay = new DocumentIngestionReplayService(database.ConnectionString, adapter,
            new CommonCrawlWarcReader(http, database.ConnectionString, NullLogger<CommonCrawlWarcReader>.Instance));

        var result = await replay.ReplayAsync(new(original.Id, "replay-full", MaxRows: 10), CancellationToken.None);
        var repeated = await replay.ReplayAsync(new(original.Id, "replay-full", MaxRows: 10), CancellationToken.None);

        Assert.That(original.Status, Is.EqualTo("capped"));
        Assert.That(result.FinishedAt, Is.Not.Null);
        Assert.That(result.Pending, Is.Zero);
        Assert.That(repeated.Id, Is.EqualTo(result.Id));
        Assert.That(handler.Requests, Is.EqualTo(1), "Replay must not access the network");
        Assert.That(await ScalarAsync(database, "SELECT COUNT(*) FROM historical_documents"), Is.EqualTo(2));
        Assert.That(await ScalarAsync(database, "SELECT COUNT(*) FROM document_fetch_captures"), Is.EqualTo(1));
        Assert.That((await store.GetItemAsync(original.Id, CancellationToken.None))!.Status, Is.EqualTo("capped"));
        Assert.ThrowsAsync<InvalidOperationException>(() => replay.ReplayAsync(new(original.Id, "replay-full", MaxRows: 20), CancellationToken.None));
    }

    private static byte[] CreateArchive(int rows)
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
        {
            using var writer = new StreamWriter(zip.CreateEntry("events.CSV").Open(), Encoding.UTF8);
            for (var i = 0; i < rows; i++)
            {
                var columns = Enumerable.Repeat("", 61).ToArray();
                columns[0] = "replay-event-" + i;
                columns[1] = "20200101";
                columns[59] = "20200102";
                columns[60] = "https://example.org/article/" + i;
                writer.WriteLine(string.Join('\t', columns));
            }
        }
        return output.ToArray();
    }

    [Test]
    public async Task ImportGdeltDailyAsync_InvalidRow_ArchivesBytesAndQuarantinesWithoutSilentLoss()
    {
        await using var database = SqliteTestDatabase.Create(nameof(DocumentIngestionWorkflowTests));
        var columns = Enumerable.Repeat("", 61).ToArray();
        columns[0] = "journal-event";
        columns[1] = "20200101";
        columns[59] = "20200102";
        columns[60] = "https://example.org/article";
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, true))
        {
            using var writer = new StreamWriter(zip.CreateEntry("events.CSV").Open(), Encoding.UTF8);
            writer.WriteLine(string.Join('\t', columns));
            writer.WriteLine("invalid raw row");
        }
        var bytes = buffer.ToArray();
        using var http = new HttpClient(new ResponseHandler(bytes));
        var adapter = new HistoricalDocumentAdapters(http, database.ConnectionString,
            NullLogger<HistoricalDocumentAdapters>.Instance);
        await adapter.InitializeAsync(CancellationToken.None);

        var result = await adapter.ImportGdeltDailyAsync(new(new(2020, 1, 2), new(2020, 1, 2)), CancellationToken.None);

        Assert.That(result.Imported, Is.EqualTo(1));
        Assert.That(result.Skipped, Is.EqualTo(1));
        Assert.That(await ScalarAsync(database, "SELECT COUNT(*) FROM document_ingestion_runs"), Is.EqualTo(1));
        Assert.That(await ScalarAsync(database, "SELECT COUNT(*) FROM document_ingestion_outcomes WHERE status='quarantined'"), Is.EqualTo(1));
        Assert.That(await ScalarAsync(database, "SELECT COUNT(*) FROM document_ingestion_outputs"), Is.EqualTo(1));
        await using var db = await database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT body FROM document_raw_blobs";
        Assert.That((byte[])(await command.ExecuteScalarAsync())!, Is.EqualTo(bytes));
    }

    [Test]
    public async Task ImportGdeltDailyAsync_InvalidArchive_RetainsRawCaptureAndFailedOutcome()
    {
        await using var database = SqliteTestDatabase.Create(nameof(DocumentIngestionWorkflowTests));
        using var http = new HttpClient(new ResponseHandler(Encoding.UTF8.GetBytes("not a ZIP")));
        var adapter = new HistoricalDocumentAdapters(http, database.ConnectionString,
            NullLogger<HistoricalDocumentAdapters>.Instance);
        await adapter.InitializeAsync(CancellationToken.None);

        var result = await adapter.ImportGdeltDailyAsync(new(new(2020, 1, 2), new(2020, 1, 2)), CancellationToken.None);

        Assert.That(result.Errors, Has.Length.EqualTo(1));
        Assert.That(await ScalarAsync(database, "SELECT COUNT(*) FROM document_fetch_captures"), Is.EqualTo(1));
        Assert.That(await ScalarAsync(database, "SELECT COUNT(*) FROM document_ingestion_outcomes WHERE status='quarantined'"), Is.EqualTo(1));
        Assert.That(await ScalarAsync(database, "SELECT COUNT(*) FROM historical_documents"), Is.Zero);
    }

    private static async Task<long> ScalarAsync(SqliteTestDatabase database, string sql)
    {
        await using var db = await database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    private sealed class ResponseHandler(byte[] bytes) : HttpMessageHandler
    {
        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
        }
    }
}
