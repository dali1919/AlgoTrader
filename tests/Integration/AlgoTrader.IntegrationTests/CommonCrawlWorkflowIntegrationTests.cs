using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using AlgoTrader.Host.Controllers;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.Prediction;
using AlgoTrader.Testing;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Moq.Protected;
using NUnit.Framework;

namespace AlgoTrader.IntegrationTests;

public sealed class CommonCrawlWorkflowIntegrationTests
{
    [TestCase("before-minimum")]
    [TestCase("future")]
    [TestCase("reversed")]
    [TestCase("too-many-days")]
    [TestCase("zero-days")]
    [TestCase("oversized-days")]
    [TestCase("zero-rows")]
    [TestCase("oversized-rows")]
    public async Task ImportGdeltDailyAsync_InvalidBounds_ReturnsBadRequest(string failure)
    {
        await using var database = SqliteTestDatabase.Create(nameof(CommonCrawlWorkflowIntegrationTests));
        using var http = new HttpClient();
        var documents = new SqliteDocumentCollectionStore(database.ConnectionString);
        var adapter = new HistoricalDocumentAdapters(http, documents, NullLogger<HistoricalDocumentAdapters>.Instance);
        var reader = new CommonCrawlWarcReader(http, documents, NullLogger<CommonCrawlWarcReader>.Instance);
        var controller = new ArchiveController(new ResearchArchive(database.ConnectionString), adapter, reader);

        var request = failure switch
        {
            "future" => new ArchiveImportRequest(DateOnly.FromDateTime(DateTime.UtcNow.AddDays(2)), DateOnly.FromDateTime(DateTime.UtcNow.AddDays(2))),
            "reversed" => new(new(2020, 1, 2), new(2020, 1, 1)),
            "too-many-days" => new(new(2020, 1, 1), new(2020, 1, 8)),
            "zero-days" => new(new(2020, 1, 1), new(2020, 1, 1), MaxDays: 0),
            "oversized-days" => new(new(2020, 1, 1), new(2020, 1, 1), MaxDays: 32),
            "zero-rows" => new(new(2020, 1, 1), new(2020, 1, 1), MaxRowsPerDay: 0),
            "oversized-rows" => new(new(2020, 1, 1), new(2020, 1, 1), MaxRowsPerDay: 100001),
            _ => new(new(2012, 1, 1), new(2012, 1, 1))
        };
        var result = await controller.ImportGdeltDailyAsync(request, CancellationToken.None);

        Assert.That(result, Is.InstanceOf<BadRequestObjectResult>());
        Assert.That(await controller.ImportCommonCrawlAsync(new(MaxCaptures: 0), CancellationToken.None), Is.InstanceOf<BadRequestObjectResult>());
    }

    [TestCase("target")]
    [TestCase("date")]
    [TestCase("missing")]
    public async Task ImportAsync_WarcIdentityDoesNotMatchIndex_QuarantinesWithoutMisattributingTheDocument(string failure)
    {
        await using var database = SqliteTestDatabase.Create(nameof(CommonCrawlWorkflowIntegrationTests));
        var handler = new Mock<HttpMessageHandler>();
        var target = failure == "target" ? "https://other.example.org/unrelated" : CaptureUrl;
        var date = failure == "date" ? "2021-01-02T00:00:00Z" : "2020-01-02T00:00:00Z";
        var headers = failure == "missing" ? "" : $"WARC-Target-URI: {target}\r\nWARC-Date: {date}\r\n";
        var bytes = CompressHtml("<p>" + new string('x', 150) + "</p>", headers);
        SetResponse(handler, bytes, bytes.Length, HttpStatusCode.PartialContent);
        using var http = new HttpClient(handler.Object);
        var adapter = new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance);
        await adapter.InitializeAsync(CancellationToken.None);
        await InsertCaptureAsync(database, bytes.Length);
        var reader = new CommonCrawlWarcReader(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<CommonCrawlWarcReader>.Instance);

        var result = await reader.ImportAsync(new(), CancellationToken.None);

        Assert.That(result.Imported, Is.Zero);
        Assert.That(result.Errors, Has.Length.EqualTo(1));
        var store = new SqliteDocumentIngestionStore(database.ConnectionString);
        Assert.That((await store.GetRunAsync(result.RunId!, CancellationToken.None))!.Quarantined, Is.EqualTo(1));
        Assert.That(await adapter.ReadDocumentsAsync(DateTimeOffset.UtcNow, 10, CancellationToken.None), Is.Empty);
        var item = (await store.ReadItemsAsync(result.RunId!, true, 10, CancellationToken.None)).Single();
        Assert.That(item.Reason, Does.Contain("WARC"));
        Assert.That((await new SqliteDocumentProvenanceStore(database.ConnectionString).GetCaptureAsync(item.CaptureId!, CancellationToken.None))!.RawBytes, Is.EqualTo(bytes));
    }

    [Test]
    public async Task ImportAsync_OutputFailure_RollsBackProjectionAndVersionThenReplaysRetainedCaptureOffline()
    {
        await using var database = SqliteTestDatabase.Create(nameof(CommonCrawlWorkflowIntegrationTests));
        var handler = new Mock<HttpMessageHandler>();
        var bytes = CompressHtml("<p>" + string.Join(" ", Enumerable.Repeat("A complete historical monetary policy document.", 10)) + "</p>");
        SetResponse(handler, bytes, bytes.Length, HttpStatusCode.PartialContent);
        using var http = new HttpClient(handler.Object);
        var adapter = new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance);
        await adapter.InitializeAsync(CancellationToken.None);
        await InsertCaptureAsync(database, bytes.Length);
        var reader = new CommonCrawlWarcReader(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<CommonCrawlWarcReader>.Instance);
        await using var db = await database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "CREATE TRIGGER reject_output BEFORE INSERT ON document_ingestion_outputs BEGIN SELECT RAISE(ABORT,'Injected output failure'); END";
        await command.ExecuteNonQueryAsync();

        var failed = await reader.ImportAsync(new(), CancellationToken.None);

        Assert.That(failed.Errors, Has.Length.EqualTo(1));
        command.CommandText = "SELECT COUNT(*) FROM historical_documents";
        Assert.That(Convert.ToInt64(await command.ExecuteScalarAsync()), Is.Zero);
        command.CommandText = "SELECT COUNT(*) FROM document_extraction_versions";
        Assert.That(Convert.ToInt64(await command.ExecuteScalarAsync()), Is.Zero);
        command.CommandText = "SELECT COUNT(*) FROM document_fetch_captures";
        Assert.That(Convert.ToInt64(await command.ExecuteScalarAsync()), Is.EqualTo(1));
        command.CommandText = "DROP TRIGGER reject_output";
        await command.ExecuteNonQueryAsync();
        var store = new SqliteDocumentIngestionStore(database.ConnectionString);
        var item = (await store.ReadItemsAsync(failed.RunId!, true, 10, CancellationToken.None)).Single();
        var replayed = await new DocumentIngestionReplayService(new SqliteDocumentCollectionStore(database.ConnectionString), adapter, reader)
            .ReplayAsync(new(item.Id, "output-recovery"), CancellationToken.None);

        Assert.That(replayed.Quarantined, Is.Zero);
        var afterReplay = await reader.ImportAsync(new(), CancellationToken.None);
        Assert.That(afterReplay.Remaining, Is.Zero, "Successful raw replay must acknowledge the durable queue");
        Assert.That(afterReplay.Examined, Is.Zero);
        command.CommandText = "SELECT COUNT(*) FROM historical_documents";
        Assert.That(Convert.ToInt64(await command.ExecuteScalarAsync()), Is.EqualTo(1));
        command.CommandText = "PRAGMA foreign_key_check";
        Assert.That(await command.ExecuteScalarAsync(), Is.Null);
        handler.Protected().Verify("SendAsync", Times.Once(), ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>());
    }

    private const long CaptureOffset = 100;
    private const string CaptureUrl = "https://example.org/policy";
    private const string WarcFile = "crawl-data/CC-MAIN-2020/segments/policy.warc.gz";
    private const string InsertCaptureSql = """
        INSERT INTO commoncrawl_captures(url,crawl,captured_at,digest,warc_file,offset,length)
        VALUES($url,'CC-MAIN-2020',$at,'digest',$file,$offset,$length);
        """;
    private static readonly DateTimeOffset CapturedAt = new(2020, 1, 2, 0, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task ImportAsync_ValidByteRange_ExtractsBodyAndPreservesCaptureTimeWithoutDuplicates()
    {
        await using var database = SqliteTestDatabase.Create(nameof(CommonCrawlWorkflowIntegrationTests));
        var handler = new Mock<HttpMessageHandler>();
        var payload = CompressHtml("<html><nav>Navigation</nav><script>secret-script</script><p>"
            + string.Join(" ", Enumerable.Repeat("Monetary policy affects inflation and employment.", 10)) + "</p></html>");
        SetResponse(handler, payload, payload.Length, HttpStatusCode.PartialContent);
        using var http = new HttpClient(handler.Object);
        var adapters = new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance);
        await adapters.InitializeAsync(CancellationToken.None);
        await InsertCaptureAsync(database, payload.Length);
        var reader = new CommonCrawlWarcReader(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<CommonCrawlWarcReader>.Instance);
        var controller = new ArchiveController(new ResearchArchive(database.ConnectionString), adapters, reader);

        var imported = (CrawlExtractResult)((OkObjectResult)await controller.ImportCommonCrawlAsync(
            new CrawlExtractRequest(), CancellationToken.None)).Value!;
        var replay = await reader.ImportAsync(new CrawlExtractRequest(), CancellationToken.None);
        var before = await adapters.ReadDocumentsAsync(CapturedAt.AddTicks(-1), 10, CancellationToken.None);
        var documents = (ResearchDocument[])((OkObjectResult)await controller.ReadDocumentsAsync(CapturedAt, 10, CancellationToken.None)).Value!;

        Assert.That(imported.Imported, Is.EqualTo(1));
        Assert.That(imported.Errors, Is.Empty);
        Assert.That(replay.Imported, Is.Zero);
        Assert.That(before, Is.Empty);
        Assert.That(documents, Has.Length.EqualTo(1));
        Assert.That(documents[0].Url, Is.EqualTo(CaptureUrl));
        Assert.That(documents[0].FirstSeenAt, Is.EqualTo(CapturedAt));
        Assert.That(documents[0].Text, Does.Contain("Monetary policy"));
        Assert.That(documents[0].Text, Does.Not.Contain("secret-script").And.Not.Contain("Navigation"));
        await using (var db = await database.OpenConnectionAsync())
        {
            await using var command = db.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM document_fetch_captures";
            Assert.That(Convert.ToInt64(await command.ExecuteScalarAsync()), Is.EqualTo(1));
            command.CommandText = "SELECT COUNT(*) FROM document_ingestion_outputs";
            Assert.That(Convert.ToInt64(await command.ExecuteScalarAsync()), Is.EqualTo(1));
        }
        handler.Protected().Verify("SendAsync", Times.Once(),
            ItExpr.Is<HttpRequestMessage>(request => request.RequestUri!.Host == "data.commoncrawl.org"
                && request.Headers.Range!.Ranges.Single().From == CaptureOffset
                && request.Headers.Range.Ranges.Single().To == CaptureOffset + payload.Length - 1),
            ItExpr.IsAny<CancellationToken>());
        var ingestion = new SqliteDocumentIngestionStore(database.ConnectionString);
        var item = (await ingestion.ReadItemsAsync(imported.RunId!, false, 10, CancellationToken.None)).Single();
        var service = new DocumentIngestionReplayService(new SqliteDocumentCollectionStore(database.ConnectionString), adapters, reader);
        var replayed = await service.ReplayAsync(new(item.Id, "warc-replay"), CancellationToken.None);
        Assert.That(replayed.Pending, Is.Zero);
        Assert.That(replayed.Quarantined, Is.Zero);
        Assert.That(await adapters.ReadDocumentsAsync(CapturedAt, 10, CancellationToken.None), Has.Length.EqualTo(1));
        Assert.That((await ingestion.ReadItemsAsync(replayed.Id, false, 10, CancellationToken.None)).Single().CaptureId, Is.EqualTo(item.CaptureId));
        handler.Protected().Verify("SendAsync", Times.Once(), ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>());
    }

    [Test]
    public async Task InitializeAsync_PreexistingSuccessfulJournal_BootstrapsCompletedQueueWithoutDownloadingAgain()
    {
        await using var database = SqliteTestDatabase.Create(nameof(CommonCrawlWorkflowIntegrationTests));
        var handler = new Mock<HttpMessageHandler>();
        var payload = CompressHtml("<p>" + new string('x', 200) + "</p>");
        SetResponse(handler, payload, payload.Length, HttpStatusCode.PartialContent);
        using var http = new HttpClient(handler.Object);
        var documents = new SqliteDocumentCollectionStore(database.ConnectionString);
        await documents.InitializeAsync(CancellationToken.None);
        await InsertCaptureAsync(database, payload.Length);
        var reader = new CommonCrawlWarcReader(http, documents, NullLogger<CommonCrawlWarcReader>.Instance);
        Assert.That((await reader.ImportAsync(new(), CancellationToken.None)).Imported, Is.EqualTo(1));
        await using (var db = await database.OpenConnectionAsync())
        {
            await using var command = db.CreateCommand();
            // Recreate the pre-upgrade database: completed immutable lineage, no work tables.
            command.CommandText = "DROP TABLE archive_progress; DROP TABLE crawl_extraction_work; DELETE FROM data_model_migrations WHERE component='archive-progress';";
            await command.ExecuteNonQueryAsync();
        }
        var restarted = new SqliteDocumentCollectionStore(database.ConnectionString);

        await restarted.InitializeAsync(CancellationToken.None);
        await restarted.InitializeAsync(CancellationToken.None);
        var result = await new CommonCrawlWarcReader(http, restarted, NullLogger<CommonCrawlWarcReader>.Instance).ImportAsync(new(), CancellationToken.None);

        Assert.That(result.Examined, Is.Zero);
        Assert.That(result.Remaining, Is.Zero);
        handler.Protected().Verify("SendAsync", Times.Once(), ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>());
    }

    [Test]
    public async Task ImportAsync_MultipleBatchesAcrossRestart_FailedCaptureDoesNotStarveTheNextCapture()
    {
        await using var database = SqliteTestDatabase.Create(nameof(CommonCrawlWorkflowIntegrationTests));
        var handler = new Mock<HttpMessageHandler>();
        var payload = CompressHtml("<p>" + new string('x', 200) + "</p>");
        SetResponse(handler, payload, payload.Length, HttpStatusCode.PartialContent);
        using var http = new HttpClient(handler.Object);
        await new SqliteDocumentCollectionStore(database.ConnectionString).InitializeAsync(CancellationToken.None);
        await InsertCaptureAsync(database, payload.Length, "https://example.org/0-invalid", "crawl-data/../invalid.warc.gz");
        await InsertCaptureAsync(database, payload.Length);
        var firstReader = new CommonCrawlWarcReader(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<CommonCrawlWarcReader>.Instance);

        var failed = await firstReader.ImportAsync(new(MaxCaptures: 1), CancellationToken.None);
        var restartedReader = new CommonCrawlWarcReader(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<CommonCrawlWarcReader>.Instance);
        var next = await restartedReader.ImportAsync(new(MaxCaptures: 1), CancellationToken.None);
        var repeated = await restartedReader.ImportAsync(new(MaxCaptures: 1), CancellationToken.None);

        Assert.That(failed.Errors, Has.Length.EqualTo(1));
        Assert.That(failed.HasMore, Is.True);
        Assert.That(next.Imported, Is.EqualTo(1));
        Assert.That(next.Remaining, Is.EqualTo(1), "The unresolved failure must remain visible");
        Assert.That(next.UsabilityStatus, Is.EqualTo("partial"));
        Assert.That(repeated.Examined, Is.Zero);
        Assert.That(repeated.RetrievalStatus, Is.EqualTo("partial"));
        handler.Protected().Verify("SendAsync", Times.Once(), ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>());
    }

    [TestCase("ignored-range")]
    [TestCase("truncated")]
    [TestCase("excess-bytes")]
    [TestCase("invalid-gzip")]
    public async Task ImportAsync_CorruptOrUnboundedTransport_ReportsFailureAndWritesNoDocuments(string failure)
    {
        await using var database = SqliteTestDatabase.Create(nameof(CommonCrawlWorkflowIntegrationTests));
        var handler = new Mock<HttpMessageHandler>();
        var payload = CompressHtml("<p>" + new string('x', 150) + "</p>");
        var declaredLength = payload.Length;
        var status = HttpStatusCode.PartialContent;
        if (failure == "ignored-range")
        {
            status = HttpStatusCode.OK;
        }
        else if (failure == "truncated")
        {
            payload = payload[..^1];
        }
        else if (failure == "excess-bytes")
        {
            payload = [.. payload, 0];
        }
        else
        {
            payload = Encoding.UTF8.GetBytes(new string('x', declaredLength));
        }
        SetResponse(handler, payload, declaredLength, status);
        using var http = new HttpClient(handler.Object);
        var adapters = new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance);
        await adapters.InitializeAsync(CancellationToken.None);
        await InsertCaptureAsync(database, declaredLength);
        var reader = new CommonCrawlWarcReader(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<CommonCrawlWarcReader>.Instance);

        var result = await reader.ImportAsync(new CrawlExtractRequest(), CancellationToken.None);

        Assert.That(result.Examined, Is.EqualTo(1));
        Assert.That(result.Imported, Is.Zero);
        Assert.That(result.Errors, Has.Length.EqualTo(1));
        Assert.That(await adapters.ReadDocumentsAsync(DateTimeOffset.UtcNow, 10, CancellationToken.None), Is.Empty);
        await using var db = await database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM document_ingestion_outcomes WHERE status='quarantined'";
        Assert.That(Convert.ToInt64(await command.ExecuteScalarAsync()), Is.EqualTo(1));
        command.CommandText = "SELECT COUNT(*) FROM document_fetch_captures";
        Assert.That(Convert.ToInt64(await command.ExecuteScalarAsync()), Is.EqualTo(1));
    }

    [Test]
    public async Task ImportAsync_PathTraversalAndShortBody_SkipsUnsafeCaptureAndRejectsLowInformationText()
    {
        await using var database = SqliteTestDatabase.Create(nameof(CommonCrawlWorkflowIntegrationTests));
        var handler = new Mock<HttpMessageHandler>();
        var payload = CompressHtml("<p>Too short.</p>");
        SetResponse(handler, payload, payload.Length, HttpStatusCode.PartialContent);
        using var http = new HttpClient(handler.Object);
        var adapters = new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance);
        await adapters.InitializeAsync(CancellationToken.None);
        await InsertCaptureAsync(database, payload.Length, "https://example.org/unsafe", "crawl-data/../secret.warc.gz");
        await InsertCaptureAsync(database, payload.Length);
        var reader = new CommonCrawlWarcReader(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<CommonCrawlWarcReader>.Instance);

        var result = await reader.ImportAsync(new CrawlExtractRequest(), CancellationToken.None);

        Assert.That(result.Examined, Is.EqualTo(2));
        Assert.That(result.Imported, Is.Zero);
        Assert.That(result.Skipped, Is.EqualTo(1));
        Assert.That(result.Errors, Has.Length.EqualTo(1));
        handler.Protected().Verify("SendAsync", Times.Once(), ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>());
        Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => reader.ImportAsync(new CrawlExtractRequest(MaxCaptures: 0), CancellationToken.None));
    }

    private static byte[] CompressHtml(string html, string? warcHeaders = null)
    {
        warcHeaders ??= $"WARC-Target-URI: {CaptureUrl}\r\nWARC-Date: 2020-01-02T00:00:00Z\r\n";
        var block = "HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nContent-Length: " + Encoding.UTF8.GetByteCount(html) + "\r\n\r\n" + html;
        var raw = Encoding.UTF8.GetBytes("WARC/1.0\r\nWARC-Type: response\r\n" + warcHeaders
            + "Content-Length: " + Encoding.UTF8.GetByteCount(block) + "\r\n\r\n" + block);
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionMode.Compress, leaveOpen: true))
        {
            gzip.Write(raw);
        }
        return output.ToArray();
    }

    private static void SetResponse(Mock<HttpMessageHandler> handler, byte[] payload, int declaredLength, HttpStatusCode status)
    {
        handler.Protected().Setup<Task<HttpResponseMessage>>("SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>())
            .Returns(() =>
            {
                var content = new ByteArrayContent(payload);
                content.Headers.ContentRange = new ContentRangeHeaderValue(CaptureOffset, CaptureOffset + declaredLength - 1, 50_000);
                return Task.FromResult(new HttpResponseMessage(status) { Content = content });
            });
    }

    private static async Task InsertCaptureAsync(SqliteTestDatabase database, int length,
        string url = CaptureUrl, string file = WarcFile)
    {
        await using var connection = await database.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = InsertCaptureSql;
        command.Parameters.AddWithValue("$url", url);
        command.Parameters.AddWithValue("$at", CapturedAt.ToString("O"));
        command.Parameters.AddWithValue("$file", file);
        command.Parameters.AddWithValue("$offset", CaptureOffset);
        command.Parameters.AddWithValue("$length", length);
        await command.ExecuteNonQueryAsync();
    }
}
