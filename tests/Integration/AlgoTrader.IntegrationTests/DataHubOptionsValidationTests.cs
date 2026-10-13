using AlgoTrader.HostV6;
using NUnit.Framework;

namespace AlgoTrader.IntegrationTests;

public sealed class DataHubOptionsValidationTests
{
    [Test]
    public void Validate_AppliesSafeDefaultsAndPreservesAssetCalendarMetadata()
    {
        var options = new DataHubOptions();
        options.Validate();

        Assert.That(options.Assets, Has.Length.EqualTo(8));
        Assert.That(options.FredSeries, Is.EqualTo(new[] { "FEDFUNDS", "CPIAUCSL", "UNRATE" }));
        Assert.That(options.FedRssFeeds.All(uri => uri.StartsWith("https://www.federalreserve.gov/feeds/", StringComparison.Ordinal)), Is.True);

        var asset = new DataHubAssetOptions
        {
            Symbol = "SPX",
            Name = "S&P 500 proxy",
            Currency = "USD",
            Region = "US",
            AssetClass = "ETF",
            TradingCalendarId = "US_EQUITY",
            HistoryAvailableFrom = new DateOnly(2000, 1, 1),
            ProviderSymbols = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["twelvedata"] = "SPY" }
        }.ToMarketDataAsset();

        Assert.That(asset.Id, Is.EqualTo("SPX"));
        Assert.That(asset.TradingCalendarId, Is.EqualTo("US_EQUITY"));
        Assert.That(asset.HistoryAvailableFrom, Is.EqualTo(new DateOnly(2000, 1, 1)));
    }

    [Test]
    public void Validate_RejectsInvalidAssetCapsAndDuplicateSymbols()
    {
        Assert.Throws<InvalidOperationException>(() => new DataHubOptions { MaxAssets = 0 }.Validate());

        var overLimit = new DataHubOptions { MaxAssets = 1, Assets = [Asset("SPX"), Asset("QQQ")] };
        Assert.Throws<InvalidOperationException>(() => overLimit.Validate());

        var duplicate = new DataHubOptions { MaxAssets = 2, Assets = [Asset("SPX"), Asset("spx")] };
        Assert.Throws<InvalidOperationException>(() => duplicate.Validate());
    }

    [Test]
    public void Validate_RejectsMissingProviderNamesAndUnsafeFederalFeeds()
    {
        Assert.Throws<InvalidOperationException>(() => new DataHubOptions
        {
            MarketDataProvider = " ",
            Assets = [Asset("SPX")]
        }.Validate());

        Assert.Throws<InvalidOperationException>(() => new DataHubOptions
        {
            FedRssFeeds = ["http://www.federalreserve.gov/feeds/press.xml"],
            Assets = [Asset("SPX")]
        }.Validate());

        Assert.Throws<InvalidOperationException>(() => new DataHubOptions
        {
            MaxFedRssItemsPerFeed = 0,
            Assets = [Asset("SPX")]
        }.Validate());

        Assert.Throws<InvalidOperationException>(() => new DataHubOptions
        {
            FedRssFeeds = ["https://www.federalreserve.gov.evil.test/feeds/press.xml"],
            Assets = [Asset("SPX")]
        }.Validate());
    }

    [Test]
    public void Validate_RequiresValidAssetFieldsAndMarketProviderMapping()
    {
        Assert.Throws<InvalidOperationException>(() => new DataHubOptions
        {
            Assets = [Asset("SPX", currency: "US")]
        }.Validate());

        Assert.Throws<InvalidOperationException>(() => new DataHubOptions
        {
            Assets = [Asset("SPX", providerSymbols: new Dictionary<string, string> { ["Alpaca"] = "SPY" })]
        }.Validate());

        Assert.Throws<InvalidOperationException>(() => new DataHubOptions
        {
            Assets = [Asset("SPX", name: "")]
        }.Validate());
    }

    [Test]
    public void Validate_RejectsMalformedMacroSeriesIdentifiers()
    {
        Assert.Throws<InvalidOperationException>(() => new DataHubOptions
        {
            FredSeries = ["CPI-INVALID"],
            Assets = [Asset("SPX")]
        }.Validate());

        Assert.Throws<InvalidOperationException>(() => new DataHubOptions
        {
            FredSeries = Enumerable.Repeat("CPIAUCSL", 31).ToArray(),
            Assets = [Asset("SPX")]
        }.Validate());
    }

    private static DataHubAssetOptions Asset(
        string symbol,
        string currency = "USD",
        string? name = null,
        Dictionary<string, string>? providerSymbols = null) => new()
    {
        Symbol = symbol,
        Name = name ?? symbol + " ETF",
        Currency = currency,
        Region = "US",
        AssetClass = "ETF",
        ProviderSymbols = providerSymbols
            ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["TwelveData"] = symbol }
    };
}
