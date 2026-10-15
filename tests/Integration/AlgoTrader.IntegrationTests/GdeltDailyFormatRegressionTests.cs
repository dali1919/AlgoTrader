using System.IO.Compression;
using System.Text;
using AlgoTrader.Domain;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace AlgoTrader.IntegrationTests;

public sealed class GdeltDailyFormatRegressionTests
{
    // Actual 58-column records retained by the failed 2025-01-06 acceptance import.
    private const string FirstRow = "1218993682\t20240107\t202401\t2024\t2024.0192\t\t\t\t\t\t\t\t\t\t\tCHN\tCHINA\tCHN\t\t\t\t\t\t\t\t1\t051\t051\t05\t1\t3.4\t12\t1\t12\t5.90277777777778\t0\t\t\t\t\t\t\t4\tJilin, Jilin, China\tCH\tCH05\t43.8508\t126.56\t-1912247\t4\tJilin, Jilin, China\tCH\tCH05\t43.8508\t126.56\t-1912247\t20250106\thttp://europe.chinadaily.com.cn/a/202501/06/WS677b05dea310f1265a1d90ed.html";
    private const string SecondRow = "1218993683\t20240107\t202401\t2024\t2024.0192\t\t\t\t\t\t\t\t\t\t\tCHN\tCHINA\tCHN\t\t\t\t\t\t\t\t1\t051\t051\t05\t1\t3.4\t12\t2\t12\t4.98781676413256\t0\t\t\t\t\t\t\t4\tYang Yi, Guangdong, China\tCH\tCH30\t23.1183\t115.568\t9202794\t4\tYang Yi, Guangdong, China\tCH\tCH30\t23.1183\t115.568\t9202794\t20250106\thttp://europe.chinadaily.com.cn/a/202501/06/WS677b05dea310f1265a1d90ed.html";
    private const string ArchiveUrl = "https://data.gdeltproject.org/events/20250106.export.CSV.zip";

    [Test]
    public async Task ImportGdeltDailyAsync_RealDailyRecords_PreservesMetadataAvailabilityAndRepeatIdentity()
    {
        await using var database = SqliteTestDatabase.Create(nameof(GdeltDailyFormatRegressionTests));
        var bytes = CreateArchive(FirstRow, SecondRow);
        var handler = new DocumentIngestionResponseHandler(bytes);
        using var http = new HttpClient(handler);
        var adapter = new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance);
        await adapter.InitializeAsync(CancellationToken.None);
        var request = new ArchiveImportRequest(new(2025, 1, 6), new(2025, 1, 6));
        Assert.That(FirstRow.Split('\t'), Has.Length.EqualTo(58));
        Assert.That(SecondRow.Split('\t'), Has.Length.EqualTo(58));

        var first = await adapter.ImportGdeltDailyAsync(request, CancellationToken.None);

        Assert.That(first.Imported, Is.EqualTo(2));
        Assert.That(first.Skipped, Is.Zero);
        Assert.That(first.Errors, Is.Empty);
        var documents = await adapter.ReadDocumentsAsync(new(2025, 1, 7, 0, 0, 0, TimeSpan.Zero), 10, CancellationToken.None);
        Assert.That(documents, Has.Length.EqualTo(2));
        var document = documents.Single(row => row.Id.StartsWith("1218993682:extraction:", StringComparison.Ordinal));
        Assert.That(document.Kind, Is.EqualTo("gdelt-metadata"));
        Assert.That(document.Url, Is.EqualTo(FirstRow.Split('\t')[57]));
        Assert.That(document.Text, Is.EqualTo("actor1: actor2:CHINA event_code:051 goldstein:3.4 mentions:12 tone:5.90277777777778"));
        Assert.That(document.FirstSeenAt, Is.EqualTo(new DateTimeOffset(2025, 1, 7, 0, 0, 0, TimeSpan.Zero).AddTicks(-1)));
        Assert.That(await adapter.ReadDocumentsAsync(new(2025, 1, 6, 23, 59, 59, TimeSpan.Zero), 10, CancellationToken.None), Is.Empty);
        var ingestion = new SqliteDocumentIngestionStore(database.ConnectionString);
        var items = await ingestion.ReadItemsAsync(first.RunId!, false, 10, CancellationToken.None);
        Assert.That(items, Has.Length.EqualTo(3));
        Assert.That(items.All(item => item.Status == "accepted" && item.CaptureId is not null), Is.True);
        var capture = await new SqliteDocumentProvenanceStore(database.ConnectionString).GetCaptureAsync(items[0].CaptureId!, CancellationToken.None);
        Assert.That(capture!.RawBytes, Is.EqualTo(bytes));

        var repeated = await adapter.ImportGdeltDailyAsync(request, CancellationToken.None);

        Assert.That(repeated.Imported, Is.Zero);
        Assert.That(repeated.Skipped, Is.Zero);
        Assert.That((await adapter.ReadDocumentsAsync(DateTimeOffset.UtcNow, 10, CancellationToken.None)), Has.Length.EqualTo(2));
    }

    [Test]
    public async Task ImportGdeltDailyAsync_BatchesAcrossNewInstances_ConsumesSuffixAfterRestart()
    {
        await using var database = SqliteTestDatabase.Create(nameof(GdeltDailyFormatRegressionTests));
        var handler = new DocumentIngestionResponseHandler(CreateArchive(FirstRow, "invalid", SecondRow));
        using var http = new HttpClient(handler);
        var request = new ArchiveImportRequest(new(2025, 1, 6), new(2025, 1, 6), MaxRowsPerDay: 1);
        var results = new List<ArchiveImportResult>();
        for (var batch = 0; batch < 4; batch++)
        {
            var adapter = new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance);
            await adapter.InitializeAsync(CancellationToken.None);
            results.Add(await adapter.ImportGdeltDailyAsync(request, CancellationToken.None));
        }

        Assert.That(results.Sum(result => result.Imported), Is.EqualTo(2));
        Assert.That(results.Sum(result => result.Skipped), Is.EqualTo(1));
        Assert.That(handler.Requests, Is.EqualTo(1), "Resume must use the retained immutable archive");
        Assert.That(results.Select(result => result.Progress!.Single().NextRow), Is.EqualTo(new[] { 1, 2, 3, 3 }));
        Assert.That(results.Select(result => result.HasMore), Is.EqualTo(new[] { true, true, false, false }));
        Assert.That(results.Last().Progress!.Single().Rejected, Is.EqualTo(1));
        Assert.That(results.Last().RetrievalStatus, Is.EqualTo("complete"));
        Assert.That(results.All(result => result.UsabilityStatus == "partial"), Is.True);
    }

    [Test]
    public async Task ImportGdeltDailyAsync_ProjectionFailureAfterFirstRow_ResumesFailedRowWithoutLosingCommittedCounters()
    {
        await using var database = SqliteTestDatabase.Create(nameof(GdeltDailyFormatRegressionTests));
        var handler = new DocumentIngestionResponseHandler(CreateArchive(FirstRow, SecondRow));
        using var http = new HttpClient(handler);
        var documents = new SqliteDocumentCollectionStore(database.ConnectionString);
        var adapter = new HistoricalDocumentAdapters(http, documents, NullLogger<HistoricalDocumentAdapters>.Instance);
        await adapter.InitializeAsync(CancellationToken.None);
        await using var db = await database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "CREATE TRIGGER fail_second BEFORE INSERT ON historical_documents WHEN NEW.id='1218993683' BEGIN SELECT RAISE(ABORT,'Injected failure'); END";
        await command.ExecuteNonQueryAsync();

        var failed = await adapter.ImportGdeltDailyAsync(new(new(2025, 1, 6), new(2025, 1, 6)), CancellationToken.None);
        command.CommandText = "DROP TRIGGER fail_second";
        await command.ExecuteNonQueryAsync();
        var resumed = await new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance)
            .ImportGdeltDailyAsync(new(new(2025, 1, 6), new(2025, 1, 6)), CancellationToken.None);

        Assert.That(failed.Imported, Is.EqualTo(1));
        Assert.That(failed.Progress!.Single().NextRow, Is.EqualTo(1));
        Assert.That(failed.Errors, Has.Length.EqualTo(1));
        Assert.That(resumed.Imported, Is.EqualTo(1));
        Assert.That(resumed.Errors, Is.Empty);
        Assert.That(resumed.Progress!.Single().NextRow, Is.EqualTo(2));
        Assert.That(resumed.HasMore, Is.False);
        Assert.That(resumed.UsabilityStatus, Is.EqualTo("complete"));
        Assert.That(handler.Requests, Is.EqualTo(1));
    }

    [Test]
    public async Task ReplayAsync_PreviouslyQuarantinedDailyRow_RecoversStoredArchiveOfflineWithoutChangingOriginalOutcome()
    {
        await using var database = SqliteTestDatabase.Create(nameof(GdeltDailyFormatRegressionTests));
        var bytes = CreateArchive(FirstRow, SecondRow);
        var handler = new DocumentIngestionResponseHandler(bytes);
        using var http = new HttpClient(handler);
        var adapter = new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance);
        await adapter.InitializeAsync(CancellationToken.None);
        var ingestion = new SqliteDocumentIngestionStore(database.ConnectionString);
        var provenance = new SqliteDocumentProvenanceStore(database.ConnectionString);
        var originalRun = await ingestion.BeginRunAsync("gdelt", "daily", "{}", CancellationToken.None);
        var attempt = await provenance.BeginAttemptAsync(ArchiveUrl, "gdelt-v1-journal-v1", DateTimeOffset.UtcNow, CancellationToken.None);
        var archiveItem = await ingestion.BeginItemAsync(originalRun, "gdelt-archive", ArchiveUrl, "{}", CancellationToken.None, id: attempt);
        await provenance.SaveCaptureAsync(new("daily-capture", ArchiveUrl, ArchiveUrl, DateTimeOffset.UtcNow, 200,
            "application/zip", null, null, bytes, true, null), CancellationToken.None);
        await ingestion.AttachCaptureAsync(archiveItem, "daily-capture", CancellationToken.None);
        var rejectedRow = await ingestion.BeginItemAsync(originalRun, "gdelt-row", ArchiveUrl, "{}", CancellationToken.None, archiveItem);
        await ingestion.AttachCaptureAsync(rejectedRow, "daily-capture", CancellationToken.None);
        await ingestion.CompleteItemAsync(rejectedRow, "quarantined", "InvalidGdeltRow", CancellationToken.None);
        await ingestion.CompleteItemAsync(archiveItem, "capped", "MaxRowsReached", CancellationToken.None);
        await ingestion.FinishRunAsync(originalRun, CancellationToken.None);
        var replay = new DocumentIngestionReplayService(new SqliteDocumentCollectionStore(database.ConnectionString), adapter, new CommonCrawlWarcReader(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<CommonCrawlWarcReader>.Instance));

        var result = await replay.ReplayAsync(new(rejectedRow, "daily-format-recovery", MaxRows: 100), CancellationToken.None);
        var repeated = await replay.ReplayAsync(new(rejectedRow, "daily-format-recovery", MaxRows: 100), CancellationToken.None);

        Assert.That(result.Quarantined, Is.Zero);
        Assert.That(result.Pending, Is.Zero);
        Assert.That(result.FinishedAt, Is.Not.Null);
        Assert.That(repeated.Id, Is.EqualTo(result.Id));
        Assert.That(handler.Requests, Is.Zero);
        Assert.That((await adapter.ReadDocumentsAsync(DateTimeOffset.UtcNow, 10, CancellationToken.None)), Has.Length.EqualTo(2));
        Assert.That((await ingestion.GetItemAsync(rejectedRow, CancellationToken.None))!.Reason, Is.EqualTo("InvalidGdeltRow"));
        Assert.That((await ingestion.GetItemAsync(archiveItem, CancellationToken.None))!.Status, Is.EqualTo("capped"));
        var items = await ingestion.ReadItemsAsync(result.Id, false, 10, CancellationToken.None);
        Assert.That(items.Single(item => item.Kind == "gdelt-archive").ParentItemId, Is.EqualTo(archiveItem));
        Assert.That(items.All(item => item.CaptureId == "daily-capture" && item.Status == "accepted"), Is.True);
    }

    [TestCase(57)]
    [TestCase(59)]
    [TestCase(61)]
    public async Task ImportGdeltDailyAsync_UnsupportedDailyColumnCount_QuarantinesExactRawInput(int count)
    {
        var columns = FirstRow.Split('\t');
        if (count == 57)
        {
            columns = columns.Take(57).ToArray();
        }
        else
        {
            columns = columns.Take(56).Concat(Enumerable.Repeat("", count - 58))
                .Concat(["20250106", FirstRow.Split('\t')[57]]).ToArray();
        }
        await AssertRejectedAsync(string.Join('\t', columns));
    }

    [TestCase(56, "99991231")]
    [TestCase(56, "20251306")]
    [TestCase(1, "20241307")]
    [TestCase(1, "20250107")]
    [TestCase(57, "file:///tmp/article")]
    public async Task ImportGdeltDailyAsync_InvalidDailyDateOrUrl_QuarantinesWithoutPublishing(int index, string value)
    {
        var columns = FirstRow.Split('\t');
        columns[index] = value;

        await AssertRejectedAsync(string.Join('\t', columns));
    }

    private static async Task AssertRejectedAsync(string line)
    {
        await using var database = SqliteTestDatabase.Create(nameof(GdeltDailyFormatRegressionTests));
        using var http = new HttpClient(new DocumentIngestionResponseHandler(CreateArchive(line)));
        var adapter = new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance);
        await adapter.InitializeAsync(CancellationToken.None);

        var result = await adapter.ImportGdeltDailyAsync(new(new(2025, 1, 6), new(2025, 1, 6)), CancellationToken.None);

        Assert.That(result.Imported, Is.Zero);
        Assert.That(result.Skipped, Is.EqualTo(1));
        Assert.That(await adapter.ReadDocumentsAsync(DateTimeOffset.UtcNow, 10, CancellationToken.None), Is.Empty);
        var ingestion = new SqliteDocumentIngestionStore(database.ConnectionString);
        var item = (await ingestion.ReadItemsAsync(result.RunId!, true, 10, CancellationToken.None)).Single();
        Assert.That(item.Reason, Is.EqualTo("InvalidGdeltRow"));
        Assert.That(System.Text.Json.JsonDocument.Parse(item.PayloadJson).RootElement.GetProperty("RawLine").GetString(), Is.EqualTo(line));
        Assert.That(item.CaptureId, Is.Not.Null);
    }

    private static byte[] CreateArchive(params string[] rows)
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
        {
            using var writer = new StreamWriter(zip.CreateEntry("20250106.export.CSV").Open(), Encoding.UTF8);
            foreach (var row in rows)
            {
                writer.WriteLine(row);
            }
        }
        return output.ToArray();
    }
}
