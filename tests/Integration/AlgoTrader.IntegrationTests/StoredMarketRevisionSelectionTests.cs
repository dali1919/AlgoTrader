using AlgoTrader.Domain;
using AlgoTrader.HostV6;
using AlgoTrader.MarketData;
using NUnit.Framework;

namespace AlgoTrader.IntegrationTests;

public sealed class StoredMarketRevisionSelectionTests
{
    [Test]
    public void Select_ProviderOverlapAndLaterCorrection_PreservesDeclaredSourcePriority()
    {
        var at = DateTimeOffset.UtcNow.AddDays(-2);
        var observed = at.AddDays(1);
        var asset = new MarketDataAsset("A", "Fixture", "USD", "US", "ETF",
            new Dictionary<string, string> { ["Primary"] = "A", ["Backup"] = "A" });
        NativeMarketObservation Row(string id, string provider, double close, int delay) =>
            new(id, "A", provider, at, observed.AddSeconds(delay), close, close, close, close, 10,
                null, null, "1d", "Unspecified", "hash:" + id);
        var revisions = new[] { Row("primary-1", "Primary", 100, 0), Row("backup", "Backup", 200, 1), Row("primary-2", "Primary", 110, 2) };

        var old = StoredMarketRevisionSelector.Select(revisions, asset, observed.AddSeconds(1), observed.AddSeconds(1));
        var latest = StoredMarketRevisionSelector.Select(revisions, asset, observed.AddSeconds(3), observed.AddSeconds(3));
        var unconfigured = StoredMarketRevisionSelector.Select(revisions, asset with { ProviderSymbols = new Dictionary<string, string>() },
            observed.AddSeconds(3), observed.AddSeconds(3));

        Assert.That(old.Single().VersionId, Is.EqualTo("primary-1"));
        Assert.That(latest.Single().VersionId, Is.EqualTo("primary-2"));
        Assert.That(unconfigured.Single().Provider, Is.EqualTo("Primary"));
        Assert.That(StoredMarketRevisionSelector.Select(revisions, asset, observed.AddTicks(-1), observed.AddTicks(-1)), Is.Empty);
        Assert.Throws<InvalidDataException>(() => StoredMarketRevisionSelector.Select([revisions[0] with { Symbol = "B" }], asset, observed, observed));
        Assert.Throws<InvalidDataException>(() => StoredMarketRevisionSelector.Select([revisions[0], revisions[0] with
        {
            VersionId = "other-profile", AvailableAtUtc = at.AddHours(1), Adjustment = "SplitAdjusted"
        }], asset, observed, observed));
    }
}
