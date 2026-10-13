using AlgoTrader.HostV6;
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

        var cutoff = DateTimeOffset.UtcNow.AddMinutes(-1);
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

        var adapters = new HistoricalDocumentAdapters(
            new HttpClient(),
            database.ConnectionString,
            NullLogger<HistoricalDocumentAdapters>.Instance);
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
        var runner = new DiscoveryOrchestrator(
            archive,
            database.ConnectionString,
            universe,
            repository,
            assets);

        var result = await runner.RunFromStoredDataAsync(
            new StoredDiscoveryTrainRequest(symbols, DateOnly.FromDateTime(sessions[0]), cutoff),
            CancellationToken.None);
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
    }
}
