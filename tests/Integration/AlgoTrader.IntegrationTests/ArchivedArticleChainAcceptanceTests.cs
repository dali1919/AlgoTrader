using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;
using Microsoft.Extensions.Logging.Abstractions;

namespace AlgoTrader.IntegrationTests;

public sealed class ArchivedArticleChainAcceptanceTests
{
    [Test]
    public async Task ImportAsync_GdeltThenIndexThenWarc_ResolvesFullTextWithTemporalEvidenceAndNoLiveFallback()
    {
        // Arrange
        await using var database = SqliteTestDatabase.Create(nameof(ArchivedArticleChainAcceptanceTests));
        const string url = "https://example.org/policy";
        const string file = "crawl-data/CC-MAIN-2020/policy.warc.gz";
        var html = "<html><nav>Navigation</nav><article><p>" + new string('x', 110000) + " ARTICLE_FINAL_PARAGRAPH</p></article></html>";
        var block = "HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nContent-Length: " + Encoding.UTF8.GetByteCount(html) + "\r\n\r\n" + html;
        var warc = Compress(Encoding.UTF8.GetBytes("WARC/1.0\r\nWARC-Type: response\r\nWARC-Target-URI: " + url
            + "\r\nWARC-Date: 2020-03-13T00:00:00Z\r\nContent-Length: " + Encoding.UTF8.GetByteCount(block) + "\r\n\r\n" + block));
        using var zipOutput = new MemoryStream();
        using (var zip = new ZipArchive(zipOutput, ZipArchiveMode.Create, true))
        {
            using var writer = new StreamWriter(zip.CreateEntry("events.CSV").Open(), new UTF8Encoding(false));
            var columns = Enumerable.Repeat("", 58).ToArray();
            columns[0] = "1300000002";
            columns[1] = "20200312";
            columns[56] = "20200312";
            columns[57] = url;
            writer.WriteLine(string.Join('\t', columns));
        }
        var requests = new List<string>();
        using var http = new HttpClient(new SourceHttpResponseHandler(request =>
        {
            var requested = request.RequestUri!.AbsoluteUri;
            requests.Add(requested);
            if (requested.Contains("gdeltproject.org", StringComparison.Ordinal))
            {
                return new(HttpStatusCode.OK) { Content = new ByteArrayContent(zipOutput.ToArray()) };
            }
            if (requested.EndsWith("collinfo.json", StringComparison.Ordinal))
            {
                return new(HttpStatusCode.OK) { Content = new StringContent("[{\"id\":\"CC-MAIN-2020-10\",\"cdx-api\":\"https://index.commoncrawl.org/CC-MAIN-2020-10-index\"}]") };
            }
            if (requested.Contains("index.commoncrawl.org", StringComparison.Ordinal))
            {
                return new(HttpStatusCode.OK)
                {
                    Content = new StringContent(requested.Contains("showNumPages", StringComparison.Ordinal)
                        ? "{\"pages\":1,\"pageSize\":1}"
                        : JsonSerializer.Serialize(new { url, timestamp = "20200313000000", status = "200", offset = "100", length = warc.Length.ToString(System.Globalization.CultureInfo.InvariantCulture), digest = "fixture-digest", filename = file }))
                };
            }
            Assert.That(requested, Is.EqualTo("https://data.commoncrawl.org/" + file), "No live article request is permitted");
            Assert.That(request.Headers.Range!.Ranges.Single().From, Is.EqualTo(100));
            var content = new ByteArrayContent(warc);
            content.Headers.ContentRange = new ContentRangeHeaderValue(100, 99 + warc.Length, 50000);
            return new(HttpStatusCode.PartialContent) { Content = content };
        }));
        var documents = new SqliteDocumentCollectionStore(database.ConnectionString);
        var adapter = new HistoricalDocumentAdapters(http, documents, NullLogger<HistoricalDocumentAdapters>.Instance);
        await adapter.InitializeAsync(CancellationToken.None);

        // Act
        var metadata = await adapter.ImportGdeltDailyAsync(new(new(2020, 3, 12), new(2020, 3, 12)), CancellationToken.None);
        var news = new SqliteNewsSourceStore(database.ConnectionString);
        var eventSource = (await news.ReadEventsAsync(DateTimeOffset.UtcNow, "StrictObservedAsOf", 10, CancellationToken.None)).Single();
        var articles = new SqliteNewsArticleReader(database.ConnectionString);
        var beforeExtraction = DateTimeOffset.UtcNow;
        Assert.That((await articles.ReadArticleAsync(eventSource.VersionId, beforeExtraction, "StrictObservedAsOf", CancellationToken.None))!.Status, Is.EqualTo("unavailable"));
        var lookup = await adapter.FindCommonCrawlCapturesAsync(new(url, 1, FromYear: 2020, ToYear: 2020), CancellationToken.None);
        var reader = new CommonCrawlWarcReader(http, documents, NullLogger<CommonCrawlWarcReader>.Instance);
        var extraction = await reader.ImportAsync(new(MaxTextCharacters: 1000), CancellationToken.None);
        var article = await articles.ReadArticleAsync(eventSource.VersionId, DateTimeOffset.UtcNow, "StrictObservedAsOf", CancellationToken.None);
        var repeat = await reader.ImportAsync(new(), CancellationToken.None);

        // Assert
        Assert.That(metadata.Imported, Is.EqualTo(1));
        Assert.That(lookup.Captures, Has.Length.EqualTo(1));
        Assert.That(extraction.Errors, Is.Empty);
        Assert.That(article!.Status, Is.EqualTo("complete"));
        var text = await documents.Content.ReadTextAsync(article.TextVersionId!, CancellationToken.None);
        Assert.That(text, Does.EndWith("ARTICLE_FINAL_PARAGRAPH").And.Not.Contain("Navigation"));
        Assert.That(text.Length, Is.GreaterThan(110000));
        Assert.That((await documents.Manifests.ReadManifestAsync(article.TextVersionId!, CancellationToken.None))!.SourceCaptureComplete, Is.True);
        Assert.That((await articles.ReadArticleAsync(eventSource.VersionId, beforeExtraction, "StrictObservedAsOf", CancellationToken.None))!.Status, Is.EqualTo("unavailable"));
        Assert.That((await articles.ReadArticleAsync(eventSource.VersionId, new(2020, 3, 14, 0, 0, 0, TimeSpan.Zero), "HistoricalReconstruction", CancellationToken.None))!.TextVersionId, Is.EqualTo(article.TextVersionId));
        Assert.That(repeat.Imported, Is.Zero);
        Assert.That(requests.Count(requested => requested.Contains("data.commoncrawl.org", StringComparison.Ordinal)), Is.EqualTo(1));
        Assert.That(requests, Does.Not.Contain(url));
    }

    private static byte[] Compress(byte[] raw)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionMode.Compress, true))
        {
            gzip.Write(raw);
        }
        return output.ToArray();
    }
}
