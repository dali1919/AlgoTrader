using System.Net;
using AlgoTrader.MarketData;
using Microsoft.Extensions.Configuration;

namespace AlgoTrader.IntegrationTests;

public sealed class CertificationProviderConventionTests
{
    [TestCase("raw", "Raw")]
    [TestCase("split", "SplitAdjusted")]
    [TestCase("dividend", "DividendAdjusted")]
    [TestCase("all", "SplitAndDividendAdjusted")]
    public async Task GetDailyBarsAsync_ExplicitAlpacaConvention_UsesRequestedFeedAndLabelsPrices(string adjustment, string expected)
    {
        using var http = new HttpClient(new SourceHttpResponseHandler(request =>
        {
            Assert.That(request.RequestUri?.Query, Does.Contain("feed=sip"));
            Assert.That(request.RequestUri?.Query, Does.Contain("adjustment=" + adjustment));
            return new(HttpStatusCode.OK) { Content = new StringContent("""{"bars":{"SPY":[{"t":"2020-03-12T04:00:00Z","o":256,"h":266.66,"l":247.68,"c":255.24,"v":1}]}}""") };
        }));
        var provider = new AlpacaMarketHistoryProvider(http, "fixture", "fixture", options: new("sip", adjustment));

        var result = await provider.GetDailyBarsAsync(Request(), CancellationToken.None);

        Assert.That(result.Single().Adjustment, Is.EqualTo(expected));
        Assert.That(result.Single().CloseConvention, Is.EqualTo("ConsolidatedDaily"));
        Assert.That(result.Single().Close, Is.EqualTo(255.24), "Source quotes must not be silently corrected.");
    }

    [TestCase("none", "Raw")]
    [TestCase("splits", "SplitAdjusted")]
    [TestCase("dividends", "DividendAdjusted")]
    [TestCase("all", "SplitAndDividendAdjusted")]
    public async Task GetDailyBarsAsync_ExplicitTwelveDataConvention_LabelsPricesWithoutRewritingSource(string adjustment, string expected)
    {
        using var http = new HttpClient(new SourceHttpResponseHandler(request =>
        {
            Assert.That(request.RequestUri?.Query, Does.Contain("adjust=" + adjustment));
            return new(HttpStatusCode.OK) { Content = new StringContent("""{"values":[{"datetime":"2020-03-12","open":"256","high":"266.66","low":"247.68","close":"248.11","volume":"1"}]}""") };
        }));
        var provider = new TwelveDataMarketHistoryProvider(http, "fixture", options: new(adjustment));

        var result = await provider.GetDailyBarsAsync(Request(), CancellationToken.None);

        Assert.That(result.Single().Adjustment, Is.EqualTo(expected));
        Assert.That(result.Single().CloseConvention, Is.EqualTo("ExchangeEndOfDay"));
        Assert.That(result.Single().Close, Is.EqualTo(248.11));
    }

    [TestCase("AlpacaFeed")]
    [TestCase("AlpacaAdjustment")]
    [TestCase("TwelveDataAdjustment")]
    public void GetDailyBarsAsync_InvalidConvention_RejectsBeforeNetwork(string defect)
    {
        using var http = new HttpClient(new SourceHttpResponseHandler(_ => throw new AssertionException("Invalid settings must not reach the network.")));
        if (defect == "TwelveDataAdjustment")
        {
            var provider = new TwelveDataMarketHistoryProvider(http, "fixture", options: new("invalid"));
            Assert.ThrowsAsync<ArgumentException>(() => provider.GetDailyBarsAsync(Request(), CancellationToken.None));
        }
        else
        {
            var options = defect == "AlpacaFeed" ? new AlpacaMarketHistoryOptions("invalid", "raw") : new AlpacaMarketHistoryOptions("sip", "invalid");
            var provider = new AlpacaMarketHistoryProvider(http, "fixture", "fixture", options: options);
            Assert.ThrowsAsync<ArgumentException>(() => provider.GetDailyBarsAsync(Request(), CancellationToken.None));
        }
    }

    [Test]
    public void Bind_CertificationSections_PreservesExplicitFeedAndAdjustment()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["DataHub:AlpacaHistory:Feed"] = "sip",
            ["DataHub:AlpacaHistory:Adjustment"] = "raw",
            ["DataHub:TwelveDataHistory:Adjustment"] = "none"
        }).Build();

        var alpaca = configuration.GetSection("DataHub:AlpacaHistory").Get<AlpacaMarketHistoryOptions>();
        var twelve = configuration.GetSection("DataHub:TwelveDataHistory").Get<TwelveDataMarketHistoryOptions>();

        Assert.That(alpaca, Is.EqualTo(new AlpacaMarketHistoryOptions("sip", "raw")));
        Assert.That(twelve, Is.EqualTo(new TwelveDataMarketHistoryOptions("none")));
    }

    private static MarketHistoryRequest Request() => new([new("SPY", "SPY", "USD", "US", "ETF",
        new Dictionary<string, string> { ["TwelveData"] = "SPY", ["Alpaca"] = "SPY" })], new(2020, 3, 12), new(2020, 3, 12));
}
