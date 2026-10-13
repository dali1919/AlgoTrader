using System.Net;
using System.Security.Cryptography;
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
    public async Task SynchronizeAsync_ImportsAndRepairsCachedDocuments_PreservesStatusRevisions()
    {
        const string feedUrl = "https://www.federalreserve.gov/feeds/press_monetary.xml";
        const string announcementUrl = "https://www.federalreserve.gov/monetarypolicy/announcement.htm";
        const string minutesUrl = "https://www.federalreserve.gov/monetarypolicy/fomcminutes20261011.htm";
        const string speechUrl = "https://www.federalreserve.gov/newsevents/speech/waller20261008a.htm";
        const string rss = """
            <?xml version="1.0" encoding="utf-8"?>
            <rss><channel><item>
              <title>Minutes of the Federal Open Market Committee</title>
              <link>https://www.federalreserve.gov/monetarypolicy/announcement.htm</link>
              <description>Minutes release.</description>
              <pubDate>Sun, 11 Oct 2026 10:00:00 GMT</pubDate>
            </item><item>
              <title>The Signaling Value of the Summary of Economic Projections</title>
              <link>https://www.federalreserve.gov/newsevents/speech/waller20261008a.htm</link>
              <description>Governor Christopher J. Waller remarks.</description>
              <pubDate>Thu, 08 Oct 2026 10:00:00 GMT</pubDate>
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
              <p>Skip to main content</p>
              <p>MINUTES_TEXT</p>
              <p>Participants reviewed labor market conditions and policy options.</p>
            </div></body></html>
            """;
        var fullMinutesWithBom = fullMinutes.Replace(
            "MINUTES_TEXT",
            "\uFEFFEconomic activity and inflation were discussed in detail.",
            StringComparison.Ordinal);
        const string speech = """
            <html><body><div id="article">
              <h1>The Signaling Value of the Summary of Economic Projections</h1>
              <p>Governor Christopher J. Waller discussed monetary policy.</p>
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

                var body = url switch
                {
                    announcementUrl => announcement,
                    minutesUrl => fullMinutesWithBom,
                    speechUrl => speech,
                    _ => throw new InvalidOperationException($"Unexpected URL: {url}")
                };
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
            Assert.That(first.NewDocuments, Is.EqualTo(3));
            Assert.That(first.LinkedDocuments, Is.EqualTo(1));
            Assert.That(first.Errors, Is.Empty);
            await using (var journalDb = new SqliteConnection(connection))
            {
                await journalDb.OpenAsync();
                await using var journal = journalDb.CreateCommand();
                journal.CommandText = "SELECT COUNT(*) FROM document_ingestion_runs WHERE provider='fed'";
                Assert.That(Convert.ToInt64(await journal.ExecuteScalarAsync()), Is.EqualTo(1));
                journal.CommandText = "SELECT COUNT(*) FROM document_ingestion_outputs";
                Assert.That(Convert.ToInt64(await journal.ExecuteScalarAsync()), Is.EqualTo(2));
                journal.CommandText = "SELECT COUNT(*) FROM document_ingestion_outcomes o JOIN document_attempt_results r ON r.attempt_id=o.item_id WHERE o.status='quarantined' AND r.version_id IS NOT NULL";
                Assert.That(Convert.ToInt64(await journal.ExecuteScalarAsync()), Is.EqualTo(1), "The landing-page version remains retained, not published as accepted output");
            }

            await using (var db = new SqliteConnection(connection))
            {
                await db.OpenAsync();
                await using var command = db.CreateCommand();
                command.CommandText = """
                    SELECT COUNT(*)
                    FROM historical_documents
                    WHERE provider = 'fed-rss'
                      AND source_url IN ($announcement, $minutes, $speech);
                    """;
                command.Parameters.AddWithValue("$announcement", announcementUrl);
                command.Parameters.AddWithValue("$minutes", minutesUrl);
                command.Parameters.AddWithValue("$speech", speechUrl);
                Assert.That(Convert.ToInt32(await command.ExecuteScalarAsync()), Is.EqualTo(3));

                await using var versions = db.CreateCommand();
                versions.CommandText = "SELECT COUNT(*) FROM document_extraction_versions;";
                Assert.That(Convert.ToInt32(await versions.ExecuteScalarAsync()), Is.EqualTo(3));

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
                await reader.DisposeAsync();

                await using var speechQuality = db.CreateCommand();
                speechQuality.CommandText = """
                    SELECT extraction_status, document_type, text, content_hash
                    FROM historical_documents
                    WHERE source_url = $url;
                    """;
                speechQuality.Parameters.AddWithValue("$url", speechUrl);
                await using var speechReader = await speechQuality.ExecuteReaderAsync();
                Assert.That(await speechReader.ReadAsync(), Is.True);
                Assert.That(speechReader.GetString(0), Is.EqualTo("complete"));
                Assert.That(speechReader.GetString(1), Is.EqualTo("speech"));
                Assert.That(speechReader.GetString(2), Does.Not.Contain("Skip to main content"));
                Assert.That(speechReader.GetString(2).IndexOf((char)0xFEFF), Is.EqualTo(-1));
                Assert.That(speechReader.GetString(3), Is.EqualTo(
                    Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(speechReader.GetString(2))))));
                await speechReader.DisposeAsync();

                await using var minutesQuality = db.CreateCommand();
                minutesQuality.CommandText = """
                    SELECT text, content_hash
                    FROM historical_documents
                    WHERE source_url = $url;
                    """;
                minutesQuality.Parameters.AddWithValue("$url", minutesUrl);
                await using var minutesReader = await minutesQuality.ExecuteReaderAsync();
                Assert.That(await minutesReader.ReadAsync(), Is.True);
                Assert.That(minutesReader.GetString(0), Does.Not.Contain("Skip to main content"));
                Assert.That(minutesReader.GetString(0).IndexOf((char)0xFEFF), Is.EqualTo(-1));
                Assert.That(minutesReader.GetString(1), Is.EqualTo(
                    Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(minutesReader.GetString(0))))));
            }

            // Simulate the defects in the previous export. The next 304 must repair
            // persisted text and metadata without downloading the page body again.
            const string legacyTextPrefix = "Skip to main content\n";
            var legacySpeechText = legacyTextPrefix
                + "\uFEFFThe Signaling Value of the Summary of Economic Projections\n"
                + "Governor Christopher J. Waller discussed monetary policy.";
            var legacySpeechHash = Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(legacySpeechText)));
            await using (var db = new SqliteConnection(connection))
            {
                await db.OpenAsync();
                await using var corrupt = db.CreateCommand();
                corrupt.CommandText = """
                    UPDATE historical_documents
                    SET text = $text, content_hash = $hash, document_type = 'projections'
                    WHERE source_url = $url;
                    """;
                corrupt.Parameters.AddWithValue("$text", legacySpeechText);
                corrupt.Parameters.AddWithValue("$hash", legacySpeechHash);
                corrupt.Parameters.AddWithValue("$url", speechUrl);
                Assert.That(await corrupt.ExecuteNonQueryAsync(), Is.EqualTo(1));

                await using var landingPageOnlyAsset = db.CreateCommand();
                landingPageOnlyAsset.CommandText = """
                    UPDATE historical_documents
                    SET extraction_status = 'landing_page_only'
                    WHERE source_url = $url;
                    """;
                landingPageOnlyAsset.Parameters.AddWithValue("$url", minutesUrl);
                Assert.That(
                    await landingPageOnlyAsset.ExecuteNonQueryAsync(),
                    Is.EqualTo(1));
            }

            var second = await synchronizer.SynchronizeAsync(CancellationToken.None);
            Assert.That(second.NewDocuments, Is.Zero);
            Assert.That(second.RefreshedDocuments, Is.EqualTo(1));
            Assert.That(second.UnchangedDocuments, Is.EqualTo(2));
            Assert.That(second.Errors, Is.Empty);
            Assert.That(pageFetchCounts[announcementUrl], Is.EqualTo(2));
            Assert.That(pageFetchCounts[minutesUrl], Is.EqualTo(2));
            Assert.That(pageFetchCounts[speechUrl], Is.EqualTo(2));

            await using (var db = new SqliteConnection(connection))
            {
                await db.OpenAsync();
                await using var versions = db.CreateCommand();
                versions.CommandText = "SELECT COUNT(*) FROM document_extraction_versions;";
                Assert.That(Convert.ToInt32(await versions.ExecuteScalarAsync()), Is.EqualTo(4));
                versions.CommandText = """
                    SELECT extraction_status,availability_basis,input_version_id
                    FROM document_extraction_versions WHERE source_url=$url ORDER BY id;
                    """;
                versions.Parameters.AddWithValue("$url", minutesUrl);
                await using (var states = await versions.ExecuteReaderAsync())
                {
                    Assert.That(await states.ReadAsync(), Is.True);
                    Assert.That(states.GetString(0), Is.EqualTo("complete"));
                    Assert.That(states.GetString(1), Is.EqualTo("live-capture"));
                    Assert.That(await states.ReadAsync(), Is.True);
                    Assert.That(states.GetString(0), Is.EqualTo("landing_page_only"));
                    Assert.That(states.GetString(1), Is.EqualTo("cached-reprocessing"));
                    Assert.That(states.IsDBNull(2), Is.False);
                    Assert.That(await states.ReadAsync(), Is.False);
                }

                await using var assetStatus = db.CreateCommand();
                assetStatus.CommandText = """
                    SELECT extraction_status
                    FROM historical_document_assets
                    WHERE asset_url = $url;
                    """;
                assetStatus.Parameters.AddWithValue("$url", minutesUrl);
                Assert.That(await assetStatus.ExecuteScalarAsync(), Is.EqualTo("partial"));

                await using var repaired = db.CreateCommand();
                repaired.CommandText = """
                    SELECT document_type, text, content_hash
                    FROM historical_documents
                    WHERE source_url = $url;
                    """;
                repaired.Parameters.AddWithValue("$url", speechUrl);
                await using var reader = await repaired.ExecuteReaderAsync();
                Assert.That(await reader.ReadAsync(), Is.True);
                Assert.That(reader.GetString(0), Is.EqualTo("speech"));
                Assert.That(reader.GetString(1), Does.Not.Contain("Skip to main content"));
                Assert.That(reader.GetString(2), Is.EqualTo(
                    Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(reader.GetString(1))))));
            }

            var third = await synchronizer.SynchronizeAsync(CancellationToken.None);
            Assert.That(third.NewDocuments, Is.Zero);
            Assert.That(third.RefreshedDocuments, Is.Zero);
            Assert.That(third.UnchangedDocuments, Is.EqualTo(3));
            Assert.That(third.Errors, Is.Empty);
            Assert.That(pageFetchCounts[announcementUrl], Is.EqualTo(3));
            Assert.That(pageFetchCounts[minutesUrl], Is.EqualTo(3));
            Assert.That(pageFetchCounts[speechUrl], Is.EqualTo(3));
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

