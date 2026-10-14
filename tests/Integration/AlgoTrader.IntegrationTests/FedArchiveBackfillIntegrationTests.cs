using AlgoTrader.Application;
using System.Net;
using System.Text;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace AlgoTrader.IntegrationTests;

public sealed class FedArchiveBackfillIntegrationTests
{
    [Test]
    public async Task BackfillArchivesAsync_ImportsAnnualArchivesAndIsIdempotent()
    {
        var year = DateTimeOffset.UtcNow.Year;
        var pressIndex = "https://www.federalreserve.gov/newsevents/pressreleases.htm";
        var speechIndex = "https://www.federalreserve.gov/newsevents/speeches-testimony.htm";
        var fomcIndex = "https://www.federalreserve.gov/monetarypolicy/fomc_historical_year.htm";
        var pressYear = $"https://www.federalreserve.gov/newsevents/pressreleases/{year}-press.htm";
        var speechYear = $"https://www.federalreserve.gov/newsevents/{year}-speeches.htm";
        var pressDocument = $"https://www.federalreserve.gov/newsevents/pressreleases/monetary{year}0617a.htm";
        var speechDocument = $"https://www.federalreserve.gov/newsevents/speech/waller{year}0611a.htm";
        var databasePath = Path.Combine(Path.GetTempPath(), $"fed-backfill-{Guid.NewGuid():N}.db");
        var connection = $"Data Source={databasePath};Foreign Keys=True";

        var pages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [pressIndex] = $"""
                <html><body><div id="article">
                  <h1>Press Releases</h1>
                  <a href="/newsevents/pressreleases/{year}-press.htm">{year}</a>
                </div></body></html>
                """,
            [speechIndex] = $"""
                <html><body><div id="article">
                  <h1>Speeches and Testimony</h1>
                  <a href="/newsevents/{year}-speeches.htm">{year}</a>
                </div></body></html>
                """,
            [fomcIndex] = "<html><body><h1>FOMC Historical Materials</h1></body></html>",
            [pressYear] = $"""
                <html><body><div id="article">
                  <h1>{year} Press Releases</h1>
                  <p>June 17, {year}</p>
                  <p>January 28, {year}</p>
                  <a href="/newsevents/pressreleases/monetary{year}0617a.htm">Federal Reserve issues policy statement</a>
                </div></body></html>
                """,
            [speechYear] = $"""
                <html><body><div id="article">
                  <h1>{year} Speeches</h1>
                  <p>6/11/{year}</p>
                  <a href="/newsevents/speech/waller{year}0611a.htm">Speech on monetary policy</a>
                </div></body></html>
                """,
            [pressDocument] = """
                <html><body><div id="article">
                  <h1>Federal Reserve issues policy statement</h1>
                  <p>The Committee discussed monetary policy, inflation, employment, and financial conditions.</p>
                </div></body></html>
                """,
            [speechDocument] = """
                <html><body><div id="article">
                  <h1>Speech on monetary policy</h1>
                  <p>The Governor discussed inflation, employment, interest rates, and economic conditions.</p>
                </div></body></html>
                """
        };

        try
        {
            using var client = new HttpClient(new StubHandler());
            var adapters = new HistoricalDocumentAdapters(
                client,
                connection,
                NullLogger<HistoricalDocumentAdapters>.Instance);
            await adapters.InitializeAsync(CancellationToken.None);
            await HistoricalDocumentIntegritySchema.InitializeAsync(
                connection,
                CancellationToken.None);

            using var pageClient = new HttpClient(new StubHandler(request =>
            {
                var url = request.RequestUri!.AbsoluteUri;
                if (!pages.TryGetValue(url, out var body))
                {
                    throw new InvalidOperationException($"Unexpected Fed archive URL: {url}");
                }

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(body, Encoding.UTF8, "text/html")
                };
            }));
            var synchronizer = new FedRssDocumentSynchronizer(
                client,
                new SafePageFetcher(pageClient),
                connection,
                new DataHubOptions(),
                NullLogger<FedRssDocumentSynchronizer>.Instance);

            var first = await synchronizer.BackfillArchivesAsync(year, CancellationToken.None);

            Assert.That(first.ArchiveIndexesChecked, Is.EqualTo(5));
            Assert.That(first.DiscoveredItems, Is.EqualTo(2));
            Assert.That(first.NewDocuments, Is.EqualTo(2));
            Assert.That(first.Errors, Is.Empty);

            await using (var db = new SqliteConnection(connection))
            {
                await db.OpenAsync();
                await using var documents = db.CreateCommand();
                documents.CommandText = """
                    SELECT COUNT(*)
                    FROM historical_documents
                    WHERE provider = 'fed-rss';
                    """;
                Assert.That(Convert.ToInt32(await documents.ExecuteScalarAsync()), Is.EqualTo(2));

                await using var versions = db.CreateCommand();
                versions.CommandText = "SELECT COUNT(*) FROM document_extraction_versions;";
                Assert.That(Convert.ToInt32(await versions.ExecuteScalarAsync()), Is.EqualTo(2));

                await using var dates = db.CreateCommand();
                dates.CommandText = """
                    SELECT COUNT(*)
                    FROM historical_documents
                    WHERE provider = 'fed-rss'
                      AND published_at LIKE $year || '%';
                    """;
                dates.Parameters.AddWithValue("$year", year.ToString());
                Assert.That(Convert.ToInt32(await dates.ExecuteScalarAsync()), Is.EqualTo(2));

                await using var pressDate = db.CreateCommand();
                pressDate.CommandText = """
                    SELECT published_at
                    FROM historical_documents
                    WHERE provider = 'fed-rss' AND source_url = $url;
                    """;
                pressDate.Parameters.AddWithValue("$url", pressDocument);
                Assert.That(
                    await pressDate.ExecuteScalarAsync() as string,
                    Does.StartWith($"{year}-06-17"));
            }

            // Repair timestamps written by the previous importer version, which used
            // ingestion time as first_available_at instead of the source publication date.
            await using (var db = new SqliteConnection(connection))
            {
                await db.OpenAsync();
                await using var corrupt = db.CreateCommand();
                corrupt.CommandText = """
                    UPDATE historical_documents
                    SET first_available_at = discovered_at
                    WHERE provider = 'fed-rss';
                    """;
                Assert.That(await corrupt.ExecuteNonQueryAsync(), Is.EqualTo(2));
            }

            var second = await synchronizer.BackfillArchivesAsync(year, CancellationToken.None);

            Assert.That(second.NewDocuments, Is.Zero);
            Assert.That(second.RefreshedDocuments, Is.EqualTo(2));
            Assert.That(second.UnchangedDocuments, Is.Zero);
            Assert.That(second.Errors, Is.Empty);

            await using (var db = new SqliteConnection(connection))
            {
                await db.OpenAsync();
                await using var versions = db.CreateCommand();
                versions.CommandText = "SELECT COUNT(*) FROM document_extraction_versions;";
                Assert.That(Convert.ToInt32(await versions.ExecuteScalarAsync()), Is.EqualTo(2));

                await using var timestamps = db.CreateCommand();
                timestamps.CommandText = """
                    SELECT COUNT(*)
                    FROM historical_documents
                    WHERE provider = 'fed-rss'
                      AND first_available_at <> published_at;
                    """;
                Assert.That(Convert.ToInt32(await timestamps.ExecuteScalarAsync()), Is.Zero);
            }

            var third = await synchronizer.BackfillArchivesAsync(year, CancellationToken.None);
            Assert.That(third.RefreshedDocuments, Is.Zero);
            Assert.That(third.UnchangedDocuments, Is.EqualTo(2));
        }
        finally
        {
            foreach (var file in new[] { databasePath, databasePath + "-wal", databasePath + "-shm" })
            {
                if (File.Exists(file))
                {
                    File.Delete(file);
                }
            }
        }
    }

    [Test]
    public async Task BackfillArchivesAsync_PrefersExplicitReleaseDatesForFomcFilesAndBeigeBook()
    {
        const string pressIndex = "https://www.federalreserve.gov/newsevents/pressreleases.htm";
        const string speechIndex = "https://www.federalreserve.gov/newsevents/speeches-testimony.htm";
        const string fomcIndex = "https://www.federalreserve.gov/monetarypolicy/fomc_historical_year.htm";
        const string fomcYear = "https://www.federalreserve.gov/monetarypolicy/fomchistorical2020.htm";
        const string fomcFile = "https://www.federalreserve.gov/monetarypolicy/files/FOMC20200429material.pdf";
        const string beigeBook = "https://www.federalreserve.gov/monetarypolicy/beigebook202001.htm";
        const string misdatedBeigeBook = "https://www.federalreserve.gov/monetarypolicy/beigebook202003.htm";
        var databasePath = Path.Combine(Path.GetTempPath(), $"fed-release-dates-{Guid.NewGuid():N}.db");
        var connection = $"Data Source={databasePath};Foreign Keys=True";
        var documents = new Dictionary<string, WebDocumentFetchResult>(StringComparer.OrdinalIgnoreCase)
        {
            [pressIndex] = new(true, false, "Press Releases",
                Array.Empty<WebDocumentLink>(), null, null, "text/html", false, null),
            [speechIndex] = new(true, false, "Speeches and Testimony",
                Array.Empty<WebDocumentLink>(), null, null, "text/html", false, null),
            [fomcIndex] = new(true, false, "FOMC Historical Materials",
                [new WebDocumentLink(fomcYear, "2020 meetings")],
                null, null, "text/html", false, null),
            [fomcYear] = new(true, false, """
                Released May 21, 2020
                FOMC meeting materials
                Released January 14, 2020
                January 2020 Beige Book
                Released January 6, 2021
                March 2020 Beige Book
                """,
                [
                    new WebDocumentLink(fomcFile, "FOMC meeting materials"),
                    new WebDocumentLink(beigeBook, "January 2020 Beige Book"),
                    new WebDocumentLink(misdatedBeigeBook, "March 2020 Beige Book")
                ],
                null, null, "text/html", false, null),
            [fomcFile] = new(true, false, "April FOMC meeting materials.",
                Array.Empty<WebDocumentLink>(), null, null, "application/pdf", false, null),
            [beigeBook] = new(true, false, "Beige Book - January 15, 2020\nNational Summary.",
                Array.Empty<WebDocumentLink>(), null, null, "text/html", false, null),
            [misdatedBeigeBook] = new(true, false, "National Summary\nThis report was prepared in February 2020.",
                Array.Empty<WebDocumentLink>(), null, null, "text/html", false, null)
        };

        try
        {
            using var client = new HttpClient(new StubHandler());
            var adapters = new HistoricalDocumentAdapters(
                client,
                connection,
                NullLogger<HistoricalDocumentAdapters>.Instance);
            await adapters.InitializeAsync(CancellationToken.None);
            await HistoricalDocumentIntegritySchema.InitializeAsync(connection, CancellationToken.None);

            var synchronizer = new FedRssDocumentSynchronizer(
                client,
                new StubDocumentFetcher(documents),
                connection,
                new DataHubOptions(),
                NullLogger<FedRssDocumentSynchronizer>.Instance);

            var result = await synchronizer.BackfillArchivesAsync(2020, CancellationToken.None);

            Assert.That(result.DiscoveredItems, Is.EqualTo(3));
            Assert.That(result.NewDocuments, Is.EqualTo(3));
            Assert.That(result.Errors, Is.Empty);

            await using var db = new SqliteConnection(connection);
            await db.OpenAsync();
            foreach (var (url, expectedDate) in new[]
            {
                (fomcFile, "2020-05-21"),
                (beigeBook, "2020-01-15"),
                (misdatedBeigeBook, "2020-03-01")
            })
            {
                await using var command = db.CreateCommand();
                command.CommandText = """
                    SELECT published_at
                    FROM historical_documents
                    WHERE provider = 'fed-rss' AND source_url = $url;
                    """;
                command.Parameters.AddWithValue("$url", url);
                Assert.That(
                    await command.ExecuteScalarAsync() as string,
                    Does.StartWith(expectedDate));
            }
        }
        finally
        {
            foreach (var file in new[] { databasePath, databasePath + "-wal", databasePath + "-shm" })
            {
                if (File.Exists(file))
                {
                    File.Delete(file);
                }
            }
        }
    }

    [Test]
    public async Task BackfillArchivesAsync_ImportsFomcMinutesWithReleaseDate()
    {
        const string pressIndex = "https://www.federalreserve.gov/newsevents/pressreleases.htm";
        const string speechIndex = "https://www.federalreserve.gov/newsevents/speeches-testimony.htm";
        const string fomcIndex = "https://www.federalreserve.gov/monetarypolicy/fomc_historical_year.htm";
        const string fomcYear = "https://www.federalreserve.gov/monetarypolicy/fomchistorical2020.htm";
        const string fomcMemos = "https://www.federalreserve.gov/monetarypolicy/2020-fomc-memos.htm";
        const string minutes = "https://www.federalreserve.gov/monetarypolicy/fomcminutes20200129.htm";
        var databasePath = Path.Combine(Path.GetTempPath(), $"fed-fomc-backfill-{Guid.NewGuid():N}.db");
        var connection = $"Data Source={databasePath};Foreign Keys=True";
        var pages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [pressIndex] = "<html><body><h1>Press Releases</h1></body></html>",
            [speechIndex] = "<html><body><h1>Speeches and Testimony</h1></body></html>",
            [fomcIndex] = """
                <html><body>
                  <a href="/monetarypolicy/fomchistorical2020.htm">2020 meetings</a>
                  <a href="/monetarypolicy/2020-fomc-memos.htm">FOMC memoranda</a>
                </body></html>
                """,
            [fomcYear] = """
                <html><body>
                  <p>Released February 19, 2020</p>
                  <a href="/monetarypolicy/fomcminutes20200129.htm">Minutes of the January 28-29, 2020 FOMC meeting</a>
                </body></html>
                """,
            [fomcMemos] = """
                <html><body><h1>2020 FOMC memoranda archive</h1>
                  <a href="/monetarypolicy/fomcminutes20200129.htm">Minutes of the January 28-29, 2020 FOMC meeting</a>
                </body></html>
                """,
            [minutes] = """
                <html><body><div id="article">
                  <h1>Minutes of the January 28-29, 2020 FOMC meeting</h1>
                  <p>Participants discussed economic conditions, inflation, employment, and policy rates.</p>
                </div></body></html>
                """
        };

        try
        {
            using var client = new HttpClient(new StubHandler());
            var adapters = new HistoricalDocumentAdapters(
                client,
                connection,
                NullLogger<HistoricalDocumentAdapters>.Instance);
            await adapters.InitializeAsync(CancellationToken.None);
            await HistoricalDocumentIntegritySchema.InitializeAsync(connection, CancellationToken.None);

            using var pageClient = new HttpClient(new StubHandler(request =>
            {
                if (!pages.TryGetValue(request.RequestUri!.AbsoluteUri, out var body))
                {
                    throw new InvalidOperationException($"Unexpected Fed archive URL: {request.RequestUri}");
                }

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(body, Encoding.UTF8, "text/html")
                };
            }));
            var synchronizer = new FedRssDocumentSynchronizer(
                client,
                new SafePageFetcher(pageClient),
                connection,
                new DataHubOptions(),
                NullLogger<FedRssDocumentSynchronizer>.Instance);

            var result = await synchronizer.BackfillArchivesAsync(1996, CancellationToken.None);

            Assert.That(result.ArchiveIndexesChecked, Is.EqualTo(5));
            Assert.That(result.DiscoveredItems, Is.EqualTo(1));
            Assert.That(result.NewDocuments, Is.EqualTo(1));
            Assert.That(result.Errors, Is.Empty);

            await using var db = new SqliteConnection(connection);
            await db.OpenAsync();
            await using var document = db.CreateCommand();
            document.CommandText = """
                SELECT text, published_at, first_available_at
                FROM historical_documents
                WHERE provider = 'fed-rss';
                """;
            await using var reader = await document.ExecuteReaderAsync();
            Assert.That(await reader.ReadAsync(), Is.True);
            Assert.That(reader.GetString(0), Does.Contain("Minutes of the January 28-29, 2020 FOMC meeting"));
            Assert.That(reader.GetString(1), Does.StartWith("2020-02-19"));
            Assert.That(reader.GetString(2), Does.StartWith("2020-02-19"));

            await reader.CloseAsync();
            await using var archiveCheck = db.CreateCommand();
            archiveCheck.CommandText = """
                SELECT COUNT(*) FROM historical_documents
                WHERE provider = 'fed-rss'
                  AND source_url = $url;
                """;
            archiveCheck.Parameters.AddWithValue("$url", fomcMemos);
            Assert.That(Convert.ToInt32(await archiveCheck.ExecuteScalarAsync()), Is.Zero);
        }
        finally
        {
            foreach (var file in new[] { databasePath, databasePath + "-wal", databasePath + "-shm" })
            {
                if (File.Exists(file))
                {
                    File.Delete(file);
                }
            }
        }
    }

    [Test]
    public async Task SynchronizeAsync_SharedAssetCanBeLinkedFromMultipleMinutes()
    {
        const string feed = "https://www.federalreserve.gov/feeds/press_monetary.xml";
        const string firstMinutes = "https://www.federalreserve.gov/monetarypolicy/fomcminutes20200129.htm";
        const string secondMinutes = "https://www.federalreserve.gov/monetarypolicy/fomcminutes20200315.htm";
        const string sharedAsset = "https://www.federalreserve.gov/monetarypolicy/files/shared-minutes.pdf";
        var databasePath = Path.Combine(Path.GetTempPath(), $"fed-shared-asset-{Guid.NewGuid():N}.db");
        var connection = $"Data Source={databasePath};Foreign Keys=True";
        var feedXml = $"""
            <rss><channel>
              <item><title>Minutes of the January 2020 FOMC meeting</title><link>{firstMinutes}</link><pubDate>Wed, 19 Feb 2020 00:00:00 GMT</pubDate></item>
              <item><title>Minutes of the March 2020 FOMC meeting</title><link>{secondMinutes}</link><pubDate>Wed, 08 Apr 2020 00:00:00 GMT</pubDate></item>
            </channel></rss>
            """;
        var sharedLink = new[] { new WebDocumentLink(sharedAsset, "Minutes PDF") };
        var fetchResults = new Dictionary<string, WebDocumentFetchResult>(StringComparer.OrdinalIgnoreCase)
        {
            [firstMinutes] = new(true, false, "January meeting minutes text.", sharedLink,
                null, null, "text/html", false, null),
            [secondMinutes] = new(true, false, "March meeting minutes text.", sharedLink,
                null, null, "text/html", false, null),
            [sharedAsset] = new(true, false, "Shared attached minutes PDF text.",
                Array.Empty<WebDocumentLink>(), null, null, "application/pdf", false, null)
        };

        try
        {
            using var http = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(feedXml, Encoding.UTF8, "application/xml")
            }));
            var adapters = new HistoricalDocumentAdapters(
                http, connection, NullLogger<HistoricalDocumentAdapters>.Instance);
            await adapters.InitializeAsync(CancellationToken.None);
            await HistoricalDocumentIntegritySchema.InitializeAsync(connection, CancellationToken.None);

            var options = new DataHubOptions
            {
                FedRssFeeds = [feed],
                MaxFedRssItemsPerFeed = 10
            };
            var synchronizer = new FedRssDocumentSynchronizer(
                http,
                new StubDocumentFetcher(fetchResults),
                connection,
                options,
                NullLogger<FedRssDocumentSynchronizer>.Instance);

            var result = await synchronizer.SynchronizeAsync(CancellationToken.None);

            Assert.That(result.FailedDocuments, Is.Zero, string.Join(Environment.NewLine, result.Errors));
            Assert.That(result.LinkedDocuments, Is.EqualTo(2));
            await using var db = new SqliteConnection(connection);
            await db.OpenAsync();
            await using var relations = db.CreateCommand();
            relations.CommandText = """
                SELECT COUNT(*), COUNT(DISTINCT parent_document_id)
                FROM historical_document_assets
                WHERE asset_url = $url;
                """;
            relations.Parameters.AddWithValue("$url", sharedAsset);
            await using var reader = await relations.ExecuteReaderAsync();
            Assert.That(await reader.ReadAsync(), Is.True);
            Assert.That(reader.GetInt32(0), Is.EqualTo(2));
            Assert.That(reader.GetInt32(1), Is.EqualTo(2));
        }
        finally
        {
            foreach (var file in new[] { databasePath, databasePath + "-wal", databasePath + "-shm" })
            {
                if (File.Exists(file))
                {
                    File.Delete(file);
                }
            }
        }
    }

    private sealed class StubDocumentFetcher(
        IReadOnlyDictionary<string, WebDocumentFetchResult> responses) : IWebDocumentFetcher
    {
        public Task<string?> FetchTextAsync(string url, CancellationToken cancellationToken)
        {
            return Task.FromResult(
                responses.TryGetValue(url, out var response) && response.Success
                    ? response.Text
                    : null);
        }

        public Task<WebDocumentFetchResult> FetchDocumentAsync(
            string url,
            string? entityTag,
            DateTimeOffset? lastModified,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(responses.TryGetValue(url, out var response)
                ? response
                : new WebDocumentFetchResult(
                    false, false, null, Array.Empty<WebDocumentLink>(),
                    null, null, null, false, "UnexpectedUrl"));
        }
    }

    private sealed class StubHandler(
        Func<HttpRequestMessage, HttpResponseMessage>? responseFactory = null) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(responseFactory?.Invoke(request) ?? new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("<rss/>", Encoding.UTF8, "application/xml")
            });
        }
    }
}

