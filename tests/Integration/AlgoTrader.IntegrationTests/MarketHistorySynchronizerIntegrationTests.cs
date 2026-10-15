using AlgoTrader.HistoricalIntelligence;
using AlgoTrader.Infrastructure;
using AlgoTrader.MarketData;
using AlgoTrader.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace AlgoTrader.IntegrationTests;

public sealed class MarketHistorySynchronizerIntegrationTests
{
    private const string CreateMarketBarsTableSql = """
        CREATE TABLE MarketBars (
            Symbol TEXT NOT NULL,
            TimestampUtc TEXT NOT NULL,
            Open REAL NOT NULL,
            High REAL NOT NULL,
            Low REAL NOT NULL,
            Close REAL NOT NULL,
            Volume REAL NOT NULL,
            Provider TEXT NOT NULL DEFAULT 'Unknown',
            PRIMARY KEY (Symbol, TimestampUtc)
        );
        """;

    [Test]
    public async Task SynchronizeAsync_UsesFallbackProviderAndPersistsBothSqliteStores()
    {
        await using var database = SqliteTestDatabase.Create("ProviderFallbackWorkflow");
        await using (var connection = new SqliteConnection(database.ConnectionString))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = CreateMarketBarsTableSql;
            await command.ExecuteNonQueryAsync();
        }

        var historyStore = new SqliteHistoricalStore(database.ConnectionString);
        await historyStore.InitializeAsync();
        var targetDate = DateOnly.FromDateTime(DateTime.UtcNow.Date.AddDays(-1));
        var asset = new MarketDataAsset(
            "SPX",
            "S&P 500 proxy",
            "USD",
            "US",
            "ETF",
            new Dictionary<string, string> { ["Primary"] = "SPY", ["Backup"] = "SPY" },
            "US_EQUITY",
            targetDate);
        var primary = new StubHistoryProvider("Primary", _ => throw new HttpRequestException("temporary outage"));
        var backup = new StubHistoryProvider("Backup", _ => [Bar("SPX", targetDate)]);
        var repository = new AdoMarketBarRepository(
            database.ConnectionString,
            NullLogger<AdoMarketBarRepository>.Instance);
        var synchronizer = new MarketHistorySynchronizer(
            repository,
            historyStore,
            [asset],
            [primary, backup],
            targetDate,
            NullLogger<MarketHistorySynchronizer>.Instance);

        var result = await synchronizer.SynchronizeAsync(CancellationToken.None);
        var marketBars = await repository.ReadAsync(
            "SPX",
            new DateTimeOffset(targetDate.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
            new DateTimeOffset(targetDate.ToDateTime(TimeOnly.MaxValue), TimeSpan.Zero),
            10,
            CancellationToken.None);
        var historicalBars = await historyStore.BarsAsync(
            "SPX",
            new DateTimeOffset(targetDate.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
            CancellationToken.None);

        Assert.That(primary.CallCount, Is.EqualTo(1));
        Assert.That(backup.CallCount, Is.EqualTo(1));
        Assert.That(result.ProcessedBars, Is.EqualTo(1));
        Assert.That(result.NewlyAddedRows, Is.EqualTo(1));
        Assert.That(result.NewlyAddedHistoricalRows, Is.EqualTo(1));
        Assert.That(result.ProvidersUsed, Is.EqualTo(new[] { "Backup" }));
        Assert.That(result.Errors, Has.Some.Contains("Primary: temporary outage"));
        Assert.That(result.Coverage!.Single().IsComplete, Is.False);
        Assert.That(result.CoverageStatus, Is.EqualTo("partial"));
        Assert.That(marketBars, Has.Count.EqualTo(1));
        Assert.That(marketBars[0].Provider, Is.EqualTo("Backup"));
        Assert.That(historicalBars, Has.Count.EqualTo(1));
        Assert.That(historicalBars[0].Provider, Is.EqualTo("Backup"));
    }

    private static MarketBarInput Bar(string symbol, DateOnly date)
    {
        var timestamp = new DateTimeOffset(date.ToDateTime(new TimeOnly(23, 0)), TimeSpan.Zero);
        return new MarketBarInput(symbol, timestamp, 100, 101, 99, 100, 1000);
    }

    private sealed class StubHistoryProvider(
        string name,
        Func<MarketHistoryRequest, IReadOnlyList<MarketBarInput>> load) : IMarketHistoryProvider
    {
        public string Name => name;
        public int CallCount { get; private set; }

        public Task<IReadOnlyList<MarketBarInput>> GetDailyBarsAsync(
            MarketHistoryRequest request,
            CancellationToken cancellationToken)
        {
            CallCount++;
            return Task.FromResult(load(request));
        }
    }
}

