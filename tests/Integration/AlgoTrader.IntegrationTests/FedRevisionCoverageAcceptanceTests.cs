using System.Net;
using System.Text;
using System.Text.Json;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;
using Microsoft.Extensions.Logging.Abstractions;

namespace AlgoTrader.IntegrationTests;

public sealed class FedRevisionCoverageAcceptanceTests
{
    [TestCase("empty", "empty", "complete")]
    [TestCase("failed", "failed", "partial")]
    [TestCase("landing", "complete", "partial")]
    [TestCase("capped", "partial", "partial")]
    public async Task SynchronizeAsync_SourceOutcome_SeparatesRetrievalUsabilityAndUncertifiedCoverage(string outcome, string retrieval, string usability)
    {
        // Arrange
        await using var database = SqliteTestDatabase.Create(nameof(FedRevisionCoverageAcceptanceTests));
        const string feed = "https://www.federalreserve.gov/feeds/press_monetary.xml";
        const string article = "https://www.federalreserve.gov/monetarypolicy/fomcminutes20250129.htm";
        using var http = new HttpClient(new SourceHttpResponseHandler(request =>
        {
            if (request.RequestUri!.AbsoluteUri != feed)
            {
                return new(HttpStatusCode.OK) { Content = new StringContent("<article><h1>Minutes release</h1><p>Minutes of the Federal Open Market Committee.</p></article>", Encoding.UTF8, "text/html") };
            }
            var items = outcome == "empty" ? "" : string.Concat(Enumerable.Repeat("<item><title>Minutes</title><link>" + article + "</link><pubDate>Wed, 29 Jan 2025 00:00:00 GMT</pubDate></item>", outcome == "capped" ? 2 : 1));
            return new(outcome == "failed" ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK)
            {
                Content = new StringContent("<rss><channel>" + items + "</channel></rss>", Encoding.UTF8, "application/rss+xml")
            };
        }));
        var documents = new SqliteDocumentCollectionStore(database.ConnectionString);
        await documents.InitializeAsync(CancellationToken.None);
        var options = new DataHubOptions { FedRssFeeds = [feed], MaxFedRssItemsPerFeed = 1 };

        // Act
        var report = await new FedRssDocumentSynchronizer(http, new SafePageFetcher(http), documents, options, NullLogger<FedRssDocumentSynchronizer>.Instance).SynchronizeAsync(CancellationToken.None);
        var json = JsonSerializer.SerializeToElement(report);

        // Assert
        Assert.That(json.GetProperty("RetrievalStatus").GetString(), Is.EqualTo(retrieval));
        Assert.That(json.GetProperty("UsabilityStatus").GetString(), Is.EqualTo(usability));
        Assert.That(json.GetProperty("CoverageStatus").GetString(), Is.EqualTo(outcome == "failed" ? "failed" : "partial"));
        Assert.That(json.GetProperty("CoverageReasons").EnumerateArray().Select(reason => reason.GetString()), Does.Contain("NoIndependentFedInventory"));
        Assert.That((await documents.Ingestion.GetRunAsync(report.RunId!, CancellationToken.None))!.Pending, Is.Zero);
    }

    [TestCase(1936)]
    [TestCase(2008)]
    [TestCase(2025)]
    public async Task BackfillArchivesAsync_PriorYearAndStableUrlRevision_RetainsTextsAndExplicitDiscoveryScope(int year)
    {
        // Arrange
        await using var database = SqliteTestDatabase.Create(nameof(FedRevisionCoverageAcceptanceTests));
        const string root = "https://www.federalreserve.gov/monetarypolicy/fomc_historical_year.htm";
        var annual = $"https://www.federalreserve.gov/monetarypolicy/fomchistorical{year}.htm";
        var article = $"https://www.federalreserve.gov/monetarypolicy/fomcminutes{year}0129.htm";
        var revised = false;
        using var http = new HttpClient(new SourceHttpResponseHandler(request =>
        {
            var url = request.RequestUri!.AbsoluteUri;
            var html = url == root ? "<main><a href='" + annual + "'>Historical year</a></main>"
                : url == annual ? "<main><a href='" + article + "'>Minutes</a></main>"
                : url == article ? "<article><h1>FOMC meeting minutes</h1><p>" + new string('p', 5100) + (revised ? " REVISED_POLICY_END" : " ORIGINAL_POLICY_END") + "</p></article>"
                : "<main><h1>Archive index</h1><p>No links in this fixture.</p></main>";
            return new(HttpStatusCode.OK) { Content = new StringContent(html, Encoding.UTF8, "text/html") };
        }));
        var documents = new SqliteDocumentCollectionStore(database.ConnectionString);
        await documents.InitializeAsync(CancellationToken.None);
        var options = new DataHubOptions();
        var synchronizer = new FedRssDocumentSynchronizer(http, new SafePageFetcher(http), documents, options, NullLogger<FedRssDocumentSynchronizer>.Instance);
        var first = await synchronizer.BackfillArchivesAsync(year, CancellationToken.None);
        var beforeRevision = DateTimeOffset.UtcNow;
        var original = (await documents.Catalog.ReadAsync(new(beforeRevision, SourceUrl: article), CancellationToken.None)).Documents.Single();

        // Act
        revised = true;
        synchronizer = new FedRssDocumentSynchronizer(http, new SafePageFetcher(http), new SqliteDocumentCollectionStore(database.ConnectionString), options, NullLogger<FedRssDocumentSynchronizer>.Instance);
        var changed = await synchronizer.BackfillArchivesAsync(year, CancellationToken.None);
        var replay = await synchronizer.BackfillArchivesAsync(year, CancellationToken.None);
        var history = await documents.Catalog.ReadAsync(new(DateTimeOffset.UtcNow, SourceUrl: article, IncludeHistory: true), CancellationToken.None);

        // Assert
        Assert.That(first.Errors, Is.Empty);
        Assert.That(changed.Errors, Is.Empty);
        Assert.That(history.Total, Is.EqualTo(2));
        Assert.That(history.Documents.Select(row => row.PublishedAt.Year), Is.All.EqualTo(year));
        Assert.That((await documents.Catalog.ReadAsync(new(beforeRevision, SourceUrl: article), CancellationToken.None)).Documents.Single().VersionId, Is.EqualTo(original.VersionId));
        Assert.That(history.Documents[0].AvailableAt, Is.GreaterThan(beforeRevision));
        Assert.That(await documents.Content.ReadTextAsync(original.VersionId, CancellationToken.None), Does.EndWith("ORIGINAL_POLICY_END"));
        Assert.That(await documents.Content.ReadTextAsync(history.Documents[0].VersionId, CancellationToken.None), Does.EndWith("REVISED_POLICY_END"));
        Assert.That(replay.NewDocuments + replay.RefreshedDocuments, Is.Zero);
        Assert.That(JsonSerializer.SerializeToElement(replay).GetProperty("CoverageStatus").GetString(), Is.EqualTo("partial"), "Index discovery is not an independent exhaustive Fed inventory");
        Assert.That(JsonSerializer.SerializeToElement(replay).GetProperty("RetrievalStatus").GetString(), Is.EqualTo("complete"));
    }
}
