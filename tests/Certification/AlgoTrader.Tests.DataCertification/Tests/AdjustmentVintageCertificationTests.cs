using System.Text.Json;
using System.Text.Json.Nodes;
using AlgoTrader.Domain;
using AlgoTrader.HostV6;
using AlgoTrader.MarketData;

namespace AlgoTrader.Tests.DataCertification.Tests;

[TestFixture]
[Category("DataCertification")]
[Category("Offline")]
public sealed class AdjustmentVintageCertificationTests
{
    private static readonly DateTimeOffset Cutoff = DateTimeOffset.Parse("2020-06-03T00:00:00Z");

    [TestCase("missing")]
    [TestCase("future-publication")]
    [TestCase("future-capture")]
    [TestCase("invalid-hash")]
    [TestCase("capture-before-publication")]
    public void Select_AdjustedQuoteWithoutEligibleFactorVintage_Rejects(string defect)
    {
        var row = Row(defect);

        Assert.Throws<InvalidDataException>(() => StoredMarketRevisionSelector.Select([row], Asset(true), Cutoff, Cutoff));
    }

    [Test]
    public void Select_EligibleFactorVintage_RetainsSourceIdentity()
    {
        var row = Row("valid");

        var selected = StoredMarketRevisionSelector.Select([row], Asset(true), Cutoff, Cutoff);

        Assert.That(JsonSerializer.Serialize(selected[0]), Does.Contain("factor-v1"));
    }

    [Test]
    public void Select_RawPricePolicy_DoesNotUseFutureAdjustmentEvidence()
    {
        var row = Row("future-publication");

        var selected = StoredMarketRevisionSelector.Select([row], Asset(false), Cutoff, Cutoff);

        Assert.That(selected.Single().Close, Is.EqualTo(100));
    }

    private static NativeMarketObservation Row(string defect)
    {
        var row = new NativeMarketObservation("revision", "asset", "Primary", Cutoff.AddDays(-2), Cutoff.AddDays(-1),
            100, 100, 100, 100, 1, "issuer", "catalog", "1d", "Raw", "hash", "ISSUER", 50, "SplitAdjusted");
        var json = JsonNode.Parse(JsonSerializer.Serialize(row))!;
        if (defect != "missing")
        {
            json["AdjustmentVintage"] = JsonSerializer.SerializeToNode(new
            {
                VersionId = "factor-v1",
                PublishedAtUtc = defect == "future-publication" ? Cutoff.AddDays(1) : Cutoff.AddDays(-2),
                CapturedAtUtc = defect == "future-capture" ? Cutoff.AddDays(1)
                    : defect == "capture-before-publication" ? Cutoff.AddDays(-3) : Cutoff.AddDays(-1),
                ContentSha256 = defect == "invalid-hash" ? "not-a-hash" : new string('a', 64)
            });
        }
        return json.Deserialize<NativeMarketObservation>()!;
    }

    private static MarketDataAsset Asset(bool adjusted) => new("asset", "Issuer", "USD", "US", "Equity",
        new Dictionary<string, string> { ["Primary"] = "ISSUER" }, "NYSE", Instrument:
        new("issuer", "ISSUER", "Issuer", "USD", "XNYS", "America/New_York", "Equity", "NYSE"))
    {
        PriceReconciliation = new(0, 0, adjusted)
    };
}
