using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Text;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.MarketData;
using AlgoTrader.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace AlgoTrader.IntegrationTests;

[NonParallelizable]
public sealed class LongHistoryOperationalCertificationTests
{
    [Test]
    [Category("Lot4Measured")]
    [Property("Requirement", "DBR-093,DBR-094")]
    public async Task SynchronizeAsync_TwentyAssetsThirtyYears_RetainsEveryBoundedFixtureSessionAcrossRestart()
    {
        // Arrange
        await using var database = SqliteTestDatabase.Create(nameof(LongHistoryOperationalCertificationTests));
        var options = new DbContextOptionsBuilder<TradingDbContext>().UseSqlite(database.ConnectionString).Options;
        await using (var context = new TradingDbContext(options))
        {
            await DatabaseBootstrap.InitializeAsync(context, CancellationToken.None);
        }
        var history = new SqliteHistoricalStore(database.ConnectionString);
        await history.InitializeAsync();
        var from = new DateOnly(1996, 1, 1);
        var to = new DateOnly(2025, 12, 31);
        var assets = Enumerable.Range(1, 20).Select(index => new MarketDataAsset(
            "LOAD" + index, "Synthetic weekday fixture", "USD", "US", "ETF",
            new Dictionary<string, string> { ["BoundedFixture"] = "LOAD" + index }, "FIXTURE", from)).ToArray();
        var provider = new BoundedFixtureProvider();
        var repository = new AdoMarketBarRepository(database.ConnectionString, NullLogger<AdoMarketBarRepository>.Instance);
        var synchronizer = CreateSynchronizer();
        var expectedSessions = Enumerable.Range(0, to.DayNumber - from.DayNumber + 1).Select(from.AddDays)
            .Where(day => day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)).ToArray();
        var cpu = Process.GetCurrentProcess().TotalProcessorTime;
        var watch = Stopwatch.StartNew();

        // Act
        var result = await synchronizer.SynchronizeAsync(CancellationToken.None);
        watch.Stop();
        var callsAfterLoad = provider.Calls;
        var restarted = await CreateSynchronizer().SynchronizeAsync(CancellationToken.None);

        // Assert
        TestContext.Out.WriteLine($"assets=20; from={from:yyyy-MM-dd}; to={to:yyyy-MM-dd}; expected_sessions_per_asset={expectedSessions.Length}; expected_rows={20 * expectedSessions.Length}; calls={callsAfterLoad}; cpu_seconds={(Process.GetCurrentProcess().TotalProcessorTime - cpu).TotalSeconds:F6}; initial_load_seconds={watch.Elapsed.TotalSeconds:F6}; new_rows={result.NewlyAddedRows}; historical_rows={result.NewlyAddedHistoricalRows}; restart_new_rows={restarted.NewlyAddedRows}; reported_coverage={result.CoverageStatus}");
        Assert.That(result.NewlyAddedRows, Is.EqualTo(20 * expectedSessions.Length));
        Assert.That(result.NewlyAddedHistoricalRows, Is.EqualTo(20 * expectedSessions.Length));
        Assert.That(callsAfterLoad, Is.EqualTo(4), "30 years exceed the production 3650-day provider window cap.");
        Assert.That(restarted.NewlyAddedRows, Is.Zero);
        Assert.That(restarted.NewlyAddedHistoricalRows, Is.Zero);
        foreach (var asset in assets)
        {
            var rows = await repository.ReadAsync(asset.Id, DateTimeOffset.MinValue, DateTimeOffset.MaxValue, 100000, CancellationToken.None);
            var historical = await history.BarsAsync(asset.Id, new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), CancellationToken.None);
            Assert.That(rows.Select(row => DateOnly.FromDateTime(row.TimestampUtc.UtcDateTime)), Is.EqualTo(expectedSessions));
            Assert.That(historical, Has.Count.EqualTo(expectedSessions.Length));
            Assert.That(rows.Select(row => row.Provider), Is.All.EqualTo("BoundedFixture"));
        }
        TestContext.Out.WriteLine("Fixture weekdays deliberately include public holidays. No independent exchange calendar or live provider qualification is asserted; production coverage warnings remain visible.");

        MarketHistorySynchronizer CreateSynchronizer() => new(repository, history, assets, [provider], from,
            NullLogger<MarketHistorySynchronizer>.Instance, clock: new FixedClock());
    }

    [Test]
    [Category("Lot4Measured")]
    [Property("Requirement", "DBR-097")]
    public async Task ReplayAsync_HundredThousandBarsAndRetainedDocumentArchive_PreservesRowsWithinMemoryBudget()
    {
        // Arrange
        await using var marketDatabase = SqliteTestDatabase.Create("MemoryMarket");
        var options = new DbContextOptionsBuilder<TradingDbContext>().UseSqlite(marketDatabase.ConnectionString).Options;
        await using (var context = new TradingDbContext(options))
        {
            await DatabaseBootstrap.InitializeAsync(context, CancellationToken.None);
        }
        await using var documentDatabase = SqliteTestDatabase.Create("MemoryDocuments");
        var payload = DocumentArchive();
        var handler = new ArchiveHandler(payload);
        using var http = new HttpClient(handler);
        var documents = new SqliteDocumentCollectionStore(documentDatabase.ConnectionString);
        var adapter = new HistoricalDocumentAdapters(http, documents, NullLogger<HistoricalDocumentAdapters>.Instance);
        await adapter.InitializeAsync(CancellationToken.None);
        var imported = await adapter.ImportGdeltDailyAsync(new(new(2020, 1, 2), new(2020, 1, 2), MaxRowsPerDay: 1), CancellationToken.None);
        var ingestion = new SqliteDocumentIngestionStore(documentDatabase.ConnectionString);
        var retained = (await ingestion.ReadItemsAsync(imported.RunId!, false, 10, CancellationToken.None)).Single(item => item.Kind == "gdelt-archive");
        var repository = new AdoMarketBarRepository(marketDatabase.ConnectionString, NullLogger<AdoMarketBarRepository>.Instance);
        var bars = Enumerable.Range(0, 100000).Select(index => new MarketBarInput("LOAD",
            new DateTimeOffset(1700, 1, 1, 0, 0, 0, TimeSpan.Zero).AddDays(index), 100, 102, 98, 100, 1000, "Fixture")).ToArray();
        var watch = Stopwatch.StartNew();

        // Act
        await repository.UpsertAsync(bars, CancellationToken.None);
        var repeated = await repository.UpsertWithResultAsync(bars, CancellationToken.None);
        var replay = await new DocumentIngestionReplayService(documents, adapter,
            new CommonCrawlWarcReader(http, documents, NullLogger<CommonCrawlWarcReader>.Instance))
            .ReplayAsync(new(retained.Id, "lot4-memory-replay", MaxRows: 1000), CancellationToken.None);
        var process = Process.GetCurrentProcess();
        process.Refresh();

        // Assert
        await using var connection = await documentDatabase.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM historical_documents";
        var documentRows = Convert.ToInt64(await command.ExecuteScalarAsync());
        command.CommandText = "SELECT body FROM document_raw_blobs";
        var retainedBytes = await command.ExecuteScalarAsync() as byte[];
        Assert.That(replay.FinishedAt, Is.Not.Null);
        Assert.That(replay.Pending, Is.Zero);
        Assert.That(documentRows, Is.EqualTo(1000));
        Assert.That(retainedBytes, Is.EqualTo(payload));
        Assert.That(handler.Calls, Is.EqualTo(1), "Replay must consume retained capture bytes without another provider call.");
        Assert.That(repeated.Unchanged, Is.EqualTo(100000));
        Assert.That(await repository.ReadRevisionsAsync("LOAD", DateTimeOffset.MaxValue, CancellationToken.None), Has.Length.EqualTo(100000));
        Assert.That(process.PeakWorkingSet64, Is.LessThan(2L * 1024 * 1024 * 1024));
        TestContext.Out.WriteLine($"bars=100000; unchanged_replay_bars={repeated.Unchanged}; retained_document_rows={documentRows}; retained_archive_bytes={payload.Length}; network_calls={handler.Calls}; peak_rss_bytes={process.PeakWorkingSet64}; elapsed_seconds={watch.Elapsed.TotalSeconds:F6}");
    }

    [Test]
    [Property("Requirement", "DBR-099")]
    public async Task SynchronizeAsync_TwoHundredMidImportCancellationsAndRestarts_PreservesEveryRetainedIdentity()
    {
        // Arrange
        await using var database = SqliteTestDatabase.Create("InterruptedImportCycles");
        var options = new DbContextOptionsBuilder<TradingDbContext>().UseSqlite(database.ConnectionString).Options;
        await using (var context = new TradingDbContext(options))
        {
            await DatabaseBootstrap.InitializeAsync(context, CancellationToken.None);
        }
        var history = new SqliteHistoricalStore(database.ConnectionString);
        await history.InitializeAsync();
        var from = new DateOnly(2000, 1, 3);
        var corpus = new[] { from, new DateOnly(2000, 6, 1), new DateOnly(2001, 1, 2) }
            .Select(day => new MarketBarInput("LOAD", new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero), 100, 102, 98, 100, 1000, "BoundedFixture")).ToArray();
        var asset = new MarketDataAsset("LOAD", "Interrupted fixture", "USD", "US", "ETF",
            new Dictionary<string, string> { ["BoundedFixture"] = "LOAD" }, "FIXTURE", from);
        var clock = new FixedClock(new DateTimeOffset(2011, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var seeded = await Create(new CallbackProvider((request, _) => Select(request))).SynchronizeAsync(CancellationToken.None);
        var original = await Repository().ReadRevisionsAsync("LOAD", DateTimeOffset.MaxValue, CancellationToken.None);
        Assert.That(original, Has.Length.EqualTo(3));
        var watch = Stopwatch.StartNew();

        // Act
        for (var cycle = 0; cycle < 200; cycle++)
        {
            using var cancellation = new CancellationTokenSource();
            var calls = 0;
            var interrupted = new CallbackProvider((request, token) =>
            {
                if (++calls == 2)
                {
                    cancellation.Cancel();
                    token.ThrowIfCancellationRequested();
                }
                return Select(request);
            });
            Assert.That(async () => await Create(interrupted).SynchronizeAsync(cancellation.Token), Throws.InstanceOf<OperationCanceledException>());
            Assert.That(calls, Is.EqualTo(2), $"Cycle {cycle}: interrupt after a completed bounded window.");
            Assert.That(await Repository().ReadRevisionsAsync("LOAD", DateTimeOffset.MaxValue, CancellationToken.None), Is.EqualTo(original), $"Interrupted cycle {cycle}");
            var recovered = await Create(new CallbackProvider((request, _) => Select(request))).SynchronizeAsync(CancellationToken.None);
            Assert.That(recovered.NewlyAddedRows, Is.Zero, $"Recovery cycle {cycle}");
            Assert.That(recovered.NewlyAddedHistoricalRows, Is.Zero, $"Recovery cycle {cycle}");
            Assert.That(recovered.CoverageStatus, Is.EqualTo("partial"), "Intentional fixture coverage gaps cannot become success after recovery.");
            Assert.That(recovered.Errors, Is.Not.Empty);
            Assert.That(await Repository().ReadRevisionsAsync("LOAD", DateTimeOffset.MaxValue, CancellationToken.None), Is.EqualTo(original), $"Recovered cycle {cycle}");
        }

        // Assert
        Assert.That(await Repository().ReadAsync("LOAD", DateTimeOffset.MinValue, DateTimeOffset.MaxValue, 10, CancellationToken.None), Has.Count.EqualTo(3));
        TestContext.Out.WriteLine($"mid_import_interruptions=200; recovery_runs=200; retained_revisions=3; identity_and_payload_comparisons=400; elapsed_seconds={watch.Elapsed.TotalSeconds:F6}; seed_new_rows={seeded.NewlyAddedRows}; coverage=partial");

        IReadOnlyList<MarketBarInput> Select(MarketHistoryRequest request) => corpus.Where(row =>
            DateOnly.FromDateTime(row.TimestampUtc.UtcDateTime) >= request.From && DateOnly.FromDateTime(row.TimestampUtc.UtcDateTime) <= request.To).ToArray();
        AdoMarketBarRepository Repository() => new(database.ConnectionString, NullLogger<AdoMarketBarRepository>.Instance);
        MarketHistorySynchronizer Create(IMarketHistoryProvider provider) => new(Repository(),
            new SqliteHistoricalStore(database.ConnectionString), [asset], [provider], from, NullLogger<MarketHistorySynchronizer>.Instance, clock: clock);
    }

    private sealed class CallbackProvider(Func<MarketHistoryRequest, CancellationToken, IReadOnlyList<MarketBarInput>> callback) : IMarketHistoryProvider
    {
        public string Name => "BoundedFixture";
        public Task<IReadOnlyList<MarketBarInput>> GetDailyBarsAsync(MarketHistoryRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(callback(request, cancellationToken));
    }

    private static byte[] DocumentArchive()
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
        {
            using var writer = new StreamWriter(zip.CreateEntry("events.CSV").Open(), Encoding.UTF8);
            for (var index = 0; index < 1000; index++)
            {
                var columns = Enumerable.Repeat("", 58).ToArray();
                columns[0] = (1300000000 + index).ToString(System.Globalization.CultureInfo.InvariantCulture);
                columns[1] = "20200101";
                columns[6] = new string('x', 1000);
                columns[56] = "20200102";
                columns[57] = "https://example.org/article/" + index;
                writer.WriteLine(string.Join('\t', columns));
            }
        }
        return output.ToArray();
    }

    private sealed class ArchiveHandler(byte[] payload) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) });
        }
    }

    private sealed class FixedClock(DateTimeOffset? current = null) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => current ?? new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    }

    private sealed class BoundedFixtureProvider : IMarketHistoryProvider
    {
        public string Name => "BoundedFixture";
        public int Calls { get; private set; }

        public Task<IReadOnlyList<MarketBarInput>> GetDailyBarsAsync(MarketHistoryRequest request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls++;
            Assert.That(request.Assets.Count, Is.LessThanOrEqualTo(20));
            Assert.That(request.To.DayNumber - request.From.DayNumber + 1, Is.LessThanOrEqualTo(3650));
            IReadOnlyList<MarketBarInput> rows = request.Assets.SelectMany(asset =>
                Enumerable.Range(0, request.To.DayNumber - request.From.DayNumber + 1)
                    .Select(request.From.AddDays)
                    .Where(day => day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday))
                    .Select(day => new MarketBarInput(asset.Id, new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero), 100, 102, 98, 100, 1000, Name))).ToArray();
            return Task.FromResult(rows);
        }
    }
}

