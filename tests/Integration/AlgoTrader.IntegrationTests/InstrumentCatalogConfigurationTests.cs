using AlgoTrader.Domain;
using AlgoTrader.HostV6;
using AlgoTrader.MarketData;

namespace AlgoTrader.IntegrationTests;

public sealed class InstrumentCatalogConfigurationTests
{
    private static readonly DateOnly Start = new(2020, 1, 1);

    [Test]
    public void ToMarketDataAsset_ExplicitInstrumentRetainsIdentityProxyAndEffectiveMappings()
    {
        var instrument = new InstrumentDefinition("stable-id", "ETF", "Observed ETF", "USD", "US_LISTED", "UTC", "ETF", "US_ETF");
        var options = new DataHubAssetOptions
        {
            Symbol = "INDEX", Name = "Research exposure", Currency = "USD", AssetClass = "Index",
            TradingCalendarId = "US_ETF", Instrument = instrument, IsProxy = true,
            ProxyRationale = "Research approximation", CatalogValidFrom = Start,
            ProviderSymbols = new() { ["Provider"] = "ETF" },
            EffectiveProviderMappings = [new("stable-id", "Provider", "OLD", Start, new(2025, 1, 1)), new("stable-id", "Provider", "NEW", new(2025, 1, 1))]
        };

        var asset = options.ToMarketDataAsset();

        Assert.That(asset.Instrument, Is.EqualTo(instrument));
        Assert.That(asset.IsProxy, Is.True);
        Assert.That(asset.ProxyRationale, Is.EqualTo("Research approximation"));
        Assert.That(asset.EffectiveProviderMappings, Has.Length.EqualTo(2));
        Assert.That(asset.CatalogValidFrom, Is.EqualTo(Start));
    }

    [Test]
    public void Create_ReorderedAssetsKeepVersionIdWhileProviderChangeCreatesNewSnapshot()
    {
        var options = new DataHubOptions();
        options.ApplyDefaults();
        var assets = options.Assets.Select(item => item.ToMarketDataAsset()).ToArray();

        var first = InstrumentCatalogFactory.Create(assets, Start);
        var reordered = InstrumentCatalogFactory.Create(assets.Reverse().ToArray(), Start);
        var changed = assets.ToArray();
        changed[0] = changed[0] with { ProviderSymbols = new Dictionary<string, string> { ["Provider"] = "OTHER" }, EffectiveProviderMappings = null };
        var revised = InstrumentCatalogFactory.Create(changed, Start);

        Assert.That(reordered.Id, Is.EqualTo(first.Id));
        Assert.That(revised.Id, Is.Not.EqualTo(first.Id));
        Assert.That(first.Instruments, Has.Length.EqualTo(8));
        Assert.That(first.Bindings.All(item => item.IsProxy && !string.IsNullOrWhiteSpace(item.Rationale)), Is.True);
        Assert.That(InstrumentCatalog.Resolve(first, "NIKKEI225", "TwelveData", Start).Instrument.Symbol, Is.EqualTo("EWJ"));
        Assert.That(InstrumentCatalog.Resolve(first, "NIKKEI225", "TwelveData", Start).ResearchAssetId, Is.EqualTo("NIKKEI225"));
    }

    [Test]
    public void Create_ConflictingStableIdentityRejectsConfigurationBeforePersistence()
    {
        var instrument = new InstrumentDefinition("stable", "ETF", "ETF", "USD", "US_LISTED", "UTC", "ETF", "US_ETF");
        var first = new MarketDataAsset("A", "A", "USD", "US", "ETF", new Dictionary<string, string> { ["Provider"] = "ETF" },
            "US_ETF", Instrument: instrument);
        var conflicting = first with { Id = "B", Instrument = instrument with { Currency = "EUR" } };

        Assert.Throws<ArgumentException>(() => InstrumentCatalogFactory.Create([first, conflicting], Start));
    }

    [Test]
    public void Create_LegacyConfigurationIsExplicitlyUnverifiedRatherThanClaimedAsAnIndex()
    {
        var legacy = new MarketDataAsset("INDEX", "Old configured exposure", "USD", "US", "Index",
            new Dictionary<string, string> { ["Provider"] = "ETF" }, "US_ETF");

        var snapshot = InstrumentCatalogFactory.Create([legacy], Start);
        var resolved = InstrumentCatalog.Resolve(snapshot, "INDEX", "Provider", Start);

        Assert.That(resolved.Instrument.Id, Is.EqualTo("legacy:INDEX"));
        Assert.That(resolved.IsProxy, Is.True);
        Assert.That(resolved.Rationale, Does.Contain("unverified"));
    }
}
