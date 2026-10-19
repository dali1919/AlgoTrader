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
        Assert.That(result.Errors, Has.Some.Contains("Primary: HttpRequestException"));
        Assert.That(result.Coverage!.Single().IsComplete, Is.False);
        Assert.That(result.CoverageStatus, Is.EqualTo("partial"));
        Assert.That(marketBars, Has.Count.EqualTo(1));
        Assert.That(marketBars[0].Provider, Is.EqualTo("Backup"));
        Assert.That(historicalBars, Has.Count.EqualTo(1));
        Assert.That(historicalBars[0].Provider, Is.EqualTo("Backup"));
    }

    [Test]
    public async Task SynchronizeAsync_ProviderExceptionContainsCredentials_ExportsOnlySafeFailureMetadata()
    {
        // Arrange
        const string secret = "lot4-provider-synthetic-credential";
        await using var database = SqliteTestDatabase.Create("ProviderErrorRedaction");
        await using (var connection = await database.OpenConnectionAsync())
        {
            await using var command = connection.CreateCommand();
            command.CommandText = CreateMarketBarsTableSql;
            await command.ExecuteNonQueryAsync();
        }
        var history = new SqliteHistoricalStore(database.ConnectionString);
        await history.InitializeAsync();
        var day = new DateOnly(2020, 1, 2);
        var asset = new MarketDataAsset("QA", "Synthetic", "USD", "US", "ETF",
            new Dictionary<string, string> { ["FailingProvider"] = "QA" }, "US_EQUITY", day);
        var provider = new StubHistoryProvider("FailingProvider", _ => throw new HttpRequestException("https://provider.example?apikey=" + secret));
        var logger = new Moq.Mock<Microsoft.Extensions.Logging.ILogger<MarketHistorySynchronizer>>();
        var synchronizer = new MarketHistorySynchronizer(
            new AdoMarketBarRepository(database.ConnectionString, NullLogger<AdoMarketBarRepository>.Instance),
            history, [asset], [provider], day, logger.Object);

        // Act
        var result = await synchronizer.SynchronizeAsync(CancellationToken.None);

        // Assert
        Assert.That(string.Join(";", result.Errors), Does.Not.Contain(secret));
        Assert.That(result.Errors, Has.Some.Contains("FailingProvider: HttpRequestException"));
        Assert.That(string.Join(";", logger.Invocations.SelectMany(call => call.Arguments).Select(argument => argument?.ToString())), Does.Not.Contain(secret));
        Assert.That(result.CoverageStatus, Is.Not.EqualTo("complete"));
        Assert.That(result.NewlyAddedRows, Is.Zero);
    }

    [TestCase(21)]
    [TestCase(28)]
    [TestCase(500)]
    public async Task SynchronizeAsync_LargeUniverse_SplitsProviderBatchesWithoutLosingAssets(int assetCount)
    {
        // Arrange
        await using var database = SqliteTestDatabase.Create("UniverseBatching");
        await using (var connection = await database.OpenConnectionAsync())
        {
            await using var command = connection.CreateCommand();
            command.CommandText = CreateMarketBarsTableSql;
            await command.ExecuteNonQueryAsync();
        }
        var history = new SqliteHistoricalStore(database.ConnectionString);
        await history.InitializeAsync();
        var day = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1));
        var assets = Enumerable.Range(1, assetCount).Select(index => new MarketDataAsset("QA" + index, "Synthetic", "USD", "US", "ETF",
            new Dictionary<string, string> { ["Bounded"] = "QA" + index }, "TEST", day)).ToArray();
        var provider = new StubHistoryProvider("Bounded", request =>
        {
            Assert.That(request.Assets.Count, Is.LessThanOrEqualTo(20));
            return request.Assets.Select(asset => Bar(asset.Id, day)).ToArray();
        });
        var sync = new MarketHistorySynchronizer(new AdoMarketBarRepository(database.ConnectionString, NullLogger<AdoMarketBarRepository>.Instance),
            history, assets, [provider], day, NullLogger<MarketHistorySynchronizer>.Instance);

        // Act
        var result = await sync.SynchronizeAsync(CancellationToken.None);
        var repeated = await sync.SynchronizeAsync(CancellationToken.None);

        // Assert
        Assert.That(result.NewlyAddedRows, Is.EqualTo(assetCount));
        Assert.That(result.NewlyAddedHistoricalRows, Is.EqualTo(assetCount));
        Assert.That(result.Errors, Is.Empty);
        Assert.That(repeated.NewlyAddedRows, Is.Zero);
        Assert.That(provider.CallCount, Is.EqualTo((assetCount + 19) / 20));
    }

    [Test]
    public async Task SynchronizeAsync_StartBeforeAdapterPolicy_LoadsSupportedHistoryWithoutCertifyingEarlierScope()
    {
        // Arrange
        await using var database = SqliteTestDatabase.Create("ProviderRequestFloor");
        await using (var connection = await database.OpenConnectionAsync())
        {
            await using var command = connection.CreateCommand();
            command.CommandText = CreateMarketBarsTableSql;
            await command.ExecuteNonQueryAsync();
        }
        var history = new SqliteHistoricalStore(database.ConnectionString);
        await history.InitializeAsync();
        var starts = new List<DateOnly>();
        using var http = new HttpClient(new SourceHttpResponseHandler(message =>
        {
            var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(message.RequestUri!.Query);
            var from = DateOnly.Parse(query["start_date"].ToString());
            var end = DateOnly.Parse(query["end_date"].ToString());
            starts.Add(from);
            var observed = new DateOnly(2020, 1, 2);
            var values = observed >= from && observed < end
                ? new[] { new { datetime = "2020-01-02", open = "100", high = "100", low = "100", close = "100", volume = "1" } } : [];
            return new(System.Net.HttpStatusCode.OK) { Content = new StringContent(System.Text.Json.JsonSerializer.Serialize(new { values })) };
        }));
        var asset = new MarketDataAsset("QA", "Synthetic", "USD", "US", "ETF", new Dictionary<string, string> { ["TwelveData"] = "QA" });
        var sync = new MarketHistorySynchronizer(new AdoMarketBarRepository(database.ConnectionString, NullLogger<AdoMarketBarRepository>.Instance),
            history, [asset], [new TwelveDataMarketHistoryProvider(http, "fixture")], new(1980, 1, 1), NullLogger<MarketHistorySynchronizer>.Instance);

        // Act
        var result = await sync.SynchronizeAsync(CancellationToken.None);

        // Assert
        Assert.That(result.NewlyAddedRows, Is.EqualTo(1));
        Assert.That(starts, Has.All.GreaterThanOrEqualTo(new DateOnly(1990, 1, 1)));
        Assert.That(result.Coverage!.Single().RequestedFrom, Is.EqualTo(new DateOnly(1980, 1, 1)));
        Assert.That(result.Coverage!.Single().IsComplete, Is.False);
        Assert.That(result.Coverage!.Single().Warnings, Has.Some.Contains("request policy"));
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


