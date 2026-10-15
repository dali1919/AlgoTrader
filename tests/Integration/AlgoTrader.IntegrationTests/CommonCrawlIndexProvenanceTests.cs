using System.Text;
using System.Text.Json;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace AlgoTrader.IntegrationTests;

public sealed class CommonCrawlIndexProvenanceTests
{
    [TestCase("http://example.org/policy")]
    [TestCase("https://www.example.org/policy")]
    public async Task FindCommonCrawlCapturesAsync_CanonicalIndexVariant_PreservesTheActualIndexedUrl(string indexedUrl)
    {
        await using var database = SqliteTestDatabase.Create(nameof(CommonCrawlIndexProvenanceTests));
        var row = JsonSerializer.Serialize(new
        {
            url = indexedUrl, timestamp = "20200102000000", status = "200",
            offset = "100", length = "500", digest = "digest", filename = "crawl-data/CC-MAIN-2020/policy.warc.gz"
        });
        using var http = new HttpClient(new CommonCrawlIndexResponseHandler(row, false));
        var adapter = new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance);
        await adapter.InitializeAsync(CancellationToken.None);

        var captures = await adapter.FindCommonCrawlCapturesAsync(new("https://example.org/policy", 1), CancellationToken.None);

        Assert.That(captures.Captures, Has.Length.EqualTo(1));
        Assert.That(captures.Captures[0].Url, Is.EqualTo(indexedUrl), "The lookup URL must not replace the actual indexed source identity");
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task FindCommonCrawlCapturesAsync_RowsOrMissingIndex_ArchivesInputsAndExplainsRejectedRecords(bool missing)
    {
        await using var database = SqliteTestDatabase.Create(nameof(CommonCrawlIndexProvenanceTests));
        var row = JsonSerializer.Serialize(new
        {
            url = "https://example.org/policy", timestamp = "20200102000000", status = "200",
            offset = "100", length = "500", digest = "digest", filename = "crawl-data/CC-MAIN-2020/policy.warc.gz"
        });
        using var http = new HttpClient(new CommonCrawlIndexResponseHandler(row + "\nnot-json\n", missing));
        var adapter = new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance);
        await adapter.InitializeAsync(CancellationToken.None);

        var captures = await adapter.FindCommonCrawlCapturesAsync(new("https://example.org/policy", 2), CancellationToken.None);

        Assert.That(captures.Captures, Has.Length.EqualTo(missing ? 0 : 1));
        await using var db = await database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM document_fetch_captures";
        Assert.That(Convert.ToInt64(await command.ExecuteScalarAsync()), Is.EqualTo(missing ? 2 : 3));
        command.CommandText = "SELECT COUNT(*) FROM document_ingestion_outcomes WHERE status='quarantined'";
        Assert.That(Convert.ToInt64(await command.ExecuteScalarAsync()), Is.EqualTo(missing ? 1 : 2));
        command.CommandText = "SELECT COUNT(*) FROM document_ingestion_run_results";
        Assert.That(Convert.ToInt64(await command.ExecuteScalarAsync()), Is.EqualTo(1));
        Assert.ThrowsAsync<ArgumentException>(() => adapter.FindCommonCrawlCapturesAsync(new("file:///tmp/article"), CancellationToken.None));
        var ingestion = new SqliteDocumentIngestionStore(database.ConnectionString);
        var run = (await ingestion.ReadRunsAsync(1, CancellationToken.None)).Single();
        var items = await ingestion.ReadItemsAsync(run.Id, false, 20, CancellationToken.None);
        var service = new DocumentIngestionReplayService(new SqliteDocumentCollectionStore(database.ConnectionString), adapter, new CommonCrawlWarcReader(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<CommonCrawlWarcReader>.Instance));
        Assert.ThrowsAsync<InvalidOperationException>(() => service.ReplayAsync(new(items.Single(i => i.Kind == "cc-collections").Id, "collections"), CancellationToken.None));
        if (!missing)
        {
            var replayed = await service.ReplayAsync(new(items.Single(i => i.Kind == "cc-index-row" && i.Status == "quarantined").Id, "index-replay"), CancellationToken.None);
            Assert.That(replayed.Quarantined, Is.EqualTo(1));
            Assert.That(replayed.Pending, Is.Zero);
            command.CommandText = "SELECT COUNT(*) FROM commoncrawl_captures";
            Assert.That(Convert.ToInt64(await command.ExecuteScalarAsync()), Is.EqualTo(1));
        }
    }

    [Test]
    public async Task FetchAsync_PartialAndTransportFailure_RetainsEvidenceWithoutInventingCompleteBytes()
    {
        await using var database = SqliteTestDatabase.Create(nameof(CommonCrawlIndexProvenanceTests));
        using var http = new HttpClient(new CommonCrawlIndexResponseHandler("partial", false));
        var adapter = new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance);
        await adapter.InitializeAsync(CancellationToken.None);
        var store = new SqliteDocumentIngestionStore(database.ConnectionString);
        var runId = await store.BeginRunAsync("fixture", "fetch", "{}", CancellationToken.None);
        var fetcher = new DocumentArchiveFetcher(http, new SqliteDocumentProvenanceStore(database.ConnectionString), new SqliteDocumentIngestionStore(database.ConnectionString));

        var partial = await fetcher.FetchAsync(runId, "fixture", "https://index.commoncrawl.org/partial", "{}", "fixture", CancellationToken.None);
        var failed = await fetcher.FetchAsync(runId, "fixture", "https://index.commoncrawl.org/fail", "{}", "fixture", CancellationToken.None);

        Assert.That(partial.Capture.RawComplete, Is.False);
        Assert.That(partial.Capture.RawBytes, Is.EqualTo(Encoding.UTF8.GetBytes("partial")));
        Assert.That(failed.Capture.RawBytes, Is.Null);
        Assert.That(failed.Capture.Error, Is.EqualTo(nameof(HttpRequestException)));
        Assert.That((await store.GetRunAsync(runId, CancellationToken.None))!.Pending, Is.EqualTo(2));
    }

}
