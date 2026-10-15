using System.Net;
using AlgoTrader.Application;
using AlgoTrader.HostV6;
using AlgoTrader.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace AlgoTrader.IntegrationTests;

public sealed class FedDocumentResearchWorkflowTests
{
    private const string FeedUrl = "https://www.federalreserve.gov/feeds/press_monetary.xml";
    private const string DocumentUrl = "https://www.federalreserve.gov/newsevents/speech/policy20250101a.htm";
    private static readonly DateTimeOffset PublishedAt = new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task SynchronizeAsync_RefreshReplayAndRestartPreservePointInTimeEvidence()
    {
        await using var database = SqliteTestDatabase.Create(nameof(FedDocumentResearchWorkflowTests));
        using var http = new HttpClient(new FeedHandler());
        await new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance).InitializeAsync(CancellationToken.None);
        var archive = new ResearchArchive(database.ConnectionString);
        await archive.InitializeAsync(CancellationToken.None);
        var text = "Speech on monetary policy. Original inflation outlook and economic conditions.";
        var fetcher = new Mock<IWebDocumentFetcher>(MockBehavior.Strict);
        fetcher.Setup(instance => instance.FetchDocumentAsync(DocumentUrl,
                It.IsAny<string?>(), It.IsAny<DateTimeOffset?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new WebDocumentFetchResult(true, false, text, [], null, null,
                "text/html", false, null));
        var synchronizer = new FedRssDocumentSynchronizer(http, fetcher.Object, new SqliteDocumentCollectionStore(database.ConnectionString), new DataHubOptions { FedRssFeeds = [FeedUrl] }, NullLogger<FedRssDocumentSynchronizer>.Instance);

        var first = await synchronizer.SynchronizeAsync(CancellationToken.None);
        var initial = await archive.ReadWindowAsync(PublishedAt, DateTimeOffset.UtcNow, 10, CancellationToken.None);
        Assert.That(first.NewDocuments, Is.EqualTo(1));
        Assert.That(first.Errors, Is.Empty);
        Assert.That(initial.Documents, Has.Length.EqualTo(1));
        var firstCapture = initial.Documents[0].FirstSeenAt;
        text = "Speech on monetary policy. Corrected inflation outlook and revised economic conditions.";
        var refresh = await synchronizer.SynchronizeAsync(CancellationToken.None);
        var replay = await synchronizer.SynchronizeAsync(CancellationToken.None);
        var restartedArchive = new ResearchArchive(database.ConnectionString);
        await restartedArchive.InitializeAsync(CancellationToken.None);
        var historical = await restartedArchive.ReadWindowAsync(PublishedAt, firstCapture, 10, CancellationToken.None);
        var current = await restartedArchive.ReadWindowAsync(PublishedAt, DateTimeOffset.UtcNow, 10, CancellationToken.None);
        var beforeCollection = await restartedArchive.ReadWindowAsync(PublishedAt, firstCapture.AddTicks(-1), 10, CancellationToken.None);

        Assert.That(refresh.RefreshedDocuments, Is.EqualTo(1));
        Assert.That(refresh.Errors, Is.Empty);
        Assert.That(replay.UnchangedDocuments, Is.EqualTo(1));
        Assert.That(beforeCollection.Documents, Is.Empty);
        Assert.That(historical.Documents, Has.Length.EqualTo(1));
        Assert.That(historical.Documents[0].Id, Is.EqualTo(initial.Documents[0].Id));
        Assert.That(historical.Documents[0].Text, Does.Contain("Original inflation"));
        Assert.That(current.Documents, Has.Length.EqualTo(2));
        Assert.That(current.Documents[1].Text, Does.Contain("Corrected inflation"));
    }

    private sealed class FeedHandler : HttpMessageHandler
    {
        private const string FeedXml = """
            <rss><channel><item>
              <title>Speech on monetary policy</title>
              <link>https://www.federalreserve.gov/newsevents/speech/policy20250101a.htm</link>
              <description>Inflation outlook.</description>
              <pubDate>Wed, 01 Jan 2025 00:00:00 GMT</pubDate>
            </item></channel></rss>
            """;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(FeedXml)
            });
        }
    }
}
