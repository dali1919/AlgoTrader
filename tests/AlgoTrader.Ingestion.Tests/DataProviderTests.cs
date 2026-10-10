using System.Net;
using System.Text;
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
                .Where(asset => asset.AssetClass == "EquityETFProxy")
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
    public void ParseDailyJson_MapsProviderTickerToStableSymbolAndOrdersBars()
    {
        const string json = """
            {
              "Meta Data": { "2. Symbol": "SPY" },
              "Time Series (Daily)": {
                "2024-01-03": {
                  "1. open": "104", "2. high": "106", "3. low": "103",
                  "4. close": "105", "5. volume": "1200"
                },
                "2024-01-02": {
                  "1. open": "100", "2. high": "105", "3. low": "99",
                  "4. close": "104", "5. volume": "1000"
                }
              }
            }
            """;
        var availableThrough = new DateTimeOffset(2024, 1, 4, 0, 0, 0, TimeSpan.Zero);

        var bars = AlphaVantageMarketDataProvider.ParseDailyJson(json, "SPX", availableThrough);

        Assert.That(bars, Has.Count.EqualTo(2));
        Assert.That(bars[0].Symbol, Is.EqualTo("SPX"));
        Assert.That(bars[0].Close, Is.EqualTo(104));
        Assert.That(bars[1].TimestampUtc, Is.GreaterThan(bars[0].TimestampUtc));
    }

    [Test]
    public void ParseDailyJson_ReportsProviderRateLimitResponse()
    {
        const string json = """{"Note":"API call frequency is limited."}""";

        Assert.That(
            () => AlphaVantageMarketDataProvider.ParseDailyJson(json, "SPX", DateTimeOffset.UtcNow),
            Throws.TypeOf<InvalidDataException>().With.Message.Contains("frequency is limited"));
    }

    [Test]
    public async Task GetDailyBarsAsync_RequestsCompactDailySeriesAndMapsStableSymbol()
    {
        var handler = new CapturingHandler("""{"Time Series (Daily)":{"2024-01-02":{"1. open":"100","2. high":"105","3. low":"99","4. close":"104","5. volume":"1000"}}}""");
        using var client = new HttpClient(handler);
        var provider = new AlphaVantageMarketDataProvider(client, "test-key");

        var bars = await provider.GetDailyBarsAsync("SPX", "SPY", CancellationToken.None);

        Assert.That(handler.RequestUri!.Host, Is.EqualTo("www.alphavantage.co"));
        Assert.That(handler.RequestUri.Query, Does.Contain("function=TIME_SERIES_DAILY"));
        Assert.That(handler.RequestUri.Query, Does.Contain("symbol=SPY"));
        Assert.That(handler.RequestUri.Query, Does.Contain("outputsize=compact"));
        Assert.That(bars.Single().Symbol, Is.EqualTo("SPX"));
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

    private sealed class CapturingHandler(string json) : HttpMessageHandler
    {
        public Uri? RequestUri { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestUri = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        }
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
                ["AlphaVantage"] = providerSymbol
            }
        };
    }
}
