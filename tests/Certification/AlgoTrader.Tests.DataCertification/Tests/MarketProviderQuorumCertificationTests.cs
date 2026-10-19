using System.Text.Json;
using AlgoTrader.Domain;
using AlgoTrader.HostV6;
using AlgoTrader.MarketData;

namespace AlgoTrader.Tests.DataCertification.Tests;

[TestFixture]
[Category("DataCertification")]
[Category("Offline")]
public sealed class MarketProviderQuorumCertificationTests
{
    private static readonly DateTimeOffset Session = DateTimeOffset.Parse("2020-03-12T20:00:00Z");
    private static readonly DateTimeOffset Capture = Session.AddDays(1);

    [TestCase(false)]
    [TestCase(true)]
    public void Select_RequiredIndependentProviderMissing_RejectsInsteadOfUsingPrimaryAlone(bool empty)
    {
        var rows = empty ? Array.Empty<NativeMarketObservation>() : new[] { Row("TwelveData", 248.11) };
        var asset = Asset(new(0.01, 0.0001, MinimumProviderCount: 2));

        Assert.Throws<InvalidDataException>(() => StoredMarketRevisionSelector.Select(rows, asset, Session, Capture));
    }

    [Test]
    public void Select_RequiredProviderIsKnownOnlyLater_RejectsHistoricalQuorum()
    {
        var rows = new[] { Row("TwelveData", 248.11), Row("Alpaca", 248.11) with { RecordedAtUtc = Capture.AddTicks(1) } };
        var asset = Asset(new(0.01, 0.0001, MinimumProviderCount: 2));

        Assert.Throws<InvalidDataException>(() => StoredMarketRevisionSelector.Select(rows, asset, Session, Capture));
    }

    [Test]
    public void Select_IndependentProvidersAgree_RetainsPrimaryAndExplicitQuorum()
    {
        var asset = Asset(new(0.01, 0.0001, MinimumProviderCount: 2));
        var rows = new[] { Row("Alpaca", 248.11), Row("TwelveData", 248.11) };

        var selected = StoredMarketRevisionSelector.Select(rows, asset, Session, Capture);

        Assert.That(selected.Single().Provider, Is.EqualTo("TwelveData"));
        Assert.That(JsonSerializer.Deserialize<MarketPriceReconciliationPolicy>(JsonSerializer.Serialize(asset.PriceReconciliation))?.MinimumProviderCount, Is.EqualTo(2));
    }

    [TestCase(-1)]
    [TestCase(0)]
    [TestCase(3)]
    public void Select_InvalidProviderQuorum_RejectsPolicyBeforeReadingRows(int minimum)
    {
        var asset = Asset(new(0.01, 0.0001, MinimumProviderCount: minimum));

        Assert.Throws<ArgumentException>(() => StoredMarketRevisionSelector.Select([], asset, Session, Capture));
    }

    [Test]
    public void Select_LegacyPolicyWithoutQuorum_PreservesSingleProviderAndJsonCompatibility()
    {
        var policy = new MarketPriceReconciliationPolicy(0.01, 0.0001);

        var selected = StoredMarketRevisionSelector.Select([Row("TwelveData", 248.11)], Asset(policy), Session, Capture);

        Assert.That(selected, Has.Length.EqualTo(1));
        Assert.That(JsonSerializer.Serialize(policy), Does.Not.Contain("MinimumProviderCount"));
    }

    [TestCase(100.01, true)]
    [TestCase(100.0100001, false)]
    public void Select_ExactCentBoundary_DistinguishesBinaryRoundoffFromRealExcess(double backup, bool accepted)
    {
        var rows = new[] { Row("TwelveData", 100), Row("Alpaca", backup) };
        var asset = Asset(new(0.01, 0));

        if (accepted)
        {
            Assert.That(StoredMarketRevisionSelector.Select(rows, asset, Session, Capture), Has.Length.EqualTo(1));
        }
        else
        {
            Assert.Throws<InvalidDataException>(() => StoredMarketRevisionSelector.Select(rows, asset, Session, Capture));
        }
    }

    [Test]
    public void Select_ZeroTolerance_RejectsEvenOneRepresentablePriceStep()
    {
        var rows = new[] { Row("TwelveData", 100), Row("Alpaca", Math.BitIncrement(100)) };

        Assert.Throws<InvalidDataException>(() => StoredMarketRevisionSelector.Select(rows, Asset(new(0, 0)), Session, Capture));
    }

    private static MarketDataAsset Asset(MarketPriceReconciliationPolicy policy) => new("SPY", "SPY", "USD", "US", "ETF",
        new Dictionary<string, string> { ["TwelveData"] = "SPY", ["Alpaca"] = "SPY" }, Instrument:
        new("spy", "SPY", "SPY", "USD", "ARCX", "America/New_York", "ETF", "US_EQUITY"))
    {
        PriceReconciliation = policy
    };

    private static NativeMarketObservation Row(string provider, double close) => new(provider, "SPY", provider,
        Session, Capture, close, close, close, close, 1000, "spy", "catalog", "1d", "Raw", "hash:" + provider);
}
