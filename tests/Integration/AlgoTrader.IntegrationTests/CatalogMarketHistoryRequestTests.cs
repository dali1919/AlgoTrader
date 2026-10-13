using AlgoTrader.Domain;
using AlgoTrader.MarketData;

namespace AlgoTrader.IntegrationTests;

public sealed class CatalogMarketHistoryRequestTests
{
    private static readonly DateOnly Start = new(2020, 1, 1);
    private static readonly DateOnly Switch = new(2025, 1, 1);

    [Test]
    public void Create_RenamedProviderSymbolSplitsHistoryInsteadOfUsingCurrentTickerForPastDates()
    {
        var catalog = Snapshot();

        var requests = CatalogMarketHistoryRequests.Create(catalog, [Asset()], "Provider", Switch.AddDays(-1), Switch.AddDays(1));

        Assert.That(requests.Count, Is.EqualTo(2));
        Assert.That(requests[0].From, Is.EqualTo(Switch.AddDays(-1)));
        Assert.That(requests[0].To, Is.EqualTo(Switch.AddDays(-1)));
        Assert.That(requests[0].Assets[0].ProviderSymbols["Provider"], Is.EqualTo("OLD"));
        Assert.That(requests[1].From, Is.EqualTo(Switch));
        Assert.That(requests[1].Assets[0].ProviderSymbols["Provider"], Is.EqualTo("NEW"));
        Assert.That(requests[0].Assets[0].Instrument!.Id, Is.EqualTo(requests[1].Assets[0].Instrument!.Id));
    }

    [Test]
    public void Create_PeriodBeforeUniverseEntryIsNotSilentlyBackfilled()
    {
        var catalog = Snapshot() with { Memberships = [new("default", "INDEX", Switch)] };

        var requests = CatalogMarketHistoryRequests.Create(catalog, [Asset()], "Provider", Switch.AddDays(-1), Switch);

        Assert.That(requests.Count, Is.EqualTo(1));
        Assert.That(requests[0].From, Is.EqualTo(Switch));
        Assert.That(CatalogMarketHistoryRequests.Create(catalog, [Asset()], "Missing", Switch, Switch), Is.Empty);
    }

    [Test]
    public void Create_InvalidWindowAndBindingGapRejectsAmbiguousImport()
    {
        Assert.Throws<ArgumentException>(() => CatalogMarketHistoryRequests.Create(Snapshot(), [Asset()], "Provider", Switch, Start));
        var catalog = Snapshot() with { Bindings = [Snapshot().Bindings[0] with { ValidTo = Switch }] };

        Assert.Throws<InvalidOperationException>(() => CatalogMarketHistoryRequests.Create(catalog, [Asset()], "Provider", Switch, Switch));
    }

    private static MarketDataAsset Asset() => new("INDEX", "Research exposure", "USD", "US", "Index",
        new Dictionary<string, string> { ["Provider"] = "NEW" }, "TEST");

    private static InstrumentCatalogSnapshot Snapshot() => new("catalog-dated",
        [new("stable", "ETF", "Observed ETF", "USD", "US_LISTED", "UTC", "ETF", "TEST")],
        [new("INDEX", "Research exposure")],
        [new("stable", "Provider", "OLD", Start, Switch), new("stable", "Provider", "NEW", Switch)],
        [new("INDEX", "stable", true, "Research approximation", Start)], [new("default", "INDEX", Start)]);
}
