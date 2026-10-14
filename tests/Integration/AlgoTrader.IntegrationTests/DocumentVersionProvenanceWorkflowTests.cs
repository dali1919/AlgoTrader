using System.Globalization;
using System.Net;
using System.Text;
using AlgoTrader.Application;
using AlgoTrader.HostV6;
using AlgoTrader.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace AlgoTrader.IntegrationTests;

public sealed class DocumentVersionProvenanceWorkflowTests
{
    private const string Url = "https://www.federalreserve.gov/newsevents/speech/policy20250101a.htm";
    private const string Text = "Policy statement with original inflation expectations and economic conditions.";
    private static readonly DateTimeOffset First = new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task SynchronizeAsync_PublicationCorrection_DoesNotRewriteOldVersionMetadata()
    {
        await using var database = SqliteTestDatabase.Create(nameof(DocumentVersionProvenanceWorkflowTests));
        var feed = new FeedHandler();
        using var http = new HttpClient(feed);
        var archive = await InitializeAsync(database, http);
        var fetcher = Fetcher(() => Text, () => false);
        var synchronizer = Synchronizer(database, http, fetcher.Object);
        await synchronizer.SynchronizeAsync(CancellationToken.None);
        var original = await archive.ReadWindowAsync(First, DateTimeOffset.UtcNow, 10, CancellationToken.None);
        var cutoff = original.Documents[0].FirstSeenAt;
        feed.PublishedAt = First.AddMonths(1);

        var refresh = await synchronizer.SynchronizeAsync(CancellationToken.None);
        var historical = await archive.ReadWindowAsync(First, cutoff, 10, CancellationToken.None);
        var current = await archive.ReadWindowAsync(First, DateTimeOffset.UtcNow, 10, CancellationToken.None);

        Assert.That(refresh.Errors, Is.Empty);
        Assert.That(historical.Documents[0].PublishedAt, Is.EqualTo(First));
        Assert.That(current.Documents, Has.Length.EqualTo(2));
        Assert.That(current.Documents[1].PublishedAt, Is.EqualTo(First.AddMonths(1)));
    }

    [Test]
    public async Task SynchronizeAsync_SameTextPartialThenComplete_DoesNotPromoteTheEarlierExtraction()
    {
        await using var database = SqliteTestDatabase.Create(nameof(DocumentVersionProvenanceWorkflowTests));
        using var http = new HttpClient(new FeedHandler());
        var archive = await InitializeAsync(database, http);
        var partial = true;
        var fetcher = Fetcher(() => Text, () => partial);
        var synchronizer = Synchronizer(database, http, fetcher.Object);
        await synchronizer.SynchronizeAsync(CancellationToken.None);
        var beforeCompletion = DateTimeOffset.UtcNow;
        partial = false;

        var report = await synchronizer.SynchronizeAsync(CancellationToken.None);
        var before = await archive.ReadWindowAsync(First, beforeCompletion, 10, CancellationToken.None);
        var after = await archive.ReadWindowAsync(First, DateTimeOffset.UtcNow, 10, CancellationToken.None);

        Assert.That(report.Errors, Is.Empty);
        Assert.That(before.Documents, Is.Empty);
        Assert.That(after.Documents, Has.Length.EqualTo(1));
        Assert.That(after.Documents[0].FirstSeenAt, Is.GreaterThanOrEqualTo(beforeCompletion));
    }

    [Test]
    public async Task SynchronizeAsync_ReversionAndReplay_RetainsAllSemanticVersionsAndEachFetchAttempt()
    {
        await using var database = SqliteTestDatabase.Create(nameof(DocumentVersionProvenanceWorkflowTests));
        using var http = new HttpClient(new FeedHandler());
        await InitializeAsync(database, http);
        var text = Text;
        var fetcher = Fetcher(() => text, () => false);
        var synchronizer = Synchronizer(database, http, fetcher.Object);
        await synchronizer.SynchronizeAsync(CancellationToken.None);
        text = Text + " Correction.";
        await synchronizer.SynchronizeAsync(CancellationToken.None);
        text = Text;
        await synchronizer.SynchronizeAsync(CancellationToken.None);
        var replay = await synchronizer.SynchronizeAsync(CancellationToken.None);
        await using var db = await database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM document_extraction_versions;";

        Assert.That(replay.Errors, Is.Empty);
        Assert.That(Convert.ToInt32(await command.ExecuteScalarAsync()), Is.EqualTo(3));
        command.Parameters.AddWithValue("$url", Url);
        command.CommandText = "SELECT COUNT(*) FROM document_attempt_results r JOIN document_extraction_attempts a ON a.id=r.attempt_id WHERE a.source_url=$url;";
        Assert.That(Convert.ToInt32(await command.ExecuteScalarAsync()), Is.EqualTo(4));
        command.CommandText = "SELECT COUNT(*) FROM document_raw_blobs;";
        Assert.That(Convert.ToInt32(await command.ExecuteScalarAsync()), Is.EqualTo(3));
        command.CommandText = "SELECT COUNT(*) FROM document_fetch_captures WHERE source_url=$url;";
        Assert.That(Convert.ToInt32(await command.ExecuteScalarAsync()), Is.EqualTo(4));
    }

    [Test]
    public async Task SynchronizeAsync_ResultWriteFailure_RollsBackProjectionAndVersionWhileRetainingCapture()
    {
        await using var database = SqliteTestDatabase.Create(nameof(DocumentVersionProvenanceWorkflowTests));
        using var http = new HttpClient(new FeedHandler());
        await InitializeAsync(database, http);
        await using var db = await database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = """
            CREATE TRIGGER reject_document_result BEFORE INSERT ON document_attempt_results
            WHEN NEW.version_id IS NOT NULL BEGIN SELECT RAISE(ABORT,'Injected extraction result failure'); END;
            """;
        await command.ExecuteNonQueryAsync();
        var fetcher = Fetcher(() => Text, () => false);

        var report = await Synchronizer(database, http, fetcher.Object).SynchronizeAsync(CancellationToken.None);

        Assert.That(report.Errors, Is.Not.Empty);
        command.CommandText = "SELECT COUNT(*) FROM historical_documents;";
        Assert.That(Convert.ToInt32(await command.ExecuteScalarAsync()), Is.Zero);
        command.CommandText = "SELECT COUNT(*) FROM document_extraction_versions;";
        Assert.That(Convert.ToInt32(await command.ExecuteScalarAsync()), Is.Zero);
        command.Parameters.AddWithValue("$url", Url);
        command.CommandText = "SELECT COUNT(*) FROM document_fetch_captures WHERE source_url=$url;";
        Assert.That(Convert.ToInt32(await command.ExecuteScalarAsync()), Is.EqualTo(1));
        command.CommandText = """
            SELECT COUNT(*) FROM document_extraction_attempts a WHERE a.source_url=$url
            AND NOT EXISTS (SELECT 1 FROM document_attempt_results r WHERE r.attempt_id=a.id);
            """;
        Assert.That(Convert.ToInt32(await command.ExecuteScalarAsync()), Is.EqualTo(1));
    }

    private static Mock<IWebDocumentFetcher> Fetcher(Func<string> text, Func<bool> partial)
    {
        var fetcher = new Mock<IWebDocumentFetcher>();
        fetcher.Setup(instance => instance.FetchDocumentAsync(Url, It.IsAny<string?>(), It.IsAny<DateTimeOffset?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new WebDocumentFetchResult(true, false, text(), [], null, null, "text/html", partial(), null,
                Encoding.UTF8.GetBytes(text()), Url, 200, true));
        return fetcher;
    }

    private static FedRssDocumentSynchronizer Synchronizer(SqliteTestDatabase database, HttpClient http, IWebDocumentFetcher fetcher) =>
        new(http, fetcher, new SqliteDocumentCollectionStore(database.ConnectionString), new DataHubOptions { FedRssFeeds = ["https://www.federalreserve.gov/feeds/press_monetary.xml"] },
            NullLogger<FedRssDocumentSynchronizer>.Instance);

    private static async Task<ResearchArchive> InitializeAsync(SqliteTestDatabase database, HttpClient http)
    {
        await new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance).InitializeAsync(CancellationToken.None);
        var archive = new ResearchArchive(database.ConnectionString);
        await archive.InitializeAsync(CancellationToken.None);
        return archive;
    }

    private sealed class FeedHandler : HttpMessageHandler
    {
        public DateTimeOffset PublishedAt { get; set; } = First;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var xml = $"<rss><channel><item><title>Policy statement</title><link>{Url}</link><pubDate>{PublishedAt.ToString("r", CultureInfo.InvariantCulture)}</pubDate></item></channel></rss>";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(xml) });
        }
    }
}
