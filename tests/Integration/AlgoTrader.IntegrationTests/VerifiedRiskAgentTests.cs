using System.Text.Json;
using Microsoft.Extensions.Configuration;
using AlgoTrader.Domain;
using AlgoTrader.Infrastructure;
using AlgoTrader.Risk;
using AlgoTrader.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace AlgoTrader.IntegrationTests;

public sealed class VerifiedRiskAgentTests
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task RunAsync_ExactFrozenPrices_PersistsReproducibleResultsAndFeaturesAcrossRestart(bool constant)
    {
        await using var database = SqliteTestDatabase.Create(nameof(VerifiedRiskAgentTests));
        await using var trading = new TradingDbContext(new DbContextOptionsBuilder<TradingDbContext>().UseSqlite(database.ConnectionString).Options);
        await DatabaseBootstrap.InitializeAsync(trading, CancellationToken.None);
        var start = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var catalog = new SqliteInstrumentCatalogStore(database.ConnectionString);
        await catalog.InitializeAsync(CancellationToken.None);
        await catalog.SaveAsync(new("catalog", [new("instrument", "SPY", "SPY fund", "USD", "US", "UTC", "ETF", "US_ETF")],
            [new("SPY", "SPY research asset")], [new("instrument", "Provider", "SPY", new(2020, 1, 1))],
            [new("SPY", "instrument", false, null, new(2020, 1, 1))], [new("default", "SPY", new(2020, 1, 1))]), CancellationToken.None);
        var repository = new AdoMarketBarRepository(database.ConnectionString, NullLogger<AdoMarketBarRepository>.Instance);
        var prices = constant ? new[] { 100d, 100d, 100d, 100d } : new[] { 100d, 110d, 99d, 108.9d };
        await repository.UpsertAsync(prices.Select((price, index) => new MarketBarInput("SPY", start.AddDays(index), price, price, price, price, 1, "Provider", "instrument", "SPY", "catalog", "Raw")).ToArray(), CancellationToken.None);
        var rows = await new SqliteMarketObservationReader(database.ConnectionString).ReadObservationsAsync("SPY", start, DateTimeOffset.UtcNow, "StrictObservedAsOf", CancellationToken.None);
        var snapshots = new SqliteInputSnapshotStore(database.ConnectionString);
        await snapshots.InitializeAsync(CancellationToken.None);
        var contracts = new SqliteAgentContractStore(database.ConnectionString);
        var features = new SqliteRiskFeatureStore(database.ConnectionString);
        await features.InitializeAsync(CancellationToken.None);
        var options = new RiskCalculationOptions(3);
        var context = new AnalysisContext("risk-workflow", DateTimeOffset.UtcNow, 5, "days", "StrictObservedAsOf", "native-source-v1", ["SPY"],
            rows.Select(row => new AnalysisDataReference("market", row.VersionId, row.ContentHash, row.AvailableAtUtc)).ToArray(), RiskCalculator.Version,
            AlgoTrader.DocumentProcessing.ContentFingerprint.ComputeSha256Hex(JsonSerializer.Serialize(options)));
        var agent = new VerifiedRiskAgent(new SqliteNativeSourceVersionReader(database.ConnectionString), snapshots, contracts, options, features);

        var enabled = new Microsoft.Extensions.Configuration.ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["Agents:Risk:Enabled"] = "true" }).Build();
        var controller = new AlgoTrader.Host.Controllers.RiskAgentController(agent, enabled);
        Assert.That(controller.Configuration(), Is.TypeOf<Microsoft.AspNetCore.Mvc.OkObjectResult>());
        var response = await controller.RunAsync(context, CancellationToken.None);
        Assert.That(response, Is.TypeOf<Microsoft.AspNetCore.Mvc.OkObjectResult>());
        var result = (RiskResult)((Microsoft.AspNetCore.Mvc.OkObjectResult)response).Value!;
        using var httpPayload = JsonDocument.Parse(JsonSerializer.Serialize(result));
        Assert.That(httpPayload.RootElement.TryGetProperty("Analysis", out var deliveredAnalysis), Is.True,
            "The HTTP result must expose the reviewable typed analysis and its evidence.");
        Assert.That(deliveredAnalysis.ValueKind, Is.EqualTo(JsonValueKind.Object));
        var persisted = await contracts.GetResultAsync("Risk:" + context.RequestKey, CancellationToken.None);

        Assert.That(result.HasPortfolio, Is.False);
        Assert.That(result.Metrics.Single(x => x.Name == "SPY.price-stress").Value, Is.EqualTo(-0.2));
        Assert.That(persisted, Is.Not.Null);
        Assert.That(deliveredAnalysis.GetRawText(), Is.EqualTo(persisted!.PayloadJson));
        Assert.That(persisted!.Status, Is.EqualTo(constant ? "partial" : "complete"));
        if (constant)
        {
            Assert.That(persisted.Reasons, Does.Contain("constant-series:SPY"));
        }
        Assert.That(persisted.Context.Inputs.Select(x => x.VersionId), Is.EquivalentTo(rows.Select(x => x.VersionId)));
        Assert.That(await new SqliteRiskFeatureStore(database.ConnectionString).ReadAsync(persisted.Id, CancellationToken.None), Is.EqualTo(persisted.PayloadJson));
        await repository.UpsertAsync([new("SPY", start.AddDays(3), 90, 90, 90, 90, 1, "Provider", "instrument", "SPY", "catalog", "Raw")], CancellationToken.None);
        var replay = await new VerifiedRiskAgent(new SqliteNativeSourceVersionReader(database.ConnectionString), new SqliteInputSnapshotStore(database.ConnectionString), new SqliteAgentContractStore(database.ConnectionString), options, features).RunAsync(context, CancellationToken.None);
        Assert.That(JsonSerializer.Serialize(replay), Is.EqualTo(JsonSerializer.Serialize(result)));
        Assert.That(await controller.RunAsync(context with { RequestKey = "wrong-risk-config", ConfigurationHash = new string('B', 64) }, CancellationToken.None),
            Is.TypeOf<Microsoft.AspNetCore.Mvc.UnprocessableEntityObjectResult>());
        Assert.That(await controller.RunAsync(context with { Horizon = context.Horizon + 1 }, CancellationToken.None),
            Is.TypeOf<Microsoft.AspNetCore.Mvc.ConflictObjectResult>());
        Assert.ThrowsAsync<ArgumentException>(() => agent.RunAsync(context with { RequestKey = "wrong-risk-version", AlgorithmVersion = "latest" }, CancellationToken.None));
    }

    [Test]
    public async Task SaveAsync_RiskFeatureIdentity_RejectsChangedFeatures()
    {
        await using var database = SqliteTestDatabase.Create(nameof(VerifiedRiskAgentTests));
        var snapshots = new SqliteInputSnapshotStore(database.ConnectionString);
        await snapshots.InitializeAsync(CancellationToken.None);
        var contracts = new SqliteAgentContractStore(database.ConnectionString);
        await contracts.SaveContextAsync(new("snapshot", DateTimeOffset.UtcNow, 5, "days", "StrictObservedAsOf", "test-v1", ["SPY"], [], "test-v1", new string('A', 64)), CancellationToken.None);
        var store = new SqliteRiskFeatureStore(database.ConnectionString);
        await store.InitializeAsync(CancellationToken.None);

        await store.SaveAsync("feature", "snapshot", "{\"variance\":1}", CancellationToken.None);

        Assert.That(await new SqliteRiskFeatureStore(database.ConnectionString).ReadAsync("feature", CancellationToken.None), Is.EqualTo("{\"variance\":1}"));
        await store.SaveAsync("feature", "snapshot", "{\"variance\":1}", CancellationToken.None);
        Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveAsync("feature", "snapshot", "{\"variance\":2}", CancellationToken.None));
    }
}
