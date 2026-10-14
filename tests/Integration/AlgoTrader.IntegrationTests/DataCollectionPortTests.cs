using System.IO.Compression;
using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using AlgoTrader.Domain;
using AlgoTrader.Host;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.IntegrationTests;

public sealed class DataCollectionPortTests
{
    [Test]
    public async Task ImportGdeltDailyAsync_InjectedRealAdapterDecorator_CompletesJournalWithoutOrchestratorChanges()
    {
        await using var database = SqliteTestDatabase.Create(nameof(DataCollectionPortTests));
        var observed = new ObservedDocumentCollectionStore(new SqliteDocumentCollectionStore(database.ConnectionString));
        using var payload = new MemoryStream();
        using (var zip = new ZipArchive(payload, ZipArchiveMode.Create, true))
        {
            zip.CreateEntry("20200101.export.CSV");
        }
        using var http = new HttpClient(new SourceHttpResponseHandler(_ => new(HttpStatusCode.OK) { Content = new ByteArrayContent(payload.ToArray()) }));
        var services = new ServiceCollection();
        services.AddSingleton<IDocumentCollectionStore>(observed);
        services.AddSingleton(http);
        services.AddSingleton<ILogger<HistoricalDocumentAdapters>>(NullLogger<HistoricalDocumentAdapters>.Instance);
        services.AddTransient<HistoricalDocumentAdapters>();
        using var provider = services.BuildServiceProvider();
        var adapter = provider.GetRequiredService<HistoricalDocumentAdapters>();
        await adapter.InitializeAsync(CancellationToken.None);

        var result = await adapter.ImportGdeltDailyAsync(new(new(2020, 1, 1), new(2020, 1, 1)), CancellationToken.None);
        var run = await new SqliteDocumentCollectionStore(database.ConnectionString).Ingestion.GetRunAsync(result.RunId!, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(result.Errors, Is.Empty);
            Assert.That(observed.ArchiveCommits, Is.EqualTo(1));
            Assert.That(run!.Pending, Is.Zero);
            Assert.That(run.FinishedAt, Is.Not.Null);
            Assert.That(provider.GetService<SqliteDocumentCollectionStore>(), Is.Null);
        });
    }

    [Test]
    public async Task CompleteArchiveAsync_InvalidAttempt_RollsBackJournalAndRetainsRawCapture()
    {
        await using var database = SqliteTestDatabase.Create(nameof(DataCollectionPortTests));
        IDocumentCollectionStore store = new SqliteDocumentCollectionStore(database.ConnectionString);
        await store.InitializeAsync(CancellationToken.None);
        var runId = await store.Ingestion.BeginRunAsync("test", "archive", "{}", CancellationToken.None);
        var url = "https://example.org/archive.zip";
        var attemptId = await store.Provenance.BeginAttemptAsync(url, "fixture-v1", DateTimeOffset.UtcNow, CancellationToken.None);
        var itemId = await store.Ingestion.BeginItemAsync(runId, "cc-index", url, "{}", CancellationToken.None, id: attemptId);
        var capture = new DocumentFetchCapture("raw", url, url, DateTimeOffset.UtcNow, 200, "application/zip", null, null, [1, 2, 3], true, null);
        await store.Provenance.SaveCaptureAsync(capture, CancellationToken.None);
        await store.Ingestion.AttachCaptureAsync(itemId, capture.Id, CancellationToken.None);
        var input = new DocumentArchiveInput(itemId, attemptId, capture);

        Assert.ThrowsAsync<ArgumentException>(() => store.CompleteArchiveAsync(input with { AttemptId = "missing-attempt" }, "accepted", null, CancellationToken.None));
        Assert.That((await store.Ingestion.GetItemAsync(itemId, CancellationToken.None))!.Status, Is.EqualTo("pending"));
        Assert.That((await store.Provenance.GetCaptureAsync(capture.Id, CancellationToken.None))!.RawBytes, Is.EqualTo(capture.RawBytes));
        await store.CompleteArchiveAsync(input, "accepted", null, CancellationToken.None);

        var restarted = new SqliteDocumentCollectionStore(database.ConnectionString);
        Assert.That((await restarted.Ingestion.GetItemAsync(itemId, CancellationToken.None))!.Status, Is.EqualTo("accepted"));
        Assert.That((await restarted.Ingestion.GetRunAsync(runId, CancellationToken.None))!.Pending, Is.Zero);
    }

    [Test]
    public async Task SaveCrawlCaptureAsync_MissingJournalItem_RollsBackCaptureProjection()
    {
        await using var database = SqliteTestDatabase.Create(nameof(DataCollectionPortTests));
        IDocumentCollectionStore store = new SqliteDocumentCollectionStore(database.ConnectionString);
        await store.InitializeAsync(CancellationToken.None);
        var capture = new CrawlCapture("https://example.org/article", DateTimeOffset.UtcNow.AddDays(-1), "CC-MAIN", "digest", "crawl-data/example.warc.gz", 0, 100);

        Assert.ThrowsAsync<SqliteException>(() => store.SaveCrawlCaptureAsync(capture, "missing-item", CancellationToken.None));

        Assert.That(await store.ReadCrawlCapturesAsync(10, CancellationToken.None), Is.Empty);
    }

    [Test]
    public async Task PersistMacroAsync_InvalidLaterObservation_RollsBackNativeVersionsVintagesAndProjection()
    {
        await using var macro = SqliteTestDatabase.Create(nameof(DataCollectionPortTests));
        await using var news = SqliteTestDatabase.Create(nameof(DataCollectionPortTests));
        IDataHubStore store = new SqliteDataHubStore(macro.ConnectionString, news.ConnectionString);
        await store.InitializeAsync(CancellationToken.None);
        var first = new MacroDataObservation("GDP", new(2020, 1, 1), 100, DateTimeOffset.UtcNow.AddDays(-1), "ALFRED");

        Assert.ThrowsAsync<ArgumentException>(() => store.PersistMacroAsync([first, first with { ObservationDate = new(2020, 2, 1), Value = double.NaN }], CancellationToken.None));
        Assert.That(await new MacroVintageStore(macro.ConnectionString).ReadAsync("GDP", DateTimeOffset.UtcNow, CancellationToken.None), Is.Empty);
        Assert.That(await new SqliteMacroSourceStore(macro.ConnectionString).ReadVintagesAsync("GDP", DateTimeOffset.UtcNow, "StrictObservedAsOf", CancellationToken.None), Is.Empty);
        await using var db = await macro.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM external_macro_observations";

        Assert.That(Convert.ToInt64(await command.ExecuteScalarAsync()), Is.Zero);
    }

    [Test]
    public async Task PersistNewsAsync_InvalidLaterCandidate_RollsBackCandidatesAndTitleSnapshots()
    {
        await using var macro = SqliteTestDatabase.Create(nameof(DataCollectionPortTests));
        await using var news = SqliteTestDatabase.Create(nameof(DataCollectionPortTests));
        IDataHubStore store = new SqliteDataHubStore(macro.ConnectionString, news.ConnectionString);
        await store.InitializeAsync(CancellationToken.None);
        await new ResearchArchive(news.ConnectionString).InitializeAsync(CancellationToken.None);
        var at = DateTimeOffset.UtcNow.AddDays(-1).ToString("O");
        var candidate = new NewsCandidate("first", "Policy announcement", "https://example.org/article", "Example", at, at, "policy");

        Assert.ThrowsAsync<FormatException>(() => store.PersistNewsAsync([candidate, candidate with { Id = "bad", PublishedUtc = "invalid-date" }], CancellationToken.None));
        Assert.That(await new NewsCandidateStore(news.ConnectionString).ReadAsync(10, CancellationToken.None), Is.Empty);
        await using var db = await news.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM document_snapshots";

        Assert.That(Convert.ToInt64(await command.ExecuteScalarAsync()), Is.Zero);
    }
}
