using AlgoTrader.HistoricalIntelligence;
using AlgoTrader.Infrastructure;
using AlgoTrader.MarketData;
using AlgoTrader.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace AlgoTrader.IntegrationTests;

public sealed class MarketAdjustmentPersistenceTests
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

    [TestCase("all", "SplitAndDividendAdjusted")]
    [TestCase("dividends", "DividendAdjusted")]
    [TestCase("none", "Raw")]
    [TestCase("splits", "SplitAdjusted")]
    public async Task SynchronizeAsync_StartBeforeAdapterPolicy_LoadsSupportedHistoryWithoutCertifyingEarlierScope(string adjustment, string expectedBasis)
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
            history, [asset], [new TwelveDataMarketHistoryProvider(http, "fixture", options: new(adjustment))], new(1980, 1, 1), NullLogger<MarketHistorySynchronizer>.Instance);

        // Act
        var result = await sync.SynchronizeAsync(CancellationToken.None);

        // Assert
        var revisions = await new AdoMarketBarRepository(database.ConnectionString, NullLogger<AdoMarketBarRepository>.Instance)
            .ReadRevisionsAsync("QA", DateTimeOffset.UtcNow.AddMinutes(1), CancellationToken.None);
        Assert.That(revisions.Single().Bar.Adjustment, Is.EqualTo(expectedBasis));
        Assert.That(revisions.Single().Bar.CloseConvention, Is.EqualTo("ExchangeEndOfDay"));
        var native = await new AdoMarketBarRepository(database.ConnectionString, NullLogger<AdoMarketBarRepository>.Instance)
            .ReadNativeObservationsAsync("QA", DateTimeOffset.Parse("2019-01-01T00:00:00Z"), DateTimeOffset.UtcNow.AddMinutes(1), "HistoricalReconstruction", CancellationToken.None);
        Assert.That(native.Single().CloseConvention, Is.EqualTo("ExchangeEndOfDay"));
        Assert.That(result.NewlyAddedRows, Is.EqualTo(1));
        Assert.That(starts, Has.All.GreaterThanOrEqualTo(new DateOnly(1990, 1, 1)));
        Assert.That(result.Coverage!.Single().RequestedFrom, Is.EqualTo(new DateOnly(1980, 1, 1)));
        Assert.That(result.Coverage!.Single().IsComplete, Is.False);
        Assert.That(result.Coverage!.Single().Warnings, Has.Some.Contains("request policy"));
    }

}
