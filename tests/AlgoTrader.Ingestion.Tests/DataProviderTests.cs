using AlgoTrader.HostV6;
using NUnit.Framework;

namespace AlgoTrader.IntegrationTests;

public sealed class DataProviderTests
{
    [Test]
    public void DefaultUniverse_ContainsConfiguredIndicesAndDiversificationProxies()
    {
        // Arrange
        var options = new DataHubOptions();

        // Act
        options.Validate();

        // Assert
        Assert.That(options.Assets
                .Where(asset => asset.AssetClass == "EquityIndex")
                .Select(asset => asset.Symbol),
            Is.EqualTo(new[] { "SPX", "NDX", "STOXX600", "NIKKEI225", "HSI" }));
        Assert.That(options.Assets
                .Where(asset => asset.AssetClass == "BondETF")
                .Select(asset => asset.Symbol),
            Is.EqualTo(new[] { "UST_SHORT", "UST_LONG" }));
        Assert.That(options.Assets
                .Where(asset => asset.AssetClass == "CommodityETF")
                .Select(asset => asset.Symbol),
            Is.EqualTo(new[] { "GOLD" }));
    }

    [Test]
    public void Validate_DuplicateStableSymbols_Throws()
    {
        // Arrange
        var options = new DataHubOptions
        {
            Assets = [Asset("SPX", "^spx"), Asset("spx", "^another")]
        };

        // Act / Assert
        Assert.That(options.Validate, Throws.TypeOf<InvalidOperationException>());
    }

    [Test]
    public void ParseDailyCsv_MapsProviderTickerToStableSymbol()
    {
        // Arrange
        const string csv = "Date,Open,High,Low,Close,Volume\n2024-01-02,100,105,99,104,1000\n";
        var availableThrough = new DateTimeOffset(2024, 1, 3, 0, 0, 0, TimeSpan.Zero);

        // Act
        var bars = StooqMarketDataProvider.ParseDailyCsv(csv, "SPX", availableThrough);

        // Assert
        Assert.That(bars, Has.Count.EqualTo(1));
        Assert.That(bars[0].Symbol, Is.EqualTo("SPX"));
        Assert.That(bars[0].Close, Is.EqualTo(104));
    }

    [Test]
    public void ParseObservations_PreservesVintageAvailabilityAndSkipsMissingValues()
    {
        // Arrange
        const string json = """
            {
              "observations": [
                {
                  "date": "2020-01-01",
                  "value": "1.2",
                  "realtime_start": "2020-02-01",
                  "realtime_end": "2020-02-28"
                },
                {
                  "date": "2020-01-01",
                  "value": "1.3",
                  "realtime_start": "2020-03-01",
                  "realtime_end": "9999-12-31"
                },
                {
                  "date": "2020-02-01",
                  "value": ".",
                  "realtime_start": "2020-03-01",
                  "realtime_end": "9999-12-31"
                }
              ]
            }
            """;

        // Act
        var observations = FredAlfredMacroDataProvider.ParseObservations(json, "CPIAUCSL");

        // Assert
        Assert.That(observations, Has.Count.EqualTo(2));
        Assert.That(observations[0].Value, Is.EqualTo(1.2));
        Assert.That(observations[0].AvailableAtUtc,
            Is.EqualTo(new DateTimeOffset(2020, 2, 2, 23, 59, 0, TimeSpan.Zero)));
        Assert.That(observations[1].Value, Is.EqualTo(1.3));
    }

    private static DataHubAssetOptions Asset(string symbol, string providerSymbol)
    {
        return new DataHubAssetOptions
        {
            Symbol = symbol,
            Name = symbol,
            Region = "Test",
            Currency = "USD",
            ProviderSymbols = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Stooq"] = providerSymbol
            }
        };
    }
}
