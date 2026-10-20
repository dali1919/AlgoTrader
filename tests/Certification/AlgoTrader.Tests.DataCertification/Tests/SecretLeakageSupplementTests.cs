using System.Text.Json;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.MarketData;
using AlgoTrader.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace AlgoTrader.Tests.DataCertification.Tests;

[TestFixture]
[Category("DataCertification")]
[Category("QuantSupplement")]
[Category("Offline")]
public sealed class SecretLeakageSupplementTests
{
    [TestCase("query-key", "?api_key=")]
    [TestCase("bearer", "Authorization: Bearer ")]
    [TestCase("inner-exception", "X-Api-Key: ")]
    [Property("Requirement", "DBR-110")]
    public async Task SynchronizeAsync_GdeltAndFedFailures_ExcludeSyntheticSecretsFromReportsAndLogsAsync(string scenario, string prefix)
    {
        // Arrange: real stores; only failing remote boundaries are substituted.
        var secret = "synthetic-quant-supplement-" + scenario;
        await using var database = SqliteTestDatabase.Create(nameof(SecretLeakageSupplementTests));
        await using (var context = new TradingDbContext(new DbContextOptionsBuilder<TradingDbContext>()
            .UseSqlite(database.ConnectionString).Options))
        {
            await DatabaseBootstrap.InitializeAsync(context, CancellationToken.None);
        }
        var historical = new SqliteHistoricalStore(database.ConnectionString);
        await historical.InitializeAsync();
        var market = new MarketHistorySynchronizer(new AdoMarketBarRepository(database.ConnectionString,
            NullLogger<AdoMarketBarRepository>.Instance), historical, [], [], new(2020, 1, 1),
            NullLogger<MarketHistorySynchronizer>.Instance);
        using var http = new HttpClient(new SupplementHttpHandler(_ => throw new HttpRequestException(
            prefix + secret, new InvalidOperationException("inner " + secret))));
        var logger = new SupplementRecordingLogger<ExternalDataHub>();
        var hub = new ExternalDataHub(http, new DataHubOptions { NewsQueries = ["policy rates"] },
            [new SupplementMacroProvider()], market, new SupplementFedSynchronizer(secret), logger,
            new SqliteDataHubStore(database.ConnectionString, database.ConnectionString));
        await hub.InitializeAsync(CancellationToken.None);

        // Act
        var report = await hub.SynchronizeAsync(CancellationToken.None);
        var exported = JsonSerializer.Serialize(report);

        // Assert
        Assert.That(report.Errors, Has.Length.EqualTo(2));
        Assert.That(exported, Does.Not.Contain(secret));
        Assert.That(string.Join("\n", logger.Entries), Does.Not.Contain(secret));
        Assert.That(exported, Does.Contain("HttpRequestException"));
        Assert.That(exported, Does.Contain("GDELT"));
        Assert.That(exported, Does.Contain("Fed RSS"));
    }
}
