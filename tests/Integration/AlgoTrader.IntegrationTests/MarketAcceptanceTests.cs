using AlgoTrader.Application.Ports;
using AlgoTrader.HistoricalIntelligence;
using AlgoTrader.Infrastructure;
using AlgoTrader.MarketData;
using AlgoTrader.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;

namespace AlgoTrader.IntegrationTests;

public sealed class MarketAcceptanceTests
{
    [Test]
    public async Task SynchronizeAsync_RetainedEwjChristmasBar_QuarantinesBothProjectionsAndRetainsAudit()
    {
        // Arrange
        await using var risk = SqliteTestDatabase.Create("EwjHolidayRisk");
        await using var history = SqliteTestDatabase.Create("EwjHolidayHistory");
        var repository = await RepositoryAsync(risk.ConnectionString);
        var store = new SqliteHistoricalStore(history.ConnectionString);
        await store.InitializeAsync();
        var start = new DateOnly(2025, 12, 24);
        var holiday = new DateOnly(2025, 12, 25);
        // Values retained in the original Twelve Data acceptance response for EWJ.
        var bars = new[]
        {
            new MarketBarInput("NIKKEI225", new(2025, 12, 24, 23, 59, 59, TimeSpan.Zero), 80.42539, 80.69393, 80.32593, 80.56463, 1767600, "Test"),
            new MarketBarInput("NIKKEI225", new(2025, 12, 25, 23, 59, 59, TimeSpan.Zero), 80.42539, 80.56463, 80.42539, 80.56463, 1767593, "Test")
        };
        await repository.InsertMissingAsync(bars, CancellationToken.None);
        await store.InsertMissingBarsAsync(bars.Select(bar => new HistoricalBar(bar.Symbol, bar.TimestampUtc, bar.Close, bar.Provider)));
        var calendar = await CalendarAsync(risk.ConnectionString, start, holiday, [holiday]);
        var quarantine = new SqliteMarketBarRejectionStore(risk.ConnectionString);
        await quarantine.InitializeAsync(CancellationToken.None);
        var provider = new WindowProvider(_ => throw new HttpRequestException("Retained valid session is sufficient"));
        var asset = new MarketDataAsset("NIKKEI225", "EWJ proxy", "USD", "Japan", "ETF",
            new Dictionary<string, string> { ["Test"] = "EWJ" }, "US_ETF", start);
        var sync = new MarketHistorySynchronizer(repository, store, [asset], [provider], start,
            NullLogger<MarketHistorySynchronizer>.Instance, calendarStore: calendar, rejectionStore: quarantine,
            clock: new EvidenceTestClock(new(2025, 12, 26, 12, 0, 0, TimeSpan.Zero)));

        // Act
        var result = await sync.SynchronizeAsync(CancellationToken.None);
        var replay = await sync.SynchronizeAsync(CancellationToken.None);

        // Assert
        Assert.That(result.QuarantinedBars, Is.EqualTo(1));
        Assert.That(replay.QuarantinedBars, Is.Zero);
        Assert.That(result.CoverageStatus, Is.EqualTo("complete"));
        Assert.That((await repository.GetSessionDatesAsync(["NIKKEI225"], start, holiday, CancellationToken.None))["NIKKEI225"], Is.EqualTo(new[] { start }));
        Assert.That(await store.BarsAsync("NIKKEI225", DateTimeOffset.UtcNow), Has.Count.EqualTo(1));
        Assert.That(provider.Requests, Is.Empty);
        await using var db = await risk.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM market_bar_quarantine WHERE reason LIKE 'OutsideReferenceSession:%'";
        Assert.That(await command.ExecuteScalarAsync(), Is.EqualTo(1));
        command.CommandText = "SELECT COUNT(*) FROM market_bar_revisions";
        Assert.That(await command.ExecuteScalarAsync(), Is.EqualTo(2));
    }

    [Test]
    public async Task SynchronizeAsync_HistoryExceedsProviderLimit_CollectsEveryWindow()
    {
        // Arrange
        await using var risk = SqliteTestDatabase.Create("BoundedRisk");
        await using var history = SqliteTestDatabase.Create("BoundedHistory");
        var repository = await RepositoryAsync(risk.ConnectionString);
        var store = new SqliteHistoricalStore(history.ConnectionString);
        await store.InitializeAsync();
        var end = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1));
        var start = end.AddDays(-6000);
        var provider = new WindowProvider(request => Days(request.From, request.To).TakeLast(5000).Select(Bar).ToArray());
        var sync = new MarketHistorySynchronizer(repository, store, [Asset(start)], [provider], start,
            NullLogger<MarketHistorySynchronizer>.Instance);

        // Act
        await sync.SynchronizeAsync(CancellationToken.None);
        var sessions = await repository.GetSessionDatesAsync(["SPX"], start, end, CancellationToken.None);

        // Assert
        Assert.That(sessions["SPX"], Has.Count.EqualTo(6001));
        Assert.That(provider.Requests.Count, Is.GreaterThan(1));
        Assert.That(provider.Requests.Max(request => request.To.DayNumber - request.From.DayNumber), Is.LessThan(5000));
    }

    [Test]
    public async Task SynchronizeAsync_HistoricalProjectionMissing_RepairsWithoutNetwork()
    {
        // Arrange
        await using var risk = SqliteTestDatabase.Create("RepairRisk");
        await using var history = SqliteTestDatabase.Create("RepairHistory");
        var repository = await RepositoryAsync(risk.ConnectionString);
        var store = new SqliteHistoricalStore(history.ConnectionString);
        await store.InitializeAsync();
        var end = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1));
        var start = end.AddDays(-2);
        await repository.InsertMissingAsync(Days(start, end).Select(Bar).ToArray(), CancellationToken.None);
        var provider = new WindowProvider(_ => throw new HttpRequestException("Network must not be required for projection repair"));
        var sync = new MarketHistorySynchronizer(repository, store, [Asset(start)], [provider], start,
            NullLogger<MarketHistorySynchronizer>.Instance);

        // Act
        await sync.SynchronizeAsync(CancellationToken.None);
        var repaired = await store.BarsAsync("SPX", DateTimeOffset.UtcNow);

        // Assert
        Assert.That(repaired, Has.Count.EqualTo(3));
        Assert.That(provider.Requests, Is.Empty);
    }

    [Test]
    public async Task SynchronizeAsync_ReferenceClosure_QuarantinesBarAndCertifiesValidSessions()
    {
        // Arrange
        await using var risk = SqliteTestDatabase.Create("CalendarRisk");
        await using var history = SqliteTestDatabase.Create("CalendarHistory");
        var repository = await RepositoryAsync(risk.ConnectionString);
        var store = new SqliteHistoricalStore(history.ConnectionString);
        await store.InitializeAsync();
        var end = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1));
        var start = end.AddDays(-2);
        var calendar = await CalendarAsync(risk.ConnectionString, start, end, [start.AddDays(1)]);
        var quarantine = new SqliteMarketBarRejectionStore(risk.ConnectionString);
        await quarantine.InitializeAsync(CancellationToken.None);
        var provider = new WindowProvider(request => Days(request.From, request.To).Select(Bar).ToArray());
        var sync = new MarketHistorySynchronizer(repository, store, [Asset(start)], [provider], start,
            NullLogger<MarketHistorySynchronizer>.Instance, calendarStore: calendar, rejectionStore: quarantine);

        // Act
        var result = await sync.SynchronizeAsync(CancellationToken.None);
        var sessions = await repository.GetSessionDatesAsync(["SPX"], start, end, CancellationToken.None);

        // Assert
        Assert.That(sessions["SPX"], Is.EquivalentTo(new[] { start, end }));
        Assert.That(result.QuarantinedBars, Is.EqualTo(1));
        Assert.That(result.CoverageStatus, Is.EqualTo("complete"));
        await using var db = new SqliteConnection(risk.ConnectionString);
        await db.OpenAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM market_bar_quarantine WHERE reason LIKE 'OutsideReferenceSession:%'";
        Assert.That(await command.ExecuteScalarAsync(), Is.EqualTo(1));
    }

    [Test]
    public async Task SynchronizeAsync_ClosedCalendarWithoutBars_DoesNotRequestProvider()
    {
        // Arrange
        await using var risk = SqliteTestDatabase.Create("ClosedRisk");
        await using var history = SqliteTestDatabase.Create("ClosedHistory");
        var repository = await RepositoryAsync(risk.ConnectionString);
        var store = new SqliteHistoricalStore(history.ConnectionString);
        await store.InitializeAsync();
        var end = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1));
        var calendar = await CalendarAsync(risk.ConnectionString, end, end, [end]);
        var provider = new WindowProvider(_ => []);
        var sync = new MarketHistorySynchronizer(repository, store, [Asset(end)], [provider], end,
            NullLogger<MarketHistorySynchronizer>.Instance, calendarStore: calendar);

        // Act
        var result = await sync.SynchronizeAsync(CancellationToken.None);

        // Assert
        Assert.That(provider.Requests, Is.Empty);
        Assert.That(result.CoverageStatus, Is.EqualTo("complete"));
        Assert.That(result.Coverage!.Single().ExpectedSessions, Is.Zero);
    }

    [Test]
    public async Task SynchronizeAsync_SingleAssetRiskGap_RepairsWithoutDuplicatingHistory()
    {
        // Arrange
        await using var risk = SqliteTestDatabase.Create("GapRisk");
        await using var history = SqliteTestDatabase.Create("GapHistory");
        var repository = await RepositoryAsync(risk.ConnectionString);
        var store = new SqliteHistoricalStore(history.ConnectionString);
        await store.InitializeAsync();
        var end = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1));
        var start = end.AddDays(-2);
        var calendar = await CalendarAsync(risk.ConnectionString, start, end, []);
        var provider = new WindowProvider(request => Days(request.From, request.To).Select(Bar).ToArray());
        var sync = new MarketHistorySynchronizer(repository, store, [Asset(start)], [provider], start,
            NullLogger<MarketHistorySynchronizer>.Instance, calendarStore: calendar);
        await sync.SynchronizeAsync(CancellationToken.None);
        await using (var db = new SqliteConnection(risk.ConnectionString))
        {
            await db.OpenAsync();
            await using var command = db.CreateCommand();
            command.CommandText = "DELETE FROM MarketBars WHERE TimestampUtc=$timestamp";
            command.Parameters.AddWithValue("$timestamp", Bar(start.AddDays(1)).TimestampUtc.ToString("O"));
            await command.ExecuteNonQueryAsync();
        }

        // Act
        var result = await sync.SynchronizeAsync(CancellationToken.None);
        var historical = await store.BarsAsync("SPX", DateTimeOffset.UtcNow);

        // Assert
        Assert.That(result.NewlyAddedRows, Is.EqualTo(1));
        Assert.That(result.NewlyAddedHistoricalRows, Is.Zero);
        Assert.That(historical, Has.Count.EqualTo(3));
        Assert.That(result.CoverageStatus, Is.EqualTo("complete"));
        Assert.That(provider.Requests.Last().From, Is.EqualTo(start.AddDays(1)));
    }

    [Test]
    public async Task SynchronizeAsync_PreexistingOffCalendarBars_QuarantinesBothProjections()
    {
        // Arrange
        await using var risk = SqliteTestDatabase.Create("LegacyClosureRisk");
        await using var history = SqliteTestDatabase.Create("LegacyClosureHistory");
        var repository = await RepositoryAsync(risk.ConnectionString);
        var store = new SqliteHistoricalStore(history.ConnectionString);
        await store.InitializeAsync();
        var end = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1));
        var start = end.AddDays(-2);
        var bars = Days(start, end).Select(Bar).ToArray();
        await repository.InsertMissingAsync(bars, CancellationToken.None);
        await store.InsertMissingBarsAsync(bars.Select(bar => new HistoricalBar(bar.Symbol, bar.TimestampUtc, bar.Close, bar.Provider)));
        var calendar = await CalendarAsync(risk.ConnectionString, start, end, [start.AddDays(1)]);
        var quarantine = new SqliteMarketBarRejectionStore(risk.ConnectionString);
        await quarantine.InitializeAsync(CancellationToken.None);
        var provider = new WindowProvider(_ => throw new HttpRequestException("Existing valid bars are sufficient"));
        var sync = new MarketHistorySynchronizer(repository, store, [Asset(start)], [provider], start,
            NullLogger<MarketHistorySynchronizer>.Instance, calendarStore: calendar, rejectionStore: quarantine);

        // Act
        var result = await sync.SynchronizeAsync(CancellationToken.None);
        var sessions = await repository.GetSessionDatesAsync(["SPX"], start, end, CancellationToken.None);
        var historical = await store.BarsAsync("SPX", DateTimeOffset.UtcNow);

        // Assert
        Assert.That(sessions["SPX"], Is.EquivalentTo(new[] { start, end }));
        var native = await repository.ReadNativeObservationsAsync("SPX",
            new DateTimeOffset(start.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero), DateTimeOffset.UtcNow,
            "StrictObservedAsOf", CancellationToken.None);
        Assert.That(native, Has.Length.EqualTo(2));
        var revisions = await repository.ReadRevisionsAsync("SPX", DateTimeOffset.UtcNow, CancellationToken.None);
        Assert.That(revisions, Has.Length.EqualTo(2));
        Assert.That(historical, Has.Count.EqualTo(2));
        Assert.That(provider.Requests, Is.Empty);
        Assert.That(result.CoverageStatus, Is.EqualTo("complete"));
    }

    [Test]
    public async Task SynchronizeAsync_HistoricalCommitFails_RepairsAfterRestartWithoutRefetch()
    {
        // Arrange
        await using var risk = SqliteTestDatabase.Create("CommitRisk");
        await using var history = SqliteTestDatabase.Create("CommitHistory");
        var repository = await RepositoryAsync(risk.ConnectionString);
        var store = new SqliteHistoricalStore(history.ConnectionString);
        await store.InitializeAsync();
        var end = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1));
        var calendar = await CalendarAsync(risk.ConnectionString, end, end, []);
        await using var db = new SqliteConnection(history.ConnectionString);
        await db.OpenAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "CREATE TRIGGER fail_history BEFORE INSERT ON historical_bars BEGIN SELECT RAISE(ABORT,'Injected interruption'); END";
        await command.ExecuteNonQueryAsync();
        var provider = new WindowProvider(request => Days(request.From, request.To).Select(Bar).ToArray());
        var first = new MarketHistorySynchronizer(repository, store, [Asset(end)], [provider], end,
            NullLogger<MarketHistorySynchronizer>.Instance, calendarStore: calendar);

        // Act
        var interrupted = await first.SynchronizeAsync(CancellationToken.None);
        command.CommandText = "DROP TRIGGER fail_history";
        await command.ExecuteNonQueryAsync();
        var restarted = new MarketHistorySynchronizer(repository, store, [Asset(end)], [provider], end,
            NullLogger<MarketHistorySynchronizer>.Instance, calendarStore: calendar);
        var recovered = await restarted.SynchronizeAsync(CancellationToken.None);

        // Assert
        Assert.That(interrupted.CoverageStatus, Is.EqualTo("partial"));
        Assert.That(interrupted.NewlyAddedRows, Is.EqualTo(1));
        Assert.That(interrupted.NewlyAddedHistoricalRows, Is.Zero);
        Assert.That(interrupted.Coverage!.Single().ProjectionsReconciled, Is.False);
        Assert.That(recovered.CoverageStatus, Is.EqualTo("complete"));
        Assert.That(recovered.ReconciledHistoricalRows, Is.EqualTo(1));
        Assert.That(provider.Requests, Has.Count.EqualTo(1));
    }

    private static async Task<SqliteTradingCalendarStore> CalendarAsync(string connection, DateOnly start, DateOnly end, DateOnly[] closures)
    {
        var store = new SqliteTradingCalendarStore(connection);
        await store.InitializeAsync(CancellationToken.None);
        var days = Days(start, end).Select(date => closures.Contains(date)
            ? new AlgoTrader.Domain.CalendarDay(date, null, null, "Fixture closure")
            : new AlgoTrader.Domain.CalendarDay(date,
                new DateTimeOffset(date.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero),
                new DateTimeOffset(date.ToDateTime(new TimeOnly(16, 0)), TimeSpan.Zero))).ToArray();
        await store.SaveAsync(new("fixture", "US_ETF", "UTC", "Acceptance fixture", start, end, days), CancellationToken.None);
        return store;
    }

    [Test]
    public async Task SynchronizeAsync_LaterWindowFails_RestartRetainsProgress()
    {
        // Arrange
        await using var risk = SqliteTestDatabase.Create("ResumeRisk");
        await using var history = SqliteTestDatabase.Create("ResumeHistory");
        var repository = await RepositoryAsync(risk.ConnectionString);
        var store = new SqliteHistoricalStore(history.ConnectionString);
        await store.InitializeAsync();
        var end = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1));
        var start = end.AddDays(-6000);
        var failLater = true;
        var provider = new WindowProvider(request => request.From > start && failLater
            ? throw new HttpRequestException("Later window interrupted")
            : Days(request.From, request.To).Select(Bar).ToArray());
        var first = new MarketHistorySynchronizer(repository, store, [Asset(start)], [provider], start,
            NullLogger<MarketHistorySynchronizer>.Instance);
        await first.SynchronizeAsync(CancellationToken.None);
        var firstSessions = await repository.GetSessionDatesAsync(["SPX"], start, end, CancellationToken.None);
        failLater = false;
        var previousCalls = provider.Requests.Count;
        var restarted = new MarketHistorySynchronizer(repository, store, [Asset(start)], [provider], start,
            NullLogger<MarketHistorySynchronizer>.Instance);

        // Act
        await restarted.SynchronizeAsync(CancellationToken.None);
        var sessions = await repository.GetSessionDatesAsync(["SPX"], start, end, CancellationToken.None);

        // Assert
        Assert.That(firstSessions["SPX"], Has.Count.EqualTo(3650));
        Assert.That(provider.Requests[previousCalls].From, Is.GreaterThan(start.AddDays(3600)));
        Assert.That(sessions["SPX"], Has.Count.EqualTo(6001));
    }

    internal static async Task<AdoMarketBarRepository> RepositoryAsync(string connectionString)
    {
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE MarketBars(Symbol TEXT NOT NULL,TimestampUtc TEXT NOT NULL,Open REAL NOT NULL,
                High REAL NOT NULL,Low REAL NOT NULL,Close REAL NOT NULL,Volume REAL NOT NULL,
                Provider TEXT NOT NULL DEFAULT 'Unknown',PRIMARY KEY(Symbol,TimestampUtc));
            """;
        await command.ExecuteNonQueryAsync();
        return new(connectionString, NullLogger<AdoMarketBarRepository>.Instance);
    }

    internal static IEnumerable<DateOnly> Days(DateOnly start, DateOnly end) =>
        Enumerable.Range(start.DayNumber, end.DayNumber - start.DayNumber + 1).Select(DateOnly.FromDayNumber);

    internal static MarketDataAsset Asset(DateOnly start) => new("SPX", "SPY proxy", "USD", "US", "ETF",
        new Dictionary<string, string> { ["Test"] = "SPY" }, "US_ETF", start);

    internal static MarketBarInput Bar(DateOnly date) => new("SPX",
        new DateTimeOffset(date.ToDateTime(TimeOnly.MaxValue), TimeSpan.Zero), 100, 101, 99, 100, 1000, "Test");

    internal sealed class WindowProvider(Func<MarketHistoryRequest, IReadOnlyList<MarketBarInput>> load) : IMarketHistoryProvider
    {
        public string Name => "Test";
        public List<MarketHistoryRequest> Requests { get; } = [];
        public Task<IReadOnlyList<MarketBarInput>> GetDailyBarsAsync(MarketHistoryRequest request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(load(request));
        }
    }
}
