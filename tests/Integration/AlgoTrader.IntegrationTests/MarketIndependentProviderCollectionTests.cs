using AlgoTrader.Domain;
using AlgoTrader.HistoricalIntelligence;
using AlgoTrader.Infrastructure;
using AlgoTrader.MarketData;
using AlgoTrader.Testing;
using Microsoft.Extensions.Logging.Abstractions;

namespace AlgoTrader.IntegrationTests;

public sealed class MarketIndependentProviderCollectionTests
{
    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public async Task SynchronizeAsync_IndependentPolicy_CollectsBothSourcesEvenAfterPrimaryCoverageIsComplete(bool primaryAlreadyStored, bool staleBackup)
    {
        // Arrange
        await using var database = SqliteTestDatabase.Create("IndependentProviderCoverage");
        await using (var connection = await database.OpenConnectionAsync())
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE MarketBars (Symbol TEXT NOT NULL, TimestampUtc TEXT NOT NULL, Open REAL NOT NULL, High REAL NOT NULL, Low REAL NOT NULL, Close REAL NOT NULL, Volume REAL NOT NULL, Provider TEXT NOT NULL, PRIMARY KEY(Symbol, TimestampUtc));";
            await command.ExecuteNonQueryAsync();
        }
        var day = new DateOnly(2024, 1, 2);
        var now = DateTimeOffset.Parse("2024-01-03T12:00:00Z");
        var clock = new EvidenceTestClock(now);
        var repository = new AdoMarketBarRepository(database.ConnectionString, NullLogger<AdoMarketBarRepository>.Instance, clock);
        var history = new SqliteHistoricalStore(database.ConnectionString);
        await history.InitializeAsync();
        var calendars = new SqliteTradingCalendarStore(database.ConnectionString);
        await calendars.InitializeAsync(CancellationToken.None);
        await calendars.SaveAsync(new("calendar", "TEST", "America/New_York", "fixture", day, day,
            [new(day, DateTimeOffset.Parse("2024-01-02T14:30:00Z"), DateTimeOffset.Parse("2024-01-02T21:00:00Z"))]), CancellationToken.None);
        var asset = new MarketDataAsset("QA", "QA", "USD", "US", "ETF", new Dictionary<string, string> { ["Primary"] = "QA", ["Backup"] = "QA" },
            "TEST", day, new("qa", "QA", "QA", "USD", "ARCX", "America/New_York", "ETF", "TEST"))
        {
            PriceReconciliation = new(0.01, 0.0001, MinimumProviderCount: 2)
        };
        var catalog = InstrumentCatalogFactory.Create([asset], day);
        var catalogs = new SqliteInstrumentCatalogStore(database.ConnectionString);
        await catalogs.InitializeAsync(CancellationToken.None);
        await catalogs.SaveAsync(catalog, CancellationToken.None);
        if (primaryAlreadyStored)
        {
            await repository.InsertMissingAsync([Bar(day, "Primary") with { SourceInstrumentId = "qa", SourceProviderSymbol = "QA", CatalogVersionId = catalog.Id }], CancellationToken.None);
        }
        if (staleBackup)
        {
            var previous = catalog with { Id = catalog.Id + ":previous" };
            await catalogs.SaveAsync(previous, CancellationToken.None);
            await repository.InsertMissingAsync([Bar(day, "Backup") with { SourceInstrumentId = "qa", SourceProviderSymbol = "QA", CatalogVersionId = previous.Id }], CancellationToken.None);
        }
        var calls = new List<string>();
        var primary = new IndependentHistoryTestProvider("Primary", calls, day);
        var backup = new IndependentHistoryTestProvider("Backup", calls, day);
        var synchronizer = new MarketHistorySynchronizer(repository, history, [asset], [primary, backup], day,
            NullLogger<MarketHistorySynchronizer>.Instance, catalog, calendars, clock: clock);

        // Act
        var result = await synchronizer.SynchronizeAsync(CancellationToken.None);
        var repeated = await synchronizer.SynchronizeAsync(CancellationToken.None);
        var native = await repository.ReadNativeObservationsAsync("QA", DateTimeOffset.Parse("2024-01-02T00:00:00Z"), now, "HistoricalReconstruction", CancellationToken.None);

        // Assert
        Assert.That(native.Where(row => row.CatalogVersionId == catalog.Id).Select(row => row.Provider), Is.EquivalentTo(new[] { "Primary", "Backup" }));
        Assert.That(native, Has.Length.EqualTo(staleBackup ? 3 : 2));
        Assert.That(result.Errors, Is.Empty);
        Assert.That(calls, Is.EqualTo(primaryAlreadyStored ? new[] { "Backup" } : new[] { "Primary", "Backup" }));
        Assert.That(result.CoverageStatus, Is.EqualTo("complete"));
        Assert.That(repeated.ProcessedBars, Is.Zero);
        Assert.That((await repository.ReadAsync("QA", DateTimeOffset.Parse("2024-01-02T00:00:00Z"), now, 10, CancellationToken.None)).Single().Provider, Is.EqualTo("Primary"));
    }

    [Test]
    public async Task SynchronizeAsync_MissingIndependentProvider_DoesNotDeclareCompleteCoverage()
    {
        // Arrange
        await using var database = SqliteTestDatabase.Create("IndependentProviderAbsent");
        await using (var connection = await database.OpenConnectionAsync())
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE MarketBars (Symbol TEXT NOT NULL, TimestampUtc TEXT NOT NULL, Open REAL NOT NULL, High REAL NOT NULL, Low REAL NOT NULL, Close REAL NOT NULL, Volume REAL NOT NULL, Provider TEXT NOT NULL, PRIMARY KEY(Symbol, TimestampUtc));";
            await command.ExecuteNonQueryAsync();
        }
        var day = new DateOnly(2024, 1, 2);
        var clock = new EvidenceTestClock(DateTimeOffset.Parse("2024-01-03T12:00:00Z"));
        var history = new SqliteHistoricalStore(database.ConnectionString);
        await history.InitializeAsync();
        var calendars = new SqliteTradingCalendarStore(database.ConnectionString);
        await calendars.InitializeAsync(CancellationToken.None);
        await calendars.SaveAsync(new("calendar", "TEST", "America/New_York", "fixture", day, day,
            [new(day, DateTimeOffset.Parse("2024-01-02T14:30:00Z"), DateTimeOffset.Parse("2024-01-02T21:00:00Z"))]), CancellationToken.None);
        var asset = new MarketDataAsset("QA", "QA", "USD", "US", "ETF", new Dictionary<string, string> { ["Primary"] = "QA", ["Backup"] = "QA" }, "TEST", day)
        {
            PriceReconciliation = new(0.01, 0.0001, MinimumProviderCount: 2)
        };
        var calls = new List<string>();
        var repository = new AdoMarketBarRepository(database.ConnectionString, NullLogger<AdoMarketBarRepository>.Instance, clock);
        var synchronizer = new MarketHistorySynchronizer(repository, history, [asset], [new IndependentHistoryTestProvider("Primary", calls, day)], day,
            NullLogger<MarketHistorySynchronizer>.Instance, calendarStore: calendars, clock: clock);

        // Act
        var result = await synchronizer.SynchronizeAsync(CancellationToken.None);

        // Assert
        Assert.That(result.CoverageStatus, Is.EqualTo("partial"));
        Assert.That(result.Coverage!.Single().Warnings, Has.Some.Contains("Independent provider"));
    }

    [Test]
    public async Task UpsertAsync_InjectedClock_RecordsTheSameCaptureTimeUsedByTheWorkflow()
    {
        // Arrange
        await using var database = SqliteTestDatabase.Create("MarketCaptureClock");
        await using (var connection = await database.OpenConnectionAsync())
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE MarketBars (Symbol TEXT NOT NULL, TimestampUtc TEXT NOT NULL, Open REAL NOT NULL, High REAL NOT NULL, Low REAL NOT NULL, Close REAL NOT NULL, Volume REAL NOT NULL, Provider TEXT NOT NULL, PRIMARY KEY(Symbol, TimestampUtc));";
            await command.ExecuteNonQueryAsync();
        }
        var now = DateTimeOffset.Parse("2024-01-03T12:00:00Z");
        var repository = new AdoMarketBarRepository(database.ConnectionString, NullLogger<AdoMarketBarRepository>.Instance, new EvidenceTestClock(now));

        // Act
        await repository.UpsertAsync([Bar(new(2024, 1, 2), "Primary")], CancellationToken.None);
        var known = await repository.ReadRevisionsAsync("QA", now, CancellationToken.None);

        // Assert
        Assert.That(known, Has.Length.EqualTo(1));
        Assert.That(known.Single().CapturedAt, Is.EqualTo(now));
        Assert.That(await repository.ReadRevisionsAsync("QA", now.AddTicks(-1), CancellationToken.None), Is.Empty);
    }

    internal static MarketBarInput Bar(DateOnly day, string provider) => new("QA", new(day.ToDateTime(TimeOnly.MaxValue), TimeSpan.Zero),
        100, 101, 99, 100, 10, provider, Adjustment: "Raw", CloseConvention: "ExchangeEndOfDay");
}
