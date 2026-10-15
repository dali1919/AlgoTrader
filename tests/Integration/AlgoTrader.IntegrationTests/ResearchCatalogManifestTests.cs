using System.Text.Json;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.MarketData;
using AlgoTrader.Testing;
using Microsoft.Extensions.Logging.Abstractions;

namespace AlgoTrader.IntegrationTests;

public sealed class ResearchCatalogManifestTests
{
    [Test]
    public async Task RunAsync_CatalogChangeChangesInputHashAndKeepsEarlierPersistedManifest()
    {
        await using var database = SqliteTestDatabase.Create(nameof(ResearchCatalogManifestTests));
        using var http = new HttpClient();
        await new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance).InitializeAsync(CancellationToken.None);
        var archive = new ResearchArchive(database.ConnectionString);
        await archive.InitializeAsync(CancellationToken.None);
        var asset = new MarketDataAsset("INDEX", "Research exposure", "USD", "US", "Index",
            new Dictionary<string, string> { ["Provider"] = "ETF" }, "TEST");
        var catalog = InstrumentCatalogFactory.Create([asset], new(2020, 1, 1));
        var options = new DataHubOptions { MaxAssets = 1 };
        var repository = new AdoMarketBarRepository(database.ConnectionString, NullLogger<AdoMarketBarRepository>.Instance);
        var prices = Enumerable.Range(0, 30).Select(index => new AlgoTrader.Prediction.MarketObservation("INDEX",
            new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero).AddDays(index), 100 + index)).ToArray();
        var request = new DiscoveryTrainRequest(prices, prices[^1].At);

        var firstRunner = new DiscoveryOrchestrator(archive, new SqliteDiscoveryRunStore(database.ConnectionString), options, repository, [asset], catalog);
        var first = await firstRunner.RunAsync(request, CancellationToken.None);
        var revisedCatalog = catalog with { Id = "catalog-revised" };
        var second = await new DiscoveryOrchestrator(archive, new SqliteDiscoveryRunStore(database.ConnectionString), options, repository, [asset], revisedCatalog)
            .RunAsync(request, CancellationToken.None);
        using var report = JsonDocument.Parse((await firstRunner.GetReportAsync(first.RunId, CancellationToken.None))!);
        var inputs = report.RootElement.GetProperty("Inputs");

        Assert.That(inputs.TryGetProperty("Catalog", out var archivedCatalog), Is.True);
        Assert.That(archivedCatalog.GetProperty("Id").GetString(), Is.EqualTo(catalog.Id));
        Assert.That(first.InputHash, Is.Not.EqualTo(second.InputHash));
    }
}
