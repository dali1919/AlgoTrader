using System.Text.Json;
using AlgoTrader.Domain;
using AlgoTrader.HostV6;
using AlgoTrader.MarketData;

namespace AlgoTrader.Tests.DataCertification.Tests;

[TestFixture]
[Category("DataCertification")]
[Category("Offline")]
public sealed class MarketCloseConventionCertificationTests
{
    [TestCase("ConsolidatedDaily", "ExchangeEndOfDay")]
    [TestCase("PrimaryExchangeAuction", "ExchangeEndOfDay")]
    [TestCase(null, "ExchangeEndOfDay")]
    public void Select_DifferentOrMissingCloseDefinitions_RejectsEvenIdenticalPrices(string? primary, string? backup)
    {
        // Arrange
        var rows = new[] { Row("TwelveData", 100) with { CloseConvention = primary }, Row("Alpaca", 100) with { CloseConvention = backup } };

        // Act / Assert
        Assert.Throws<InvalidDataException>(() => StoredMarketRevisionSelector.Select(rows, Asset(new(0.01, 0.0001, MinimumProviderCount: 2)), Session, Capture));
    }

    [TestCase("PrimaryExchangeAuction")]
    [TestCase("ExchangeEndOfDay")]
    [TestCase("ConsolidatedDaily")]
    public void Select_SameExplicitDefinition_RetainsPrimaryAndConvention(string convention)
    {
        // Arrange
        var rows = new[] { Row("TwelveData", 100) with { CloseConvention = convention }, Row("Alpaca", 100) with { CloseConvention = convention } };

        // Act
        var selected = StoredMarketRevisionSelector.Select(rows, Asset(new(0.01, 0.0001, MinimumProviderCount: 2)), Session, Capture);

        // Assert
        Assert.That(selected.Single().CloseConvention, Is.EqualTo(convention));
    }

    [Test]
    public void Select_CertificationRequiresKnownDefinition_RejectsLegacyUnknownPair()
    {
        var policy = new MarketPriceReconciliationPolicy(0.01, 0.0001, MinimumProviderCount: 2, RequireKnownCloseConvention: true);

        Assert.Throws<InvalidDataException>(() => StoredMarketRevisionSelector.Select([Row("TwelveData", 100), Row("Alpaca", 100)], Asset(policy), Session, Capture));
    }

    [Test]
    public void Select_UnsupportedDefinition_RejectsUnreviewedLabels()
    {
        var rows = new[] { Row("TwelveData", 100) with { CloseConvention = "UnknownDefinition" }, Row("Alpaca", 100) with { CloseConvention = "UnknownDefinition" } };

        Assert.Throws<InvalidDataException>(() => StoredMarketRevisionSelector.Select(rows, Asset(new(0.01, 0.0001)), Session, Capture));
    }

    [Test]
    public void Serialize_LegacyObservation_OmitsUnsetConvention()
    {
        Assert.That(JsonSerializer.Serialize(Row("TwelveData", 100)), Does.Not.Contain("CloseConvention"));
    }

    private static readonly DateTimeOffset Session = DateTimeOffset.Parse("2020-03-12T20:00:00Z");
    private static readonly DateTimeOffset Capture = Session.AddDays(1);

    private static MarketDataAsset Asset(MarketPriceReconciliationPolicy policy) => new("SPY", "SPY", "USD", "US", "ETF",
        new Dictionary<string, string> { ["TwelveData"] = "SPY", ["Alpaca"] = "SPY" }, Instrument:
        new("spy", "SPY", "SPY", "USD", "ARCX", "America/New_York", "ETF", "US_EQUITY"))
    {
        PriceReconciliation = policy
    };

    private static NativeMarketObservation Row(string provider, double close) => new(provider, "SPY", provider,
        Session, Capture, close, close, close, close, 1000, "spy", "catalog", "1d", "Raw", "hash:" + provider);
}
