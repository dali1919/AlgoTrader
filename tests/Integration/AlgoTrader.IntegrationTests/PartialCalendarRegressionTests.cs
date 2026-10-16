using AlgoTrader.Domain;
using AlgoTrader.HistoricalIntelligence;
using AlgoTrader.Infrastructure;
using AlgoTrader.MarketData;
using AlgoTrader.Testing;
using Microsoft.Extensions.Logging.Abstractions;

namespace AlgoTrader.IntegrationTests;

public sealed class PartialCalendarRegressionTests
{
    [TestCase(-2, 0, 1)]
    [TestCase(0, 2, 1)]
    [TestCase(-2, 2, 1)]
    [TestCase(-5, -3, 0)]
    [TestCase(3, 5, 0)]
    public async Task SynchronizeAsync_PartialCalendar_RejectsKnownHolidayAndPreservesUnknownDays(int before, int after, int expectedRejections)
    {
        // Arrange
        await using var risk = SqliteTestDatabase.Create($"PartialRisk/{Guid.NewGuid():N}");
        await using var history = SqliteTestDatabase.Create($"PartialHistory/{Guid.NewGuid():N}");
        var holiday = new DateOnly(2025, 12, 25);
        var start = holiday.AddDays(before);
        var end = holiday.AddDays(after);
        var repository = await MarketAcceptanceTests.RepositoryAsync(risk.ConnectionString);
        var historical = new SqliteHistoricalStore(history.ConnectionString);
        await historical.InitializeAsync();
        var calendar = new SqliteTradingCalendarStore(risk.ConnectionString);
        await calendar.InitializeAsync(CancellationToken.None);
        await calendar.SaveAsync(new("partial", "US_ETF", "UTC", "Independent closed-day fixture", holiday, holiday,
            [new CalendarDay(holiday, null, null, "Christmas")]), CancellationToken.None);
        var quarantine = new SqliteMarketBarRejectionStore(risk.ConnectionString);
        await quarantine.InitializeAsync(CancellationToken.None);
        var provider = new MarketAcceptanceTests.WindowProvider(request =>
            MarketAcceptanceTests.Days(request.From, request.To).Select(MarketAcceptanceTests.Bar).ToArray());
        var sync = new MarketHistorySynchronizer(repository, historical, [MarketAcceptanceTests.Asset(start)], [provider], start,
            NullLogger<MarketHistorySynchronizer>.Instance, calendarStore: calendar, rejectionStore: quarantine,
            clock: new EvidenceTestClock(new DateTimeOffset(end.AddDays(1).ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero)));

        // Act
        var result = await sync.SynchronizeAsync(CancellationToken.None);
        var actual = (await repository.GetSessionDatesAsync(["SPX"], start, end, CancellationToken.None))["SPX"];

        // Assert
        Assert.That(result.QuarantinedBars, Is.EqualTo(expectedRejections));
        Assert.That(actual, Is.EquivalentTo(MarketAcceptanceTests.Days(start, end).Where(day => day != holiday)));
        Assert.That(result.CoverageStatus, Is.EqualTo("partial"));
        Assert.That(result.Coverage!.Single().MissingSessions, Is.Empty, "Unknown days must not become verified missing sessions.");
    }

    [TestCase(-5, -3, 0)]
    [TestCase(-2, 0, 1)]
    [TestCase(0, 2, 1)]
    [TestCase(-2, 2, 1)]
    [TestCase(3, 5, 0)]
    public async Task GetIntersectingAsync_BoundedWindow_ReturnsOnlyIntersectingVersionsAfterRestart(int before, int after, int expected)
    {
        // Arrange
        await using var risk = SqliteTestDatabase.Create($"IntersectingCalendar/{Guid.NewGuid():N}");
        var holiday = new DateOnly(2025, 12, 25);
        var store = new SqliteTradingCalendarStore(risk.ConnectionString);
        await store.InitializeAsync(CancellationToken.None);
        await store.SaveAsync(new("one-day", "US_ETF", "UTC", "Fixture", holiday, holiday,
            [new CalendarDay(holiday, null, null, "Christmas")]), CancellationToken.None);
        var restarted = new SqliteTradingCalendarStore(risk.ConnectionString);

        // Act
        var found = await restarted.GetIntersectingAsync("us_etf", holiday.AddDays(before), holiday.AddDays(after), CancellationToken.None);

        // Assert
        Assert.That(found, Has.Count.EqualTo(expected));
        Assert.ThrowsAsync<ArgumentException>(() => restarted.GetIntersectingAsync("US_ETF", holiday.AddDays(1), holiday, CancellationToken.None));
    }

    [Test]
    public void Evaluate_PartialReference_FindsKnownGapWithoutInventingUnknownSessions()
    {
        // Arrange
        var start = new DateOnly(2025, 12, 23);
        var knownOpen = start.AddDays(1);
        var knownHoliday = start.AddDays(2);
        var assets = new[] { MarketAcceptanceTests.Asset(start) };
        var observed = new Dictionary<string, HashSet<DateOnly>> { ["SPX"] = [start, knownHoliday, start.AddDays(3)] };
        var boundaries = new Dictionary<string, MarketBarCoverage> { ["SPX"] = new("SPX", start, start.AddDays(3)) };

        // Act
        var result = MarketCoverageEvaluator.Evaluate(assets, observed, boundaries, start, start.AddDays(3),
            new Dictionary<string, HashSet<DateOnly>> { ["US_ETF"] = [knownOpen] },
            new Dictionary<string, HashSet<DateOnly>> { ["US_ETF"] = [knownOpen, knownHoliday] }).Single();

        // Assert
        Assert.That(result.MissingSessions, Is.EqualTo(new[] { knownOpen }));
        Assert.That(result.UnexpectedSessions, Is.EqualTo(new[] { knownHoliday }));
        Assert.That(result.ReferenceCalendarComplete, Is.False);
        Assert.That(result.IsComplete, Is.False);
        Assert.That(result.CoverageBasis, Is.EqualTo("partial-reference-calendar"));
        Assert.That(result.Warnings, Has.Some.Contains("unverified"));
    }

    [Test]
    public async Task SynchronizeAsync_OverlappingVersionsWithNewerClosure_UsesLatestDays()
    {
        // Arrange
        await using var risk = SqliteTestDatabase.Create($"CalendarUnionRisk/{Guid.NewGuid():N}");
        await using var history = SqliteTestDatabase.Create($"CalendarUnionHistory/{Guid.NewGuid():N}");
        var start = new DateOnly(2025, 12, 24);
        var end = start.AddDays(2);
        var repository = await MarketAcceptanceTests.RepositoryAsync(risk.ConnectionString);
        var historical = new SqliteHistoricalStore(history.ConnectionString);
        await historical.InitializeAsync();
        var calendar = new SqliteTradingCalendarStore(risk.ConnectionString);
        await calendar.InitializeAsync(CancellationToken.None);
        CalendarDay Open(DateOnly day) => new(day, new(day.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero),
            new(day.ToDateTime(new TimeOnly(17, 0)), TimeSpan.Zero));
        await calendar.SaveAsync(new("a-old", "US_ETF", "UTC", "Old fixture", start, end,
            MarketAcceptanceTests.Days(start, end).Select(Open).ToArray()), CancellationToken.None);
        await calendar.SaveAsync(new("z-correction", "US_ETF", "UTC", "New fixture", start.AddDays(1), start.AddDays(1),
            [new CalendarDay(start.AddDays(1), null, null, "Christmas")]), CancellationToken.None);
        var quarantine = new SqliteMarketBarRejectionStore(risk.ConnectionString);
        await quarantine.InitializeAsync(CancellationToken.None);
        var provider = new MarketAcceptanceTests.WindowProvider(request => MarketAcceptanceTests.Days(request.From, request.To)
            .Select(MarketAcceptanceTests.Bar).ToArray());
        var sync = new MarketHistorySynchronizer(repository, historical, [MarketAcceptanceTests.Asset(start)], [provider], start,
            NullLogger<MarketHistorySynchronizer>.Instance, calendarStore: calendar, rejectionStore: quarantine,
            clock: new EvidenceTestClock(new DateTimeOffset(end.AddDays(1).ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero)));

        // Act
        var result = await sync.SynchronizeAsync(CancellationToken.None);
        var replay = await sync.SynchronizeAsync(CancellationToken.None);

        // Assert
        Assert.That(result.QuarantinedBars, Is.EqualTo(1));
        Assert.That(result.Coverage!.Single().IsComplete, Is.True);
        Assert.That(replay.NewlyAddedRows, Is.Zero);
        Assert.That(provider.Requests, Has.Count.EqualTo(1));
        Assert.That(await historical.BarsAsync("SPX", DateTimeOffset.UtcNow), Has.Count.EqualTo(2));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task SynchronizeAsync_MultipleReferenceWindows_CertifiesOnlyAContiguousUnion(bool leaveGap)
    {
        // Arrange
        await using var risk = SqliteTestDatabase.Create($"CalendarWindowsRisk/{Guid.NewGuid():N}");
        await using var history = SqliteTestDatabase.Create($"CalendarWindowsHistory/{Guid.NewGuid():N}");
        var start = new DateOnly(2025, 12, 22);
        var end = start.AddDays(2);
        var repository = await MarketAcceptanceTests.RepositoryAsync(risk.ConnectionString);
        var historical = new SqliteHistoricalStore(history.ConnectionString);
        await historical.InitializeAsync();
        var calendar = new SqliteTradingCalendarStore(risk.ConnectionString);
        await calendar.InitializeAsync(CancellationToken.None);
        CalendarDay Open(DateOnly day) => new(day, new(day.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero),
            new(day.ToDateTime(new TimeOnly(17, 0)), TimeSpan.Zero));
        var firstEnd = leaveGap ? start : start.AddDays(1);
        await calendar.SaveAsync(new("first", "US_ETF", "UTC", "Fixture", start, firstEnd,
            MarketAcceptanceTests.Days(start, firstEnd).Select(Open).ToArray()), CancellationToken.None);
        await calendar.SaveAsync(new("last", "US_ETF", "UTC", "Fixture", end, end, [Open(end)]), CancellationToken.None);
        var provider = new MarketAcceptanceTests.WindowProvider(request =>
            MarketAcceptanceTests.Days(request.From, request.To).Select(MarketAcceptanceTests.Bar).ToArray());
        var sync = new MarketHistorySynchronizer(repository, historical, [MarketAcceptanceTests.Asset(start)], [provider], start,
            NullLogger<MarketHistorySynchronizer>.Instance, calendarStore: calendar,
            clock: new EvidenceTestClock(new DateTimeOffset(end.AddDays(1).ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero)));

        // Act
        var result = await sync.SynchronizeAsync(CancellationToken.None);

        // Assert
        Assert.That(result.Coverage!.Single().ReferenceCalendarComplete, Is.EqualTo(!leaveGap));
        Assert.That(result.Coverage!.Single().IsComplete, Is.EqualTo(!leaveGap));
        Assert.That(result.Coverage!.Single().MissingSessions, Is.Empty);
        Assert.That(await historical.BarsAsync("SPX", DateTimeOffset.UtcNow), Has.Count.EqualTo(3));
        Assert.That(result.QuarantinedBars, Is.Zero, "Unknown dates between windows must remain usable but unverified.");
    }

    [Test]
    public async Task SynchronizeAsync_PartialCalendarReplay_DoesNotFetchVerifiedCompleteDays()
    {
        // Arrange
        await using var risk = SqliteTestDatabase.Create($"ReplayPartialRisk/{Guid.NewGuid():N}");
        await using var history = SqliteTestDatabase.Create($"ReplayPartialHistory/{Guid.NewGuid():N}");
        var holiday = new DateOnly(2025, 12, 25);
        var first = holiday.AddDays(-2);
        var start = holiday.AddDays(-10);
        var end = holiday.AddDays(1);
        var repository = await MarketAcceptanceTests.RepositoryAsync(risk.ConnectionString);
        var historical = new SqliteHistoricalStore(history.ConnectionString);
        await historical.InitializeAsync();
        var calendar = new SqliteTradingCalendarStore(risk.ConnectionString);
        await calendar.InitializeAsync(CancellationToken.None);
        await calendar.SaveAsync(new("replay-partial", "US_ETF", "UTC", "Independent fixture", first, holiday,
            MarketAcceptanceTests.Days(first, holiday).Select(day => day == holiday
                ? new CalendarDay(day, null, null, "Christmas")
                : new CalendarDay(day, new(day.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero),
                    new(day.ToDateTime(new TimeOnly(17, 0)), TimeSpan.Zero))).ToArray()), CancellationToken.None);
        var probes = new SqliteMarketHistoryProbeStore(risk.ConnectionString);
        await probes.InitializeAsync(CancellationToken.None);
        var provider = new MarketAcceptanceTests.WindowProvider(request =>
            MarketAcceptanceTests.Days(request.From, request.To).Where(day => day >= first && day < holiday)
                .Select(MarketAcceptanceTests.Bar).ToArray());
        var sync = new MarketHistorySynchronizer(repository, historical, [MarketAcceptanceTests.Asset(start)], [provider], start,
            NullLogger<MarketHistorySynchronizer>.Instance, calendarStore: calendar, probeStore: probes,
            clock: new EvidenceTestClock(new DateTimeOffset(end.AddDays(1).ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero)));
        var initial = await sync.SynchronizeAsync(CancellationToken.None);
        await using (var db = await risk.OpenConnectionAsync())
        {
            await using var command = db.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM market_history_probes";
            Assert.That(Convert.ToInt32(await command.ExecuteScalarAsync()), Is.EqualTo(1),
                System.Text.Json.JsonSerializer.Serialize(initial));
        }
        var initialRequests = provider.Requests.Count;

        // Act
        var replay = await sync.SynchronizeAsync(CancellationToken.None);
        var repeated = provider.Requests.Skip(initialRequests).ToArray();

        // Assert
        Assert.That(replay.NewlyAddedRows, Is.Zero);
        Assert.That(repeated, Is.Not.Empty, "The unverified tail must still be searched.");
        Assert.That(repeated.All(request => request.From > holiday), Is.True,
            "Verified complete sessions and closures must not be requested again while the empty prefix TTL is active. "
                + System.Text.Json.JsonSerializer.Serialize(new { repeated, replay.Coverage }));
        Assert.That(replay.Coverage!.Single().IsComplete, Is.False);
    }

    [Test]
    public async Task SynchronizeAsync_RetainedPartialCalendar_RestartQuarantinesBothProjections()
    {
        // Arrange
        await using var risk = SqliteTestDatabase.Create($"RetainedPartialRisk/{Guid.NewGuid():N}");
        await using var history = SqliteTestDatabase.Create($"RetainedPartialHistory/{Guid.NewGuid():N}");
        var holiday = new DateOnly(2025, 12, 25);
        var repository = await MarketAcceptanceTests.RepositoryAsync(risk.ConnectionString);
        var historical = new SqliteHistoricalStore(history.ConnectionString);
        await historical.InitializeAsync();
        var bars = new[] { MarketAcceptanceTests.Bar(holiday.AddDays(-1)), MarketAcceptanceTests.Bar(holiday) };
        await repository.InsertMissingAsync(bars, CancellationToken.None);
        await historical.InsertMissingBarsAsync(bars.Select(bar => new HistoricalBar(bar.Symbol, bar.TimestampUtc, bar.Close, bar.Provider)));
        var calendar = new SqliteTradingCalendarStore(risk.ConnectionString);
        await calendar.InitializeAsync(CancellationToken.None);
        await calendar.SaveAsync(new("retained-partial", "US_ETF", "UTC", "Closed fixture", holiday, holiday,
            [new CalendarDay(holiday, null, null, "Christmas")]), CancellationToken.None);
        var quarantine = new SqliteMarketBarRejectionStore(risk.ConnectionString);
        await quarantine.InitializeAsync(CancellationToken.None);
        var sync = new MarketHistorySynchronizer(repository, historical, [MarketAcceptanceTests.Asset(holiday.AddDays(-1))], [], holiday.AddDays(-1),
            NullLogger<MarketHistorySynchronizer>.Instance, calendarStore: calendar, rejectionStore: quarantine,
            clock: new EvidenceTestClock(new(2025, 12, 26, 12, 0, 0, TimeSpan.Zero)));

        // Act
        var result = await sync.SynchronizeAsync(CancellationToken.None);
        var replay = await sync.SynchronizeAsync(CancellationToken.None);

        // Assert
        Assert.That(result.QuarantinedBars, Is.EqualTo(1));
        Assert.That(replay.QuarantinedBars, Is.Zero);
        Assert.That(await historical.BarsAsync("SPX", DateTimeOffset.UtcNow), Has.Count.EqualTo(1));
    }
}
