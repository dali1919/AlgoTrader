using AlgoTrader.HostV6;
using AlgoTrader.Domain;
using AlgoTrader.Host.Controllers;
using Microsoft.AspNetCore.Mvc;
using AlgoTrader.Infrastructure;
using AlgoTrader.MarketData;
using AlgoTrader.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using System.Text.Json;

namespace AlgoTrader.IntegrationTests;

public sealed class StoredDiscoveryValidationIntegrationTests
{
    [Test]
    public async Task RunFromStoredDataAsync_LowercaseConfiguredIdentityMatchesNormalizedSqliteSymbols()
    {
        await using var database = SqliteTestDatabase.Create("StoredDiscoveryIdentityCase");
        await using (var db = new TradingDbContext(new DbContextOptionsBuilder<TradingDbContext>().UseSqlite(database.ConnectionString).Options))
        {
            await DatabaseBootstrap.InitializeAsync(db, CancellationToken.None);
        }

        using var http = new HttpClient();
        await new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance)
            .InitializeAsync(CancellationToken.None);
        var archive = new ResearchArchive(database.ConnectionString);
        await archive.InitializeAsync(CancellationToken.None);
        var start = new DateOnly(2025, 1, 6);
        var repository = new AdoMarketBarRepository(database.ConnectionString, NullLogger<AdoMarketBarRepository>.Instance);
        var days = Enumerable.Range(0, 4).Select(offset =>
        {
            var day = start.AddDays(offset);
            return new CalendarDay(day, new DateTimeOffset(day.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero),
                new DateTimeOffset(day.ToDateTime(new TimeOnly(17, 0)), TimeSpan.Zero));
        }).ToArray();
        await repository.UpsertAsync(days.Take(3).Select(day => new MarketBarInput("index", day.CloseUtc!.Value,
            100, 100, 100, 100, 1000, "Fixture")).ToArray(), CancellationToken.None);
        var calendars = new SqliteTradingCalendarStore(database.ConnectionString);
        await calendars.InitializeAsync(CancellationToken.None);
        await calendars.SaveAsync(new TradingCalendarSnapshot("lowercase-fixture", "TEST", "UTC", "Independent fixture",
            start, start.AddDays(3), days), CancellationToken.None);
        var asset = new MarketDataAsset("index", "Research exposure", "USD", "US", "ETF", new Dictionary<string, string>(), "TEST");
        var runner = new DiscoveryOrchestrator(archive, new SqliteDiscoveryRunStore(database.ConnectionString), new DataHubOptions { MaxAssets = 1 },
            repository, [asset], calendarStore: calendars);

        var result = await new DiscoveryController(runner).RunFromStoredDataAsync(new StoredDiscoveryTrainRequest(
            ["INDEX"], start, new DateTimeOffset(start.AddDays(3).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
            MarketTemporalMode: "HistoricalReconstruction"), CancellationToken.None);

        Assert.That(result, Is.TypeOf<OkObjectResult>());
        Assert.That(((DiscoveryTrainResponse)((OkObjectResult)result).Value!).MarketCoverage!.Single().IsComplete, Is.True);
    }

    [Test]
    public async Task RunFromStoredDataAsync_ExplicitExploratoryOptInPersistsUnverifiableCoverage()
    {
        await using var database = SqliteTestDatabase.Create("ExploratoryDiscoveryCoverage");
        var dbOptions = new DbContextOptionsBuilder<TradingDbContext>()
            .UseSqlite(database.ConnectionString)
            .Options;
        await using (var db = new TradingDbContext(dbOptions))
        {
            await DatabaseBootstrap.InitializeAsync(db, CancellationToken.None);
        }

        var cutoff = DateTimeOffset.UtcNow.AddMinutes(-1);
        var symbol = "SPX";
        var observedAt = new DateTimeOffset(
            DateOnly.FromDateTime(cutoff.UtcDateTime).AddDays(-2).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
            TimeSpan.Zero);
        var repository = new AdoMarketBarRepository(
            database.ConnectionString,
            NullLogger<AdoMarketBarRepository>.Instance);
        await repository.InsertMissingAsync(
            [new MarketBarInput(symbol, observedAt, 100, 100, 100, 100, 1000, "IntegrationFixture")],
            CancellationToken.None);

        var adapters = new HistoricalDocumentAdapters(new HttpClient(), new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance);
        await adapters.InitializeAsync(CancellationToken.None);
        var archive = new ResearchArchive(database.ConnectionString);
        await archive.InitializeAsync(CancellationToken.None);
        var asset = new MarketDataAsset(
            symbol, "S&P 500 proxy", "USD", "US", "ETF", new Dictionary<string, string>(), "US_ETF");
        var runner = new DiscoveryOrchestrator(
            archive,
            new SqliteDiscoveryRunStore(database.ConnectionString),
            new DataHubOptions { MaxAssets = 1 },
            repository,
            [asset]);

        var action = await new DiscoveryController(runner).RunFromStoredDataAsync(
            new StoredDiscoveryTrainRequest(
                [symbol],
                DateOnly.FromDateTime(cutoff.UtcDateTime).AddDays(-10),
                cutoff,
                AllowIncompleteCoverage: true, MarketTemporalMode: "HistoricalReconstruction"),
            CancellationToken.None);

        Assert.That(action, Is.TypeOf<OkObjectResult>());
        var result = (DiscoveryTrainResponse)((OkObjectResult)action).Value!;
        Assert.That(result.MarketCoverage!.Single().HasReferenceCalendar, Is.False);
        Assert.That(result.Warnings, Does.Contain(
            "No peer symbol shares this calendar; internal missing sessions cannot be verified."));
        Assert.That(await runner.GetReportAsync(result.RunId, CancellationToken.None), Is.Not.Null);
        var controller = new DiscoveryController(runner);
        Assert.That(
            await controller.GetReportAsync(result.RunId, CancellationToken.None),
            Is.TypeOf<ContentResult>());
        Assert.That(
            await controller.GetReportAsync("missing-run", CancellationToken.None),
            Is.TypeOf<NotFoundResult>());
    }

    [Test]
    public async Task RunFromStoredDataAsync_MapsInvalidRequestToBadRequest()
    {
        var runner = new DiscoveryOrchestrator(
            new ResearchArchive("Data Source=:memory:"),
            new SqliteDiscoveryRunStore("Data Source=:memory:"),
            new DataHubOptions(),
            new AdoMarketBarRepository("Data Source=:memory:", NullLogger<AdoMarketBarRepository>.Instance),
            Array.Empty<MarketDataAsset>());
        var cutoff = DateTimeOffset.UtcNow.AddMinutes(-1);

        var action = await new DiscoveryController(runner).RunFromStoredDataAsync(
            new StoredDiscoveryTrainRequest([], DateOnly.FromDateTime(cutoff.UtcDateTime).AddDays(-2), cutoff),
            CancellationToken.None);

        Assert.That(action, Is.TypeOf<BadRequestObjectResult>());
    }

    [Test]
    public async Task RunFromStoredDataAsync_RejectsUnverifiableCoverageUnlessExplicitlyAllowed()
    {
        await using var database = SqliteTestDatabase.Create("UnverifiableDiscoveryCoverage");
        var dbOptions = new DbContextOptionsBuilder<TradingDbContext>()
            .UseSqlite(database.ConnectionString)
            .Options;
        await using (var db = new TradingDbContext(dbOptions))
        {
            await DatabaseBootstrap.InitializeAsync(db, CancellationToken.None);
        }

        var asset = new MarketDataAsset(
            "SPX",
            "S&P 500 proxy",
            "USD",
            "US",
            "ETF",
            new Dictionary<string, string>(),
            "US_ETF");
        var runner = new DiscoveryOrchestrator(
            new ResearchArchive(database.ConnectionString),
            new SqliteDiscoveryRunStore(database.ConnectionString),
            new DataHubOptions { MaxAssets = 1 },
            new AdoMarketBarRepository(database.ConnectionString, NullLogger<AdoMarketBarRepository>.Instance),
            new[] { asset });
        var cutoff = DateTimeOffset.UtcNow.AddMinutes(-1);
        var action = await new DiscoveryController(runner).RunFromStoredDataAsync(
            new StoredDiscoveryTrainRequest(
                ["SPX"],
                DateOnly.FromDateTime(cutoff.UtcDateTime).AddDays(-10),
                cutoff),
            CancellationToken.None);

        Assert.That(action, Is.TypeOf<UnprocessableEntityObjectResult>());
    }

    [Test]
    public async Task RunFromStoredDataAsync_ReadsSqliteInputsAndPersistsReproducibleValidation()
    {
        await using var database = SqliteTestDatabase.Create("StoredDiscoveryValidation");
        var options = new DbContextOptionsBuilder<TradingDbContext>()
            .UseSqlite(database.ConnectionString)
            .Options;
        await using (var db = new TradingDbContext(options))
        {
            await DatabaseBootstrap.InitializeAsync(db, CancellationToken.None);
        }

        // Keep the cutoff before the fixture's current-day close: the bars stop yesterday.
        var cutoff = new DateTimeOffset(2025, 1, 1, 12, 0, 0, TimeSpan.Zero);
        var start = DateOnly.FromDateTime(cutoff.UtcDateTime).AddDays(-180);
        var sessions = Enumerable.Range(0, 180)
            .Select(start.AddDays)
            .Where(date => date.DayOfWeek is not DayOfWeek.Saturday and not DayOfWeek.Sunday)
            .Select(date => date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc))
            .ToArray();
        var symbols = new[] { "SPX", "NDX" };
        var repository = new AdoMarketBarRepository(
            database.ConnectionString,
            NullLogger<AdoMarketBarRepository>.Instance);
        var bars = symbols.SelectMany((symbol, symbolIndex) =>
            sessions.Select((session, index) =>
            {
                var close = 100 + symbolIndex * 20 + index * 0.15 + (index % 13 == 0 ? -3 : 0);
                return new MarketBarInput(
                    symbol,
                    new DateTimeOffset(session),
                    close,
                    close,
                    close,
                    close,
                    1000,
                    "IntegrationFixture");
            })).ToArray();
        await repository.InsertMissingAsync(bars, CancellationToken.None);

        var adapters = new HistoricalDocumentAdapters(new HttpClient(), new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance);
        await adapters.InitializeAsync(CancellationToken.None);
        var archive = new ResearchArchive(database.ConnectionString);
        await archive.InitializeAsync(CancellationToken.None);
        var collectedAt = cutoff.AddMinutes(-5);
        await archive.SaveAsync(
            new DocumentSnapshot(
                "validation-doc-001",
                "https://example.org/markets",
                "A policy announcement changed market expectations and investor sentiment.",
                "Example Research",
                collectedAt.AddDays(-1),
                collectedAt,
                collectedAt,
                "live-collection",
                symbols),
            CancellationToken.None);

        var assets = symbols.Select(symbol =>
            new MarketDataAsset(symbol, symbol, "USD", "US", "ETF", new Dictionary<string, string>(), "US_ETF"))
            .ToArray();
        var universe = new DataHubOptions { MaxAssets = 2 };
        var calendarStore = new SqliteTradingCalendarStore(database.ConnectionString);
        await calendarStore.InitializeAsync(CancellationToken.None);
        var calendarEnd = DateOnly.FromDateTime(cutoff.UtcDateTime);
        var days = Enumerable.Range(0, calendarEnd.DayNumber - start.DayNumber + 1).Select(offset =>
        {
            var day = start.AddDays(offset);
            return day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday
                ? new CalendarDay(day, null, null, "Fixture weekend")
                : new CalendarDay(day, new DateTimeOffset(day.ToDateTime(new TimeOnly(0, 0)), TimeSpan.Zero),
                    new DateTimeOffset(day.ToDateTime(new TimeOnly(17, 0)), TimeSpan.Zero));
        }).ToArray();
        await calendarStore.SaveAsync(new TradingCalendarSnapshot("fixture-calendar", "US_ETF", "UTC",
            "Independent integration fixture schedule", start, calendarEnd, days), CancellationToken.None);
        var runner = new DiscoveryOrchestrator(
            archive,
            new SqliteDiscoveryRunStore(database.ConnectionString),
            universe,
            repository,
            assets,
            calendarStore: calendarStore);

        var action = await new DiscoveryController(runner).RunFromStoredDataAsync(
            new StoredDiscoveryTrainRequest(symbols, DateOnly.FromDateTime(sessions[0]), cutoff, MarketTemporalMode: "HistoricalReconstruction"),
            CancellationToken.None);
        Assert.That(action, Is.TypeOf<OkObjectResult>());
        var result = (DiscoveryTrainResponse)((OkObjectResult)action).Value!;
        var persisted = await runner.GetReportAsync(result.RunId, CancellationToken.None);

        Assert.That(result.Documents, Is.EqualTo(1));
        Assert.That(result.InputHash, Is.Not.Null.And.Not.Empty);
        Assert.That(result.MarketCoverage, Is.Not.Null);
        var marketCoverage = result.MarketCoverage!;
        Assert.That(marketCoverage, Has.Length.EqualTo(2));
        Assert.That(marketCoverage.All(item => item.IsComplete), Is.True);
        Assert.That(persisted, Is.Not.Null);
        using var report = JsonDocument.Parse(persisted!);
        Assert.That(report.RootElement.GetProperty("InputHash").GetString(), Is.EqualTo(result.InputHash));
        Assert.That(report.RootElement.GetProperty("MarketCoverage").GetArrayLength(), Is.EqualTo(2));
        Assert.That(report.RootElement.GetProperty("Inputs").GetProperty("Market").GetArrayLength(), Is.EqualTo(bars.Length));
        Assert.That(report.RootElement.GetProperty("CalendarVersionIds")[0].GetString(), Is.EqualTo("fixture-calendar"));
    }
}
