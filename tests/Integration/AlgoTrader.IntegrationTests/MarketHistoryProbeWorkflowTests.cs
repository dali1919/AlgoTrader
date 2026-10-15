using AlgoTrader.HistoricalIntelligence;
using AlgoTrader.Infrastructure;
using AlgoTrader.MarketData;
using AlgoTrader.Testing;
using Microsoft.Extensions.Logging.Abstractions;

namespace AlgoTrader.IntegrationTests;

public sealed class MarketHistoryProbeWorkflowTests
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task SynchronizeAsync_EmptyPrefix_RestartDefersOnlyPrefixRepairsInternalGapAndRetriesAfterExpiry(bool useCatalog)
    {
        // Arrange
        await using var database = SqliteTestDatabase.Create("HistoryProbeWorkflow");
        await using (var db = await database.OpenConnectionAsync())
        {
            await using var command = db.CreateCommand();
            command.CommandText = "CREATE TABLE MarketBars(Symbol TEXT NOT NULL,TimestampUtc TEXT NOT NULL,Open REAL,High REAL,Low REAL,Close REAL,Volume REAL,Provider TEXT,PRIMARY KEY(Symbol,TimestampUtc))";
            await command.ExecuteNonQueryAsync();
        }
        var start = new DateOnly(2020, 1, 1);
        var end = new DateOnly(2020, 3, 1);
        var clock = new MutableClock(new(2020, 3, 2, 12, 0, 0, TimeSpan.Zero));
        var repository = new AdoMarketBarRepository(database.ConnectionString, NullLogger<AdoMarketBarRepository>.Instance);
        var history = new SqliteHistoricalStore(database.ConnectionString);
        await history.InitializeAsync();
        var calendar = new SqliteTradingCalendarStore(database.ConnectionString);
        await calendar.InitializeAsync(CancellationToken.None);
        await calendar.SaveAsync(new("capacity-calendar", "CAPACITY", "UTC", "SYNTHETIC_TEST_ONLY", start, end.AddDays(5),
            Enumerable.Range(0, end.DayNumber - start.DayNumber + 6).Select(index => start.AddDays(index))
                .Select(day => new AlgoTrader.Domain.CalendarDay(day, new(day.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero), new(day.ToDateTime(new TimeOnly(17, 0)), TimeSpan.Zero))).ToArray()), CancellationToken.None);
        var provider = new LateHistoryProvider();
        var asset = new MarketDataAsset("QA", "Synthetic", "USD", "US", "ETF", new Dictionary<string, string> { [provider.Name] = "QA" }, "CAPACITY");
        var snapshot = useCatalog ? InstrumentCatalogFactory.Create([asset], start) : null;
        if (snapshot is not null)
        {
            var catalogs = new SqliteInstrumentCatalogStore(database.ConnectionString);
            await catalogs.InitializeAsync(CancellationToken.None);
            await catalogs.SaveAsync(snapshot, CancellationToken.None);
        }
        var probes = new SqliteMarketHistoryProbeStore(database.ConnectionString);
        await probes.InitializeAsync(CancellationToken.None);
        MarketHistorySynchronizer Create(SqliteMarketHistoryProbeStore store) => new(repository, history, [asset], [provider], start,
            NullLogger<MarketHistorySynchronizer>.Instance, catalog: snapshot, calendarStore: calendar, clock: clock, probeStore: store);

        // Act
        var initial = await Create(probes).SynchronizeAsync(CancellationToken.None);
        Assert.That(initial.NewlyAddedRows, Is.GreaterThan(0), string.Join(";", initial.Errors));
        Assert.That(provider.Requests.Count, Is.EqualTo(1));
        provider.RepairGap = true;
        var restarted = new SqliteMarketHistoryProbeStore(database.ConnectionString);
        await restarted.InitializeAsync(CancellationToken.None);
        var repaired = await Create(restarted).SynchronizeAsync(CancellationToken.None);
        var callsAfterRepair = provider.Requests.Count;
        var repeated = await Create(restarted).SynchronizeAsync(CancellationToken.None);

        // Assert
        Assert.That(provider.Requests[1].From, Is.EqualTo(new DateOnly(2020, 2, 10)), "A cached empty prefix cannot hide an internal recoverable gap.");
        Assert.That(repaired.NewlyAddedRows, Is.EqualTo(1));
        Assert.That(provider.Requests.Count, Is.EqualTo(callsAfterRepair), "Do not refetch an already searched prefix before retry expiry.");
        Assert.That(repeated.Coverage!.Single().IsComplete, Is.False, "An empty search is not proof of an instrument's inception.");
        Assert.That(repeated.Coverage!.Single().Warnings, Has.Some.Contains("deferred"));
        clock.Now = clock.Now.AddHours(13);
        await Create(restarted).SynchronizeAsync(CancellationToken.None);
        Assert.That(provider.Requests.Last().From, Is.EqualTo(end.AddDays(1)), "New reference sessions remain recoverable while the old prefix is deferred.");
        clock.Now = clock.Now.AddDays(2);
        await Create(restarted).SynchronizeAsync(CancellationToken.None);
        Assert.That(provider.Requests.Last().From, Is.EqualTo(start), "Negative evidence must expire.");
        await Create(restarted).ClearAsync(CancellationToken.None);
        await using var check = await database.OpenConnectionAsync();
        await using var count = check.CreateCommand();
        count.CommandText = "SELECT COUNT(*) FROM market_history_probes";
        Assert.That(Convert.ToInt64(await count.ExecuteScalarAsync()), Is.Zero);
    }

    [TestCase("empty")]
    [TestCase("network")]
    [TestCase("invalid")]
    [TestCase("cancel")]
    public async Task SynchronizeAsync_NoStoredHistory_OnlySuccessfulEmptySearchCanBeDeferred(string mode)
    {
        // Arrange
        await using var database = SqliteTestDatabase.Create("ProbeFailureClassification");
        await using (var connection = await database.OpenConnectionAsync())
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE MarketBars(Symbol TEXT,TimestampUtc TEXT,Open REAL,High REAL,Low REAL,Close REAL,Volume REAL,Provider TEXT,PRIMARY KEY(Symbol,TimestampUtc))";
            await command.ExecuteNonQueryAsync();
        }
        var repository = new AdoMarketBarRepository(database.ConnectionString, NullLogger<AdoMarketBarRepository>.Instance);
        var history = new SqliteHistoricalStore(database.ConnectionString);
        await history.InitializeAsync();
        var probes = new SqliteMarketHistoryProbeStore(database.ConnectionString);
        await probes.InitializeAsync(CancellationToken.None);
        var provider = new LateHistoryProvider { FailureMode = mode };
        var start = new DateOnly(2020, 1, 1);
        var asset = new MarketDataAsset("QA", "Synthetic", "USD", "US", "ETF", new Dictionary<string, string> { [provider.Name] = "QA" });
        var sync = new MarketHistorySynchronizer(repository, history, [asset], [provider], start, NullLogger<MarketHistorySynchronizer>.Instance,
            clock: new MutableClock(new(2020, 1, 10, 12, 0, 0, TimeSpan.Zero)), probeStore: probes);

        // Act
        for (var attempt = 0; attempt < 2; attempt++)
        {
            if (mode == "cancel")
            {
                Assert.ThrowsAsync<OperationCanceledException>(() => sync.SynchronizeAsync(CancellationToken.None));
            }
            else
            {
                var result = await sync.SynchronizeAsync(CancellationToken.None);
                Assert.That(result.CoverageStatus, Is.Not.EqualTo("complete"));
            }
        }

        // Assert
        Assert.That(provider.Requests.Count, Is.EqualTo(mode == "empty" ? 1 : 2));
    }

    private sealed class MutableClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class LateHistoryProvider : IMarketHistoryProvider
    {
        public string Name => "Late";
        public bool RepairGap { get; set; }
        public string? FailureMode { get; set; }
        public List<MarketHistoryRequest> Requests { get; } = [];

        public Task<IReadOnlyList<MarketBarInput>> GetDailyBarsAsync(MarketHistoryRequest request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            if (FailureMode == "network")
            {
                throw new HttpRequestException("Temporary external failure");
            }
            if (FailureMode == "cancel")
            {
                throw new OperationCanceledException();
            }
            if (FailureMode == "invalid")
            {
                return Task.FromResult<IReadOnlyList<MarketBarInput>>([new("QA", new(request.From.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero), -1, -1, -1, -1, -1)]);
            }
            var bars = Enumerable.Range(0, request.To.DayNumber - request.From.DayNumber + 1).Select(index => request.From.AddDays(index))
                .Where(day => day >= new DateOnly(2020, 2, 1) && (RepairGap || day != new DateOnly(2020, 2, 10)))
                .Select(day => new MarketBarInput("QA", new(day.ToDateTime(new TimeOnly(23, 0)), TimeSpan.Zero), 100, 100, 100, 100, 1)).ToArray();
            return Task.FromResult<IReadOnlyList<MarketBarInput>>(bars);
        }
    }
}
