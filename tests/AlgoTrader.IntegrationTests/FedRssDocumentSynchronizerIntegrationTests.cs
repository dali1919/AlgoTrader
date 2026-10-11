using System.Net;
using System.Text;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace AlgoTrader.IntegrationTests;

public sealed class FedRssDocumentSynchronizerIntegrationTests
{
    [Test]
    public async Task SynchronizeAsync_ImportsLinkedMinutesAndDoesNotDuplicateVersions()
    {
        const string feedUrl = "https://www.federalreserve.gov/feeds/press_monetary.xml";
        const string announcementUrl = "https://www.federalreserve.gov/monetarypolicy/announcement.htm";
        const string minutesUrl = "https://www.federalreserve.gov/monetarypolicy/fomcminutes20261011.htm";
        const string rss = """
            <?xml version="1.0" encoding="utf-8"?>
            <rss><channel><item>
              <title>Minutes of the Federal Open Market Committee</title>
              <link>https://www.federalreserve.gov/monetarypolicy/announcement.htm</link>
              <description>Minutes release.</description>
              <pubDate>Sun, 11 Oct 2026 10:00:00 GMT</pubDate>
            </item></channel></rss>
            """;
        const string announcement = """
            <html><body><div id="article">
              <h1>Minutes release</h1>
              <p>The Federal Reserve released the meeting minutes.</p>
              <a href="/monetarypolicy/fomcminutes20261011.htm">HTML</a>
            </div></body></html>
            """;
        const string fullMinutes = """
            <html><body><div id="article">
              <h1>Minutes of the Federal Open Market Committee</h1>
              <p>Economic activity and inflation were discussed in detail.</p>
              <p>Participants reviewed labor market conditions and policy options.</p>
            </div></body></html>
            """;

        var databasePath = Path.Combine(Path.GetTempPath(), $"fed-sync-{Guid.NewGuid():N}.db");
        var connection = $"Data Source={databasePath};Foreign Keys=True";
        var pageFetchCounts = new Dictionary<string, int>(StringComparer.Ordinal);

        try
        {
            using var feedClient = new HttpClient(new StubHandler(_ =>
                new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(rss, Encoding.UTF8, "application/rss+xml")
                }));
            using var pageClient = new HttpClient(new StubHandler(request =>
            {
                var url = request.RequestUri!.AbsoluteUri;
                pageFetchCounts[url] = pageFetchCounts.GetValueOrDefault(url) + 1;
                if (request.Headers.IfNoneMatch.Count > 0)
                {
                    return new HttpResponseMessage(HttpStatusCode.NotModified)
                    {
                        Content = new StringContent(string.Empty)
                    };
                }

                var body = url == announcementUrl ? announcement : fullMinutes;
                var response = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(body, Encoding.UTF8, "text/html")
                };
                response.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue("\"v1\"");
                return response;
            }));

            var adapters = new HistoricalDocumentAdapters(
                feedClient,
                connection,
                NullLogger<HistoricalDocumentAdapters>.Instance);
            await adapters.InitializeAsync(CancellationToken.None);
            await HistoricalDocumentIntegritySchema.InitializeAsync(
                connection,
                CancellationToken.None);

            var options = new DataHubOptions
            {
                FedRssFeeds = [feedUrl],
                MaxFedRssItemsPerFeed = 10
            };
            var synchronizer = new FedRssDocumentSynchronizer(
                feedClient,
                new SafePageFetcher(pageClient),
                connection,
                options,
                NullLogger<FedRssDocumentSynchronizer>.Instance);

            var first = await synchronizer.SynchronizeAsync(CancellationToken.None);
            Assert.That(first.NewDocuments, Is.EqualTo(2));
            Assert.That(first.LinkedDocuments, Is.EqualTo(1));
            Assert.That(first.Errors, Is.Empty);

            await using (var db = new SqliteConnection(connection))
            {
                await db.OpenAsync();
                await using var command = db.CreateCommand();
                command.CommandText = """
                    SELECT COUNT(*)
                    FROM historical_documents
                    WHERE provider = 'fed-rss'
                      AND source_url IN ($announcement, $minutes);
                    """;
                command.Parameters.AddWithValue("$announcement", announcementUrl);
                command.Parameters.AddWithValue("$minutes", minutesUrl);
                Assert.That(Convert.ToInt32(await command.ExecuteScalarAsync()), Is.EqualTo(2));

                await using var versions = db.CreateCommand();
                versions.CommandText = "SELECT COUNT(*) FROM historical_document_versions;";
                Assert.That(Convert.ToInt32(await versions.ExecuteScalarAsync()), Is.EqualTo(2));

                await using var quality = db.CreateCommand();
                quality.CommandText = """
                    SELECT extraction_status, document_type
                    FROM historical_documents
                    WHERE source_url = $url;
                    """;
                quality.Parameters.AddWithValue("$url", announcementUrl);
                await using var reader = await quality.ExecuteReaderAsync();
                Assert.That(await reader.ReadAsync(), Is.True);
                Assert.That(reader.GetString(0), Is.EqualTo("landing_page_only"));
                Assert.That(reader.GetString(1), Is.EqualTo("minutes"));
            }

            var second = await synchronizer.SynchronizeAsync(CancellationToken.None);
            Assert.That(second.NewDocuments, Is.Zero);
            Assert.That(second.RefreshedDocuments, Is.Zero);
            Assert.That(second.UnchangedDocuments, Is.EqualTo(2));
            Assert.That(second.Errors, Is.Empty);
            Assert.That(pageFetchCounts[announcementUrl], Is.EqualTo(2));
            Assert.That(pageFetchCounts[minutesUrl], Is.EqualTo(2));

            await using (var db = new SqliteConnection(connection))
            {
                await db.OpenAsync();
                await using var versions = db.CreateCommand();
                versions.CommandText = "SELECT COUNT(*) FROM historical_document_versions;";
                Assert.That(Convert.ToInt32(await versions.ExecuteScalarAsync()), Is.EqualTo(2));
            }
        }
        finally
        {
            DeleteDatabaseFiles(databasePath);
        }
    }

    private static void DeleteDatabaseFiles(string databasePath)
    {
        foreach (var path in new[] { databasePath, databasePath + "-wal", databasePath + "-shm" })
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    private sealed class StubHandler(
        Func<HttpRequestMessage, HttpResponseMessage> responseFactory) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(responseFactory(request));
        }
    }
}
