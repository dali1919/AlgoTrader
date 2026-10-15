using System.IO.Compression;
using System.Text;
using AlgoTrader.HostV6;
using AlgoTrader.Domain;
using AlgoTrader.Infrastructure;
using AlgoTrader.Host.Controllers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using AlgoTrader.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace AlgoTrader.IntegrationTests;

public sealed class DocumentIngestionWorkflowTests
{
    [Test]
    public async Task ReplayAsync_InterruptedCapturedInputAfterRestart_PreservesOriginalPendingStateAndRecoversOffline()
    {
        await using var database = SqliteTestDatabase.Create(nameof(DocumentIngestionWorkflowTests));
        var handler = new DocumentIngestionResponseHandler(CreateArchive(1));
        using var http = new HttpClient(handler);
        var adapter = new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance);
        await adapter.InitializeAsync(CancellationToken.None);
        var store = new SqliteDocumentIngestionStore(database.ConnectionString);
        var provenance = new SqliteDocumentProvenanceStore(database.ConnectionString);
        const string source = "https://data.gdeltproject.org/events/20200102.export.CSV.zip";
        var run = await store.BeginRunAsync("gdelt", "daily", "{}", CancellationToken.None);
        var attempt = await provenance.BeginAttemptAsync(source, "fixture-interrupted", DateTimeOffset.UtcNow, CancellationToken.None);
        var item = await store.BeginItemAsync(run, "gdelt-archive", source, "{}", CancellationToken.None, id: attempt);
        await provenance.SaveCaptureAsync(new("interrupted-capture", source, source, DateTimeOffset.UtcNow, 200,
            "application/zip", null, null, handler.Payload, true, null), CancellationToken.None);
        await store.AttachCaptureAsync(item, "interrupted-capture", CancellationToken.None);
        await new SqliteDocumentProvenanceStore(database.ConnectionString).InitializeAsync(CancellationToken.None);

        var replayed = await new DocumentIngestionReplayService(new SqliteDocumentCollectionStore(database.ConnectionString), adapter, new CommonCrawlWarcReader(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<CommonCrawlWarcReader>.Instance))
            .ReplayAsync(new(item, "restart-recovery"), CancellationToken.None);

        Assert.That(replayed.FinishedAt, Is.Not.Null);
        Assert.That(replayed.Pending, Is.Zero);
        Assert.That((await store.GetRunAsync(run, CancellationToken.None))!.FinishedAt, Is.Null);
        Assert.That((await store.GetItemAsync(item, CancellationToken.None))!.Status, Is.EqualTo("pending"));
        Assert.That((await store.ReadItemsAsync(replayed.Id, false, 10, CancellationToken.None)).Single(i => i.Kind == "gdelt-archive").ParentItemId, Is.EqualTo(item));
        Assert.That(handler.Requests, Is.Zero);
        Assert.That(await ScalarAsync(database, "SELECT COUNT(*) FROM historical_documents"), Is.EqualTo(1));
    }

    [Test]
    public async Task ImportGdeltDailyAsync_ConflictingLegacyIdentity_QuarantinesRatherThanLinkingToDifferentContent()
    {
        await using var database = SqliteTestDatabase.Create(nameof(DocumentIngestionWorkflowTests));
        var handler = new DocumentIngestionResponseHandler(CreateArchive(1, "Original actor"));
        using var http = new HttpClient(handler);
        var adapter = new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance);
        await adapter.InitializeAsync(CancellationToken.None);
        await adapter.ImportGdeltDailyAsync(new(new(2020, 1, 2), new(2020, 1, 2)), CancellationToken.None);
        handler.Payload = CreateArchive(1, "Changed actor");

        var conflicting = await adapter.ImportGdeltDailyAsync(new(new(2020, 1, 2), new(2020, 1, 2), RefreshArchive: true), CancellationToken.None);

        Assert.That(conflicting.Imported, Is.Zero);
        Assert.That(conflicting.Skipped, Is.EqualTo(1));
        var store = new SqliteDocumentIngestionStore(database.ConnectionString);
        var issues = await store.ReadItemsAsync(conflicting.RunId!, true, 10, CancellationToken.None);
        Assert.That(issues.Single().Reason, Is.EqualTo("ConflictingStoredDocument"));
        Assert.That((await adapter.ReadDocumentsAsync(DateTimeOffset.UtcNow, 10, CancellationToken.None)).Single().Text, Does.Contain("Original actor"));
    }

    [Test]
    public async Task CompleteInTransactionAsync_QuarantinedItem_RejectsOutputPublication()
    {
        await using var database = SqliteTestDatabase.Create(nameof(DocumentIngestionWorkflowTests));
        using var http = new HttpClient(new DocumentIngestionResponseHandler(CreateArchive(1)));
        var adapter = new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance);
        await adapter.InitializeAsync(CancellationToken.None);
        var store = new SqliteDocumentIngestionStore(database.ConnectionString);
        var run = await store.BeginRunAsync("fixture", "quarantine", "{}", CancellationToken.None);
        var item = await store.BeginItemAsync(run, "fixture", "https://example.org", "{}", CancellationToken.None);
        await adapter.ImportGdeltDailyAsync(new(new(2020, 1, 2), new(2020, 1, 2)), CancellationToken.None);
        await store.CompleteItemAsync(item, "quarantined", "Rejected", CancellationToken.None);
        await store.FinishRunAsync(run, CancellationToken.None);
        await using var db = await database.OpenConnectionAsync();
        await using var transaction = (SqliteTransaction)await db.BeginTransactionAsync();

        Assert.ThrowsAsync<ArgumentException>(() => SqliteDocumentIngestionStore.CompleteInTransactionAsync(db, transaction,
            item, "quarantined", "Rejected", CancellationToken.None, "1300000000"));
    }

    [Test]
    public async Task ReplayAsync_CappedArchiveAfterRestart_UsesStoredBytesAndIsIdempotent()
    {
        await using var database = SqliteTestDatabase.Create(nameof(DocumentIngestionWorkflowTests));
        var handler = new DocumentIngestionResponseHandler(CreateArchive(2));
        using var http = new HttpClient(handler);
        var adapter = new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance);
        await adapter.InitializeAsync(CancellationToken.None);
        var first = await adapter.ImportGdeltDailyAsync(new(new(2020, 1, 2), new(2020, 1, 2), MaxRowsPerDay: 1), CancellationToken.None);
        var store = new SqliteDocumentIngestionStore(database.ConnectionString);
        var original = (await store.ReadItemsAsync(first.RunId!, false, 10, CancellationToken.None)).Single(item => item.Kind == "gdelt-archive");
        var replay = new DocumentIngestionReplayService(new SqliteDocumentCollectionStore(database.ConnectionString), adapter, new CommonCrawlWarcReader(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<CommonCrawlWarcReader>.Instance));

        var result = await replay.ReplayAsync(new(original.Id, "replay-full", MaxRows: 10), CancellationToken.None);
        var repeated = await replay.ReplayAsync(new(original.Id, "replay-full", MaxRows: 10), CancellationToken.None);

        Assert.That(original.Status, Is.EqualTo("capped"));
        Assert.That(result.FinishedAt, Is.Not.Null);
        Assert.That(result.Pending, Is.Zero);
        Assert.That(repeated.Id, Is.EqualTo(result.Id));
        Assert.That(handler.Requests, Is.EqualTo(1), "Replay must not access the network");
        Assert.That(await ScalarAsync(database, "SELECT COUNT(*) FROM historical_documents"), Is.EqualTo(2));
        Assert.That(await ScalarAsync(database, "SELECT COUNT(*) FROM document_fetch_captures"), Is.EqualTo(1));
        Assert.That((await store.GetItemAsync(original.Id, CancellationToken.None))!.Status, Is.EqualTo("capped"));
        Assert.ThrowsAsync<InvalidOperationException>(() => replay.ReplayAsync(new(original.Id, "replay-full", MaxRows: 20), CancellationToken.None));
        var controller = new DocumentIngestionController(store, new SqliteDocumentProvenanceStore(database.ConnectionString), replay);
        Assert.That(await controller.ReadRunAsync(result.Id, CancellationToken.None), Is.TypeOf<OkObjectResult>());
        Assert.That(await controller.ReadRunAsync("missing", CancellationToken.None), Is.TypeOf<NotFoundResult>());
        Assert.That(await controller.ReadRunsAsync(10), Is.TypeOf<OkObjectResult>());
        Assert.That(await controller.ReadRunsAsync(0), Is.TypeOf<BadRequestObjectResult>());
        Assert.That(await controller.ReadItemsAsync(first.RunId!, true, 10), Is.TypeOf<OkObjectResult>());
        Assert.That(await controller.ReadItemsAsync("missing"), Is.TypeOf<NotFoundResult>());
        Assert.That(await controller.ReadItemsAsync(first.RunId!, limit: 0), Is.TypeOf<BadRequestObjectResult>());
        Assert.That(await controller.ReadRawAsync(original.Id, CancellationToken.None), Is.TypeOf<FileContentResult>());
        Assert.That(await controller.ReadRawAsync("missing", CancellationToken.None), Is.TypeOf<NotFoundResult>());
        Assert.That(await controller.ReplayAsync(new("missing", "missing"), CancellationToken.None), Is.TypeOf<NotFoundResult>());
        Assert.That(await controller.ReplayAsync(new(original.Id, "", MaxRows: 0), CancellationToken.None), Is.TypeOf<BadRequestObjectResult>());
        Assert.That(await controller.ReplayAsync(new(original.Id, "replay-full", MaxRows: 20), CancellationToken.None), Is.TypeOf<ConflictObjectResult>());
        Assert.That(await controller.ReplayAsync(new(original.Id, "replay-full", MaxRows: 10), CancellationToken.None), Is.TypeOf<OkObjectResult>());
    }

    private static byte[] CreateArchive(int rows, string actor = "")
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
        {
            using var writer = new StreamWriter(zip.CreateEntry("events.CSV").Open(), Encoding.UTF8);
            for (var i = 0; i < rows; i++)
            {
                var columns = Enumerable.Repeat("", 58).ToArray();
                columns[0] = (1300000000 + i).ToString(System.Globalization.CultureInfo.InvariantCulture);
                columns[1] = "20200101";
                columns[6] = actor;
                columns[56] = "20200102";
                columns[57] = "https://example.org/article/" + i;
                writer.WriteLine(string.Join('\t', columns));
            }
        }
        return output.ToArray();
    }

    [Test]
    public async Task ImportGdeltDailyAsync_InvalidRow_ArchivesBytesAndQuarantinesWithoutSilentLoss()
    {
        await using var database = SqliteTestDatabase.Create(nameof(DocumentIngestionWorkflowTests));
        var columns = Enumerable.Repeat("", 58).ToArray();
        columns[0] = "1300000001";
        columns[1] = "20200101";
        columns[56] = "20200102";
        columns[57] = "https://example.org/article";
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, true))
        {
            using var writer = new StreamWriter(zip.CreateEntry("events.CSV").Open(), Encoding.UTF8);
            writer.WriteLine(string.Join('\t', columns));
            writer.WriteLine("invalid raw row");
        }
        var bytes = buffer.ToArray();
        using var http = new HttpClient(new DocumentIngestionResponseHandler(bytes));
        var adapter = new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance);
        await adapter.InitializeAsync(CancellationToken.None);

        var result = await adapter.ImportGdeltDailyAsync(new(new(2020, 1, 2), new(2020, 1, 2)), CancellationToken.None);

        Assert.That(result.Imported, Is.EqualTo(1));
        Assert.That(result.Skipped, Is.EqualTo(1));
        Assert.That(await ScalarAsync(database, "SELECT COUNT(*) FROM document_ingestion_runs"), Is.EqualTo(1));
        Assert.That(await ScalarAsync(database, "SELECT COUNT(*) FROM document_ingestion_outcomes WHERE status='quarantined'"), Is.EqualTo(1));
        Assert.That(await ScalarAsync(database, "SELECT COUNT(*) FROM document_ingestion_outputs"), Is.EqualTo(1));
        await using var db = await database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT body FROM document_raw_blobs";
        Assert.That((byte[])(await command.ExecuteScalarAsync())!, Is.EqualTo(bytes));
    }

    [Test]
    public async Task ImportGdeltDailyAsync_InvalidArchive_RetainsRawCaptureAndFailedOutcome()
    {
        await using var database = SqliteTestDatabase.Create(nameof(DocumentIngestionWorkflowTests));
        using var http = new HttpClient(new DocumentIngestionResponseHandler(Encoding.UTF8.GetBytes("not a ZIP")));
        var adapter = new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance);
        await adapter.InitializeAsync(CancellationToken.None);

        var result = await adapter.ImportGdeltDailyAsync(new(new(2020, 1, 2), new(2020, 1, 2)), CancellationToken.None);

        Assert.That(result.Errors, Has.Length.EqualTo(1));
        Assert.That(await ScalarAsync(database, "SELECT COUNT(*) FROM document_fetch_captures"), Is.EqualTo(1));
        Assert.That(await ScalarAsync(database, "SELECT COUNT(*) FROM document_ingestion_outcomes WHERE status='quarantined'"), Is.EqualTo(1));
        Assert.That(await ScalarAsync(database, "SELECT COUNT(*) FROM historical_documents"), Is.Zero);
        var store = new SqliteDocumentIngestionStore(database.ConnectionString);
        var input = (await store.ReadItemsAsync(result.RunId!, true, 10, CancellationToken.None)).Single();
        var service = new DocumentIngestionReplayService(new SqliteDocumentCollectionStore(database.ConnectionString), adapter, new CommonCrawlWarcReader(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<CommonCrawlWarcReader>.Instance));
        var retry = await service.ReplayAsync(new(input.Id, "invalid-input-replay"), CancellationToken.None);
        Assert.That(retry.Quarantined, Is.EqualTo(1));
        Assert.That(await ScalarAsync(database, "SELECT COUNT(*) FROM document_fetch_captures"), Is.EqualTo(1));
    }

    private static async Task<long> ScalarAsync(SqliteTestDatabase database, string sql)
    {
        await using var db = await database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

}
