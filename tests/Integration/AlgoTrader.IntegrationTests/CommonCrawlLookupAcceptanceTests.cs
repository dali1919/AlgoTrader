using System.Net;
using System.Text.Json;
using AlgoTrader.HostV6;
using AlgoTrader.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace AlgoTrader.IntegrationTests;

public sealed class CommonCrawlLookupAcceptanceTests
{
    [TestCase(504, "failed")]
    [TestCase(404, "empty")]
    public async Task FindAsync_RemoteOutcome_ExposesDiagnosticsInsteadOfAnUnqualifiedEmptyList(int status, string expected)
    {
        await using var database = SqliteTestDatabase.Create(nameof(CommonCrawlLookupAcceptanceTests));
        using var http = new HttpClient(new ResponseHandler(status));
        var adapter = new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance);
        await adapter.InitializeAsync(CancellationToken.None);

        var result = JsonSerializer.SerializeToElement(await adapter.FindCommonCrawlCapturesAsync(new("https://example.org/policy", 1), CancellationToken.None));

        Assert.That(result.ValueKind, Is.EqualTo(JsonValueKind.Object));
        Assert.That(result.GetProperty("Indexes")[0].GetProperty("Status").GetString(), Is.EqualTo(expected));
        Assert.That(result.GetProperty("RunId").GetString(), Is.Not.Empty);
    }

    [Test]
    public async Task FindAsync_MoreThanOneHundredRows_ProcessesEntireRetainedPage()
    {
        await using var database = SqliteTestDatabase.Create(nameof(CommonCrawlLookupAcceptanceTests));
        var rows = string.Join('\n', Enumerable.Range(1, 150).Select(index => JsonSerializer.Serialize(new
        {
            url = $"https://example.org/policy/{index}", timestamp = "20200102000000", status = "200",
            offset = "100", length = "500", digest = "digest", filename = "crawl-data/CC-MAIN-2020/policy.warc.gz"
        })));
        using var http = new HttpClient(new CommonCrawlIndexResponseHandler(rows, false));
        var adapter = new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance);
        await adapter.InitializeAsync(CancellationToken.None);

        await adapter.FindCommonCrawlCapturesAsync(new("https://example.org/policy", 1), CancellationToken.None);

        var captures = await new SqliteDocumentCollectionStore(database.ConnectionString).ReadCrawlCapturesAsync(200, CancellationToken.None);
        Assert.That(captures, Has.Length.EqualTo(150));
    }

    [Test]
    public async Task FindAsync_HistoricalCollectionWithMultiplePages_ExposesAndConsumesExplicitContinuation()
    {
        await using var database = SqliteTestDatabase.Create(nameof(CommonCrawlLookupAcceptanceTests));
        var handler = new ArchiveLookupResponseHandler(request =>
        {
            if (request.RequestUri!.AbsolutePath == "/collinfo.json")
            {
                return Reply(200, "[{\"id\":\"CC-MAIN-2026-39\",\"cdx-api\":\"https://index.commoncrawl.org/CC-MAIN-2026-39-index\"},{\"id\":\"CC-MAIN-2010-01\",\"cdx-api\":\"https://index.commoncrawl.org/CC-MAIN-2010-01-index\"}]");
            }
            Assert.That(request.RequestUri.AbsolutePath, Does.Contain("2010-01"));
            Assert.That(request.RequestUri.Query, Does.Contain("pageSize=1"));
            return request.RequestUri.Query.Contains("showNumPages=true", StringComparison.Ordinal)
                ? Reply(200, "{\"pages\":2}") : Reply(200, Row(request.RequestUri.Query.Contains("page=1", StringComparison.Ordinal) ? "second" : "first"));
        });
        using var http = new HttpClient(handler);
        var adapter = new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance);
        await adapter.InitializeAsync(CancellationToken.None);

        var first = await adapter.FindCommonCrawlCapturesAsync(new("https://example.org/policy", FromYear: 2010, ToYear: 2010), CancellationToken.None);
        var next = await adapter.FindCommonCrawlCapturesAsync(new("https://example.org/policy", CrawlIds: first.SelectedIndexes, Page: first.Indexes.Single().NextPage!.Value), CancellationToken.None);

        Assert.That(first.Captures, Has.Length.EqualTo(1));
        Assert.That(first.HasMore, Is.True);
        Assert.That(first.RetrievalStatus, Is.EqualTo("partial"));
        Assert.That(first.UsabilityStatus, Is.EqualTo("partial"));
        Assert.That(first.Indexes.Single().TotalPages, Is.EqualTo(2));
        Assert.That(next.Captures.Single().Url, Does.EndWith("second"));
        Assert.That(next.HasMore, Is.False);
        Assert.That(next.Indexes.Single().Status, Is.EqualTo("complete"));
        Assert.That(handler.Requests, Has.Count.EqualTo(6));
    }

    [Test]
    public async Task FindAsync_LegacyMultiYearCollection_SelectsAnOverlappingYearWithoutMisclassifyingTheIndex()
    {
        await using var database = SqliteTestDatabase.Create(nameof(CommonCrawlLookupAcceptanceTests));
        using var http = new HttpClient(new ArchiveLookupResponseHandler(request => request.RequestUri!.AbsolutePath == "/collinfo.json"
            ? Reply(200, "[{\"id\":\"CC-MAIN-2009-2010\",\"cdx-api\":\"https://index.commoncrawl.org/CC-MAIN-2009-2010-index\"}]")
            : Reply(404, "no captures")));
        var adapter = new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance);
        await adapter.InitializeAsync(CancellationToken.None);

        var result = await adapter.FindCommonCrawlCapturesAsync(new("https://example.org/policy", FromYear: 2010, ToYear: 2010), CancellationToken.None);

        Assert.That(result.SelectedIndexes, Is.EqualTo(new[] { "CC-MAIN-2009-2010" }));
        Assert.That(result.Errors, Is.Empty);
        Assert.That(result.Indexes.Single().Status, Is.EqualTo("empty"));
    }

    [TestCase("truncated-404")]
    [TestCase("oversized-404")]
    [TestCase("invalid-pages")]
    [TestCase("past-last-page")]
    [TestCase("data-504")]
    [TestCase("invalid-collections")]
    public async Task FindAsync_UnusableRemoteEvidence_NeverReportsConfirmedAbsence(string failure)
    {
        await using var database = SqliteTestDatabase.Create(nameof(CommonCrawlLookupAcceptanceTests));
        var handler = new ArchiveLookupResponseHandler(request =>
        {
            if (request.RequestUri!.AbsolutePath == "/collinfo.json")
            {
                return Reply(200, failure == "invalid-collections" ? "not-json" : Collections);
            }
            if (failure is "truncated-404" or "oversized-404")
            {
                var response = Reply(404, "short");
                response.Content.Headers.ContentLength = failure == "oversized-404" ? 20_000_001 : 50;
                return response;
            }
            if (request.RequestUri.Query.Contains("showNumPages=true", StringComparison.Ordinal))
            {
                return Reply(200, failure == "invalid-pages" ? "{\"pages\":-1}" : "{\"pages\":1}");
            }
            return Reply(504, "gateway timeout");
        });
        using var http = new HttpClient(handler);
        var adapter = new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance);
        await adapter.InitializeAsync(CancellationToken.None);

        var result = await adapter.FindCommonCrawlCapturesAsync(new("https://example.org/policy", Page: failure == "past-last-page" ? 1 : 0), CancellationToken.None);

        Assert.That(result.RetrievalStatus, Is.EqualTo("failed"));
        Assert.That(result.Captures, Is.Empty);
        Assert.That(result.Indexes.All(index => index.Status == "failed"), Is.True);
        Assert.That((await new AlgoTrader.Infrastructure.SqliteDocumentIngestionStore(database.ConnectionString).GetRunAsync(result.RunId, CancellationToken.None))!.Pending, Is.Zero);
    }

    [Test]
    public async Task FindAsync_TransientMetadataFailure_RetriesWithinBudgetAndPreservesEveryAttempt()
    {
        await using var database = SqliteTestDatabase.Create(nameof(CommonCrawlLookupAcceptanceTests));
        var attempts = 0;
        var handler = new ArchiveLookupResponseHandler(request => request.RequestUri!.AbsolutePath == "/collinfo.json"
            ? Reply(200, Collections)
            : request.RequestUri.Query.Contains("showNumPages=true", StringComparison.Ordinal)
                ? ++attempts == 1 ? Reply(429, "rate limited") : Reply(200, "1")
                : Reply(200, Row("recovered")));
        using var http = new HttpClient(handler);
        var adapter = new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance);
        await adapter.InitializeAsync(CancellationToken.None);

        var result = await adapter.FindCommonCrawlCapturesAsync(new("https://example.org/policy"), CancellationToken.None);

        Assert.That(result.RetrievalStatus, Is.EqualTo("complete"));
        Assert.That(result.Errors, Is.Empty);
        Assert.That(result.Captures, Has.Length.EqualTo(1));
        Assert.That(attempts, Is.EqualTo(2));
        var run = await new AlgoTrader.Infrastructure.SqliteDocumentIngestionStore(database.ConnectionString).GetRunAsync(result.RunId, CancellationToken.None);
        Assert.That(run!.Quarantined, Is.EqualTo(1));
        Assert.That(run.Pending, Is.Zero);
    }

    [Test]
    public async Task FindAsync_IndexSelectionOffsetAndUnknownScope_RemainsExplicitAndBounded()
    {
        await using var database = SqliteTestDatabase.Create(nameof(CommonCrawlLookupAcceptanceTests));
        var collections = "[" + string.Join(',', new[] { "CC-MAIN-2020-01", "CC-MAIN-2020-02" }.Select(id => JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["id"] = id, ["cdx-api"] = "https://index.commoncrawl.org/" + id + "-index"
        }))) + "]";
        using var http = new HttpClient(new ArchiveLookupResponseHandler(request => request.RequestUri!.AbsolutePath == "/collinfo.json"
            ? Reply(200, collections) : Reply(404, "no captures")));
        var adapter = new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance);
        await adapter.InitializeAsync(CancellationToken.None);

        var first = await adapter.FindCommonCrawlCapturesAsync(new("https://example.org/policy", MaxIndexes: 1), CancellationToken.None);
        var next = await adapter.FindCommonCrawlCapturesAsync(new("https://example.org/policy", CrawlIds: first.SelectedIndexes, IndexOffset: first.NextIndexOffset!.Value), CancellationToken.None);
        var unknown = await adapter.FindCommonCrawlCapturesAsync(new("https://example.org/policy", CrawlIds: ["CC-MAIN-2006-01"]), CancellationToken.None);
        var invalidOffset = await adapter.FindCommonCrawlCapturesAsync(new("https://example.org/policy", IndexOffset: 3), CancellationToken.None);

        Assert.That(first.Indexes.Single().Crawl, Is.EqualTo("CC-MAIN-2020-02"));
        Assert.That(first.HasMore, Is.True);
        Assert.That(next.Indexes.Single().Crawl, Is.EqualTo("CC-MAIN-2020-01"));
        Assert.That(next.HasMore, Is.False);
        Assert.That(unknown.RetrievalStatus, Is.EqualTo("failed"));
        Assert.That(unknown.Errors.Single(), Does.StartWith("UnknownOrExcludedIndex:"));
        Assert.That(invalidOffset.Errors, Does.Contain("IndexOffsetExceedsSelection"));
    }

    [TestCase("null")]
    [TestCase("[]")]
    [TestCase("42")]
    public async Task FindAsync_NonObjectIndexRow_QuarantinesTheRowAndFinishesTheRun(string row)
    {
        await using var database = SqliteTestDatabase.Create(nameof(CommonCrawlLookupAcceptanceTests));
        using var http = new HttpClient(new CommonCrawlIndexResponseHandler(row, false));
        var adapter = new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance);
        await adapter.InitializeAsync(CancellationToken.None);

        var result = await adapter.FindCommonCrawlCapturesAsync(new("https://example.org/policy", 1), CancellationToken.None);

        Assert.That(result.Indexes.Single().Status, Is.EqualTo("partial"));
        Assert.That(result.Indexes.Single().Reason, Is.EqualTo("QuarantinedIndexRows:1"));
        Assert.That(result.UsabilityStatus, Is.EqualTo("partial"));
        Assert.That((await new AlgoTrader.Infrastructure.SqliteDocumentIngestionStore(database.ConnectionString).GetRunAsync(result.RunId, CancellationToken.None))!.Pending, Is.Zero);
    }

    [Test]
    public async Task FindAsync_CapturePersistenceFailure_QuarantinesTheAttemptWithoutLeavingPendingRows()
    {
        await using var database = SqliteTestDatabase.Create(nameof(CommonCrawlLookupAcceptanceTests));
        using var http = new HttpClient(new ArchiveLookupResponseHandler(request => request.RequestUri!.AbsolutePath == "/collinfo.json"
            ? Reply(200, Collections) : request.RequestUri.Query.Contains("showNumPages=true", StringComparison.Ordinal)
                ? Reply(200, "{\"pages\":1}") : Reply(200, Row("failure"))));
        var adapter = new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance);
        await adapter.InitializeAsync(CancellationToken.None);
        await using var db = await database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "CREATE TRIGGER fail_capture BEFORE INSERT ON commoncrawl_captures BEGIN SELECT RAISE(ABORT,'Injected persistence failure'); END";
        await command.ExecuteNonQueryAsync();

        var result = await adapter.FindCommonCrawlCapturesAsync(new("https://example.org/policy", 1), CancellationToken.None);

        Assert.That(result.RetrievalStatus, Is.EqualTo("failed"));
        Assert.That(result.Indexes.Single().NextPage, Is.Zero);
        var run = await new AlgoTrader.Infrastructure.SqliteDocumentIngestionStore(database.ConnectionString).GetRunAsync(result.RunId, CancellationToken.None);
        Assert.That(run!.Pending, Is.Zero);
        Assert.That(run.Quarantined, Is.EqualTo(2), "Both the row and page retain their failure outcome");
    }

    private const string Collections = "[{\"id\":\"CC-MAIN-2020\",\"cdx-api\":\"https://index.commoncrawl.org/CC-MAIN-2020-index\"}]";

    private static HttpResponseMessage Reply(int status, string body) => new((HttpStatusCode)status) { Content = new StringContent(body) };

    private static string Row(string suffix) => JsonSerializer.Serialize(new
    {
        url = "https://example.org/policy/" + suffix, timestamp = "20200102000000", status = "200",
        offset = "100", length = "500", digest = "digest", filename = "crawl-data/CC-MAIN-2020/policy.warc.gz"
    });

    private sealed class ResponseHandler(int status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var collections = request.RequestUri!.AbsolutePath == "/collinfo.json";
            var body = collections
                ? "[{\"id\":\"CC-MAIN-2020\",\"cdx-api\":\"https://index.commoncrawl.org/CC-MAIN-2020-index\"}]"
                : "No captures";
            return Task.FromResult(new HttpResponseMessage(collections ? HttpStatusCode.OK : (HttpStatusCode)status)
            {
                Content = new StringContent(body)
            });
        }
    }
}
