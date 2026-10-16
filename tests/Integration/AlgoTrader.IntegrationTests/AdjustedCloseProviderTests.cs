using System.Text.Json;
using AlgoTrader.MarketData;

namespace AlgoTrader.IntegrationTests;

public sealed class AdjustedCloseProviderTests
{
    [Test]
    public void ParseResponse_AdjustedWeeklySeries_SeparatesCloseFromAdjustedCloseAndVolume()
    {
        using var document = JsonDocument.Parse("""
            {"Weekly Adjusted Time Series":{"2025-01-03":{
              "1. open":"100","2. high":"102","3. low":"99","4. close":"101",
              "5. adjusted close":"50","6. volume":"5000","7. dividend amount":"1"}}}
            """);

        var bar = AlphaVantageWeeklyProvider.ParseResponse(document.RootElement, "A").Single();

        Assert.That(bar.Close, Is.EqualTo(101));
        Assert.That(bar.Volume, Is.EqualTo(5000));
        var payload = JsonSerializer.SerializeToElement(bar);
        Assert.That(payload.GetProperty("AdjustedClose").GetDouble(), Is.EqualTo(50));
        Assert.That(payload.GetProperty("AdjustedCloseBasis").GetString(), Is.EqualTo("SplitAndDividendAdjusted"));
    }

    [TestCase("0")]
    [TestCase("not-a-price")]
    public void ParseResponse_InvalidAdjustedClose_RejectsUnusableAdjustedSeries(string adjusted)
    {
        using var document = JsonDocument.Parse("""
            {"Weekly Adjusted Time Series":{"2025-01-03":{
              "1. open":"100","2. high":"102","3. low":"99","4. close":"101",
              "5. adjusted close":"ADJUSTED","6. volume":"5000"}}}
            """.Replace("ADJUSTED", adjusted));

        Assert.Throws<MarketDataProviderException>(() => AlphaVantageWeeklyProvider.ParseResponse(document.RootElement, "A"));
    }
}
