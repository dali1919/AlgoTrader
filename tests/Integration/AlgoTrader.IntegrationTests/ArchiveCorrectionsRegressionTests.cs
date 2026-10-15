using System.IO.Compression;
using System.Text;
using System.Text.Json;
using AlgoTrader.Domain;
using AlgoTrader.DocumentProcessing;
using AlgoTrader.Host.Controllers;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.Prediction;
using AlgoTrader.Testing;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace AlgoTrader.IntegrationTests;

public sealed class ArchiveCorrectionsRegressionTests
{
    [Test]
    public async Task FindCommonCrawlCapturesAsync_HistoricalHttpLookup_AcceptsAndPreservesIndexedIdentity()
    {
        await using var database = SqliteTestDatabase.Create(nameof(ArchiveCorrectionsRegressionTests));
        var row = JsonSerializer.Serialize(new
        {
            url = "http://example.org/policy", timestamp = "20200102000000", status = "200",
            offset = "100", length = "500", digest = "digest", filename = "crawl-data/CC-MAIN-2020/policy.warc.gz"
        });
        using var http = new HttpClient(new CommonCrawlIndexResponseHandler(row, false));
        var adapter = CreateAdapter(http, database);
        await adapter.InitializeAsync(CancellationToken.None);
        var controller = CreateController(http, database, adapter);

        var result = await controller.FindCommonCrawlCapturesAsync(new("http://example.org/policy", 1), CancellationToken.None);

        Assert.That(result, Is.TypeOf<OkObjectResult>());
        Assert.That(((CrawlLookupResult)((OkObjectResult)result).Value!).Captures.Single().Url, Is.EqualTo("http://example.org/policy"));
    }

    [TestCase("file:///tmp/article", 1)]
    [TestCase("https://user:password@example.org/policy", 1)]
    [TestCase("https://example.org/policy", 0)]
    [TestCase("https://example.org/policy", 13)]
    [TestCase("http://localhost/policy", 1)]
    [TestCase("http://[::1]/policy", 1)]
    public async Task FindCommonCrawlCapturesAsync_InvalidRequest_Returns400BeforeCreatingRun(string url, int maxIndexes)
    {
        await using var database = SqliteTestDatabase.Create(nameof(ArchiveCorrectionsRegressionTests));
        var handler = new DocumentIngestionResponseHandler([]);
        using var http = new HttpClient(handler);
        var adapter = CreateAdapter(http, database);
        await adapter.InitializeAsync(CancellationToken.None);
        var controller = CreateController(http, database, adapter);

        var result = await controller.FindCommonCrawlCapturesAsync(new(url, maxIndexes), CancellationToken.None);

        Assert.That(result, Is.TypeOf<BadRequestObjectResult>());
        Assert.That(handler.Requests, Is.Zero);
        Assert.That(await new SqliteDocumentIngestionStore(database.ConnectionString).ReadRunsAsync(10, CancellationToken.None), Is.Empty);
    }

    [Test]
    public void ExtractReadableText_FedPageChrome_SelectsArticleAndPreservesArticleHeader()
    {
        const string html = """
            <html><head><title>Board of Governors</title></head><body>
            <a class="skip-link" href="#content">Skip to main content</a>
            <div class="usa-banner">An official .gov website uses HTTPS</div>
            <div role="navigation"><div>Recent Postings Calendar Publications</div>Careers FAQs</div>
            <div id="content"><div class="social-links">Facebook Instagram LinkedIn Threads</div>
            <article><header><h1>Monetary policy announcement</h1><time>January 2, 2020</time></header>
            <p>Interest rates and inflation outlook.</p><p>Risks include changes in employment.</p></article></div>
            <footer>Site Map A-Z index</footer></body></html>
            """;

        var text = CommonCrawlWarcReader.ExtractReadableText(html, 40000);

        Assert.That(text, Is.EqualTo("Monetary policy announcement January 2, 2020 Interest rates and inflation outlook. Risks include changes in employment."));
    }

    [Test]
    public void ExtractReadableText_MainWithNestedBoilerplate_RemovesWholeNestedSectionsWithoutDeletingProse()
    {
        const string html = """
            <main><h1>Inflation &amp; employment</h1><div class="cookie-banner"><div>Cookie options</div>Accept all</div>
            <p>Social media companies affect employment.</p><aside>Related links</aside>
            <p>HTTPS adoption is discussed in this article.</p><!-- hidden comment --></main>
            """;

        var text = CommonCrawlWarcReader.ExtractReadableText(html, 40000);

        Assert.That(text, Is.EqualTo("Inflation & employment Social media companies affect employment. HTTPS adoption is discussed in this article."));
    }

    [Test]
    public void ExtractReadableText_NoMainMarkup_FallsBackToBodyWithStableWhitespaceAndFullContent()
    {
        var html = "\uFEFF<html><head><title>Site title</title></head><body><header>Site navigation</header><p>"
            + new string('x', 1100) + "</p><footer>Site footer</footer></body></html>";

        var text = CommonCrawlWarcReader.ExtractReadableText(html, 1000);

        Assert.That(text, Is.EqualTo(new string('x', 1100)));
    }

    [Test]
    public async Task ImportGdeltDailyAsync_MetadataRow_PersistsHashedVersionAndRejectsArticleEvidence()
    {
        await using var database = SqliteTestDatabase.Create(nameof(ArchiveCorrectionsRegressionTests));
        using var http = new HttpClient(new DocumentIngestionResponseHandler(CreateGdeltArchive()));
        var adapter = CreateAdapter(http, database);
        await adapter.InitializeAsync(CancellationToken.None);

        var imported = await adapter.ImportGdeltDailyAsync(new(new(2020, 1, 2), new(2020, 1, 2)), CancellationToken.None);

        Assert.That(imported.Imported, Is.EqualTo(1));
        await using var db = await database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT document_type,extractor_version,content_hash,retrieved_at,extraction_status FROM historical_documents WHERE id='1300000002'";
        await using (var projection = await command.ExecuteReaderAsync())
        {
            Assert.That(await projection.ReadAsync(), Is.True);
            Assert.That(projection.GetString(0), Is.EqualTo("gdelt-metadata"));
            Assert.That(projection.GetString(1), Is.EqualTo("gdelt-v1-journal-v3"));
            Assert.That(projection.GetString(2), Has.Length.EqualTo(64));
            Assert.That(projection.GetString(3), Is.Not.Empty);
            Assert.That(projection.GetString(4), Is.EqualTo("complete"));
        }
        command.CommandText = "SELECT id,text,content_hash,capture_id,publication_basis,availability_basis FROM document_extraction_versions WHERE document_id='1300000002'";
        long versionId;
        string text;
        string hash;
        await using (var version = await command.ExecuteReaderAsync())
        {
            Assert.That(await version.ReadAsync(), Is.True);
            versionId = version.GetInt64(0);
            text = version.GetString(1);
            hash = version.GetString(2);
            Assert.That(hash, Is.EqualTo(ContentFingerprint.ComputeSha256Hex(text)));
            Assert.That(version.GetString(3), Is.Not.Empty);
            Assert.That(version.GetString(4), Is.EqualTo("gdelt-dateadded-not-publication"));
            Assert.That(version.GetString(5), Is.EqualTo("gdelt-dateadded-end-of-day-reconstruction"));
        }
        var documents = await adapter.ReadDocumentsAsync(DateTimeOffset.UtcNow, 10, CancellationToken.None);
        Assert.That(documents.Single().Kind, Is.EqualTo("gdelt-metadata"));
        await new ResearchArchive(database.ConnectionString).InitializeAsync(CancellationToken.None);
        var evidence = new SqliteEventEvidenceStore(database.ConnectionString);
        await evidence.InitializeAsync(CancellationToken.None);
        Assert.ThrowsAsync<ArgumentException>(() => evidence.SaveAsync(new("metadata-proof", "event", "macro", true,
            DateTimeOffset.UtcNow, "reviewer", "manual", "Metadata cannot prove article content",
            [new($"1300000002:extraction:{versionId}", hash, text)]), CancellationToken.None));
        var repeated = await adapter.ImportGdeltDailyAsync(new(new(2020, 1, 2), new(2020, 1, 2)), CancellationToken.None);
        Assert.That(repeated.Imported, Is.Zero);
        command.CommandText = "SELECT COUNT(*) FROM document_extraction_versions WHERE document_id='1300000002'";
        Assert.That(Convert.ToInt64(await command.ExecuteScalarAsync()), Is.EqualTo(1));
        command.CommandText = "PRAGMA foreign_key_check";
        Assert.That(await command.ExecuteScalarAsync(), Is.Null);
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("  ")]
    public void ExtractReadableText_EmptyHtml_ReturnsEmpty(string? html)
    {
        Assert.That(CommonCrawlWarcReader.ExtractReadableText(html, 1000), Is.Empty);
    }

    [Test]
    public void ExtractReadableText_HiddenNodesAndMainRole_RemovesChromeByStructure()
    {
        const string html = """
            <div role="banner">Site banner</div><div role="main"><h1>Employment</h1>
            <div hidden>Hidden text</div><p aria-hidden="TRUE">Hidden accessibility text</p>
            <p>Visible economic analysis.</p><div role="contentinfo">Legal footer</div></div>
            """;

        Assert.That(CommonCrawlWarcReader.ExtractReadableText(html, 1000), Is.EqualTo("Employment Visible economic analysis."));
    }

    [Test]
    public async Task ReplayAsync_LegacyWarcText_AppendsCleanVersionAndUpdatesProjectionWithoutNetworkOrEvidenceLoss()
    {
        await using var database = SqliteTestDatabase.Create(nameof(ArchiveCorrectionsRegressionTests));
        const string url = "https://example.org/policy";
        var at = new DateTimeOffset(2020, 1, 2, 0, 0, 0, TimeSpan.Zero);
        var prose = string.Join(" ", Enumerable.Repeat("Monetary policy affects inflation and employment.", 4));
        var html = "<body><div role='navigation'>Skip to main content Facebook</div><main><p>" + prose + "</p></main></body>";
        var block = "HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nContent-Length: " + Encoding.UTF8.GetByteCount(html) + "\r\n\r\n" + html;
        var raw = Encoding.UTF8.GetBytes("WARC/1.0\r\nWARC-Type: response\r\nWARC-Target-URI: " + url
            + "\r\nWARC-Date: 2020-01-02T00:00:00Z\r\nContent-Length: " + Encoding.UTF8.GetByteCount(block) + "\r\n\r\n" + block);
        using var compressed = new MemoryStream();
        using (var gzip = new GZipStream(compressed, CompressionMode.Compress, true))
        {
            gzip.Write(raw);
        }
        var bytes = compressed.ToArray();
        const string file = "crawl-data/CC-MAIN-2020/policy.warc.gz";
        const string source = "https://data.commoncrawl.org/" + file;
        var handler = new DocumentIngestionResponseHandler([]);
        using var http = new HttpClient(handler);
        var adapter = CreateAdapter(http, database);
        await adapter.InitializeAsync(CancellationToken.None);
        var ingestion = new SqliteDocumentIngestionStore(database.ConnectionString);
        var provenance = new SqliteDocumentProvenanceStore(database.ConnectionString);
        var run = await ingestion.BeginRunAsync("commoncrawl", "extract", "{}", CancellationToken.None);
        var attempt = await provenance.BeginAttemptAsync(source, "commoncrawl-warc-v2", DateTimeOffset.UtcNow, CancellationToken.None);
        var item = await ingestion.BeginItemAsync(run, "cc-warc", source,
            JsonSerializer.Serialize(new CrawlCapture(url, at, "CC-MAIN-2020", "digest", file, 100, bytes.Length)), CancellationToken.None);
        var capture = new DocumentFetchCapture("legacy-warc", source, source, DateTimeOffset.UtcNow, 206,
            "application/gzip", null, null, bytes, true, null);
        await provenance.SaveCaptureAsync(capture, CancellationToken.None);
        await ingestion.AttachCaptureAsync(item, capture.Id, CancellationToken.None);
        var documentId = "cc:" + ContentFingerprint.ComputeSha256Hex(url + "|" + at.ToString("O"))[..32];
        var dirtyText = "Skip to main content Facebook " + prose;
        await new ArchiveDocumentProjectionStore(database.ConnectionString).SaveAsync(new(item, attempt, capture), documentId,
            "commoncrawl-warc", url, at, dirtyText, "example.org", "commoncrawl-warc-v2", true, CancellationToken.None);
        await ingestion.FinishRunAsync(run, CancellationToken.None);
        var service = new DocumentIngestionReplayService(new SqliteDocumentCollectionStore(database.ConnectionString), adapter, new CommonCrawlWarcReader(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<CommonCrawlWarcReader>.Instance));

        var replay = await service.ReplayAsync(new(item, "cleanup-v3"), CancellationToken.None);
        var repeated = await service.ReplayAsync(new(item, "cleanup-v3"), CancellationToken.None);

        Assert.That(replay.Quarantined, Is.Zero);
        Assert.That(repeated.Id, Is.EqualTo(replay.Id));
        Assert.That(repeated.FinishedAt, Is.EqualTo(replay.FinishedAt));
        Assert.That(handler.Requests, Is.Zero);
        Assert.That((await provenance.GetCaptureAsync(capture.Id, CancellationToken.None))!.RawBytes, Is.EqualTo(bytes));
        await using var db = await database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT text FROM historical_documents";
        Assert.That(await command.ExecuteScalarAsync(), Is.EqualTo(prose));
        command.CommandText = "SELECT text,extractor_version,content_hash FROM document_extraction_versions ORDER BY id";
        await using var versions = await command.ExecuteReaderAsync();
        Assert.That(await versions.ReadAsync(), Is.True);
        Assert.That(versions.GetString(0), Is.EqualTo(dirtyText));
        Assert.That(versions.GetString(1), Is.EqualTo("commoncrawl-warc-v2"));
        Assert.That(versions.GetString(2), Is.EqualTo(ContentFingerprint.ComputeSha256Hex(dirtyText)));
        Assert.That(await versions.ReadAsync(), Is.True);
        Assert.That(versions.GetString(0), Is.EqualTo(prose));
        Assert.That(versions.GetString(1), Is.EqualTo("commoncrawl-warc-v4-full-text"));
        Assert.That(versions.GetString(2), Is.EqualTo(ContentFingerprint.ComputeSha256Hex(prose)));
        Assert.That(await versions.ReadAsync(), Is.False);
    }

    [Test]
    public async Task ImportGdeltDailyAsync_OutputWriteFailure_RollsBackVersionAndProjectionWhileRetainingRawCapture()
    {
        await using var database = SqliteTestDatabase.Create(nameof(ArchiveCorrectionsRegressionTests));
        using var http = new HttpClient(new DocumentIngestionResponseHandler(CreateGdeltArchive()));
        var adapter = CreateAdapter(http, database);
        await adapter.InitializeAsync(CancellationToken.None);
        await using var db = await database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "CREATE TRIGGER injected_output_failure BEFORE INSERT ON document_ingestion_outputs BEGIN SELECT RAISE(ABORT,'Injected output failure'); END";
        await command.ExecuteNonQueryAsync();

        var result = await adapter.ImportGdeltDailyAsync(new(new(2020, 1, 2), new(2020, 1, 2)), CancellationToken.None);

        Assert.That(result.Imported, Is.Zero);
        Assert.That(result.Errors, Has.Length.EqualTo(1));
        command.CommandText = "SELECT COUNT(*) FROM historical_documents";
        Assert.That(Convert.ToInt64(await command.ExecuteScalarAsync()), Is.Zero);
        command.CommandText = "SELECT COUNT(*) FROM document_extraction_versions";
        Assert.That(Convert.ToInt64(await command.ExecuteScalarAsync()), Is.Zero);
        command.CommandText = "SELECT COUNT(*) FROM document_fetch_captures";
        Assert.That(Convert.ToInt64(await command.ExecuteScalarAsync()), Is.EqualTo(1));
    }

    private static byte[] CreateGdeltArchive()
    {
        var columns = Enumerable.Repeat("", 58).ToArray();
        columns[0] = "1300000002";
        columns[1] = "20200101";
        columns[6] = "CHINA";
        columns[56] = "20200102";
        columns[57] = "https://example.org/policy";
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, true))
        {
            using var writer = new StreamWriter(zip.CreateEntry("events.CSV").Open(), Encoding.UTF8);
            writer.WriteLine(string.Join('\t', columns));
        }
        return buffer.ToArray();
    }

    private static HistoricalDocumentAdapters CreateAdapter(HttpClient http, SqliteTestDatabase database) =>
        new(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance);

    private static ArchiveController CreateController(HttpClient http, SqliteTestDatabase database, HistoricalDocumentAdapters adapter) =>
        new(new ResearchArchive(database.ConnectionString), adapter,
            new CommonCrawlWarcReader(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<CommonCrawlWarcReader>.Instance));
}
