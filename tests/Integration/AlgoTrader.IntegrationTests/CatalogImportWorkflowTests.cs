using AlgoTrader.Domain;
using AlgoTrader.Infrastructure;
using AlgoTrader.MarketData;
using AlgoTrader.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace AlgoTrader.IntegrationTests;

public sealed class CatalogImportWorkflowTests
{
    [Test]
    public async Task SynchronizeAsync_DatedSymbolsPersistStableInstrumentLineageAndReplayWithoutNewObservations()
    {
        await using var database = SqliteTestDatabase.Create(nameof(CatalogImportWorkflowTests));
        await using (var db = new TradingDbContext(new DbContextOptionsBuilder<TradingDbContext>().UseSqlite(database.ConnectionString).Options))
        {
            await DatabaseBootstrap.InitializeAsync(db, CancellationToken.None);
        }

        var end = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1);
        var start = end.AddDays(-2);
        var change = end.AddDays(-1);
        var instrument = new InstrumentDefinition("stable", "ETF", "Observed ETF", "USD", "US_LISTED", "UTC", "ETF", "TEST");
        var asset = new MarketDataAsset("INDEX", "Research exposure", "USD", "US", "Index",
            new Dictionary<string, string> { ["Provider"] = "NEW" }, "TEST", Instrument: instrument,
            IsProxy: true, ProxyRationale: "Research approximation",
            EffectiveProviderMappings: [new("stable", "Provider", "OLD", start, change), new("stable", "Provider", "NEW", change)]);
        var catalog = InstrumentCatalogFactory.Create([asset], start);
        var catalogStore = new SqliteInstrumentCatalogStore(database.ConnectionString);
        await catalogStore.InitializeAsync(CancellationToken.None);
        await catalogStore.SaveAsync(catalog, CancellationToken.None);
        var history = new SqliteHistoricalStore(database.ConnectionString);
        await history.InitializeAsync();
        var provider = new RecordingProvider();
        var repository = new AdoMarketBarRepository(database.ConnectionString, NullLogger<AdoMarketBarRepository>.Instance);
        var synchronizer = new MarketHistorySynchronizer(repository, history, [asset], [provider], start,
            NullLogger<MarketHistorySynchronizer>.Instance, catalog);

        var imported = await synchronizer.SynchronizeAsync(CancellationToken.None);
        var replay = await synchronizer.SynchronizeAsync(CancellationToken.None);
        var observations = await repository.ReadRevisionsAsync("INDEX", DateTimeOffset.UtcNow, CancellationToken.None);

        Assert.That(imported.Errors, Is.Empty);
        Assert.That(imported.NewlyAddedRows, Is.EqualTo(3));
        Assert.That(replay.NewlyAddedRows, Is.Zero);
        Assert.That(provider.Symbols, Is.EqualTo(new[] { "OLD", "NEW" }));
        Assert.That(observations, Has.Length.EqualTo(3));
        Assert.That(observations.All(item => item.Bar.SourceInstrumentId == "stable" && item.Bar.CatalogVersionId == catalog.Id), Is.True);
        Assert.That(observations.Select(item => item.Bar.SourceProviderSymbol), Is.EqualTo(new[] { "OLD", "NEW", "NEW" }));
    }

    private sealed class RecordingProvider : IMarketHistoryProvider
    {
        public string Name => "Provider";
        public List<string> Symbols { get; } = [];

        public Task<IReadOnlyList<MarketBarInput>> GetDailyBarsAsync(MarketHistoryRequest request, CancellationToken cancellationToken)
        {
            Symbols.Add(request.Assets.Single().ProviderSymbols[Name]);
            IReadOnlyList<MarketBarInput> bars = Enumerable.Range(0, request.To.DayNumber - request.From.DayNumber + 1)
                .Select(offset => new MarketBarInput("INDEX", new DateTimeOffset(request.From.AddDays(offset)
                    .ToDateTime(new TimeOnly(23, 0)), TimeSpan.Zero), 100, 100, 100, 100, 1000)).ToArray();
            return Task.FromResult(bars);
        }
    }
}
