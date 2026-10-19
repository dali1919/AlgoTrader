using System.Text.Json;
using AlgoTrader.Domain;
using AlgoTrader.HostV6;
using AlgoTrader.MarketData;

namespace AlgoTrader.Tests.DataCertification.Tests;

[TestFixture]
[Category("DataCertification")]
[Category("Offline")]
public sealed class HistoricalCatalogSelectionCertificationTests
{
    [TestCase("membership")]
    [TestCase("instrument")]
    [TestCase("provider-symbol")]
    [TestCase("catalog")]
    public void Select_StoredIdentityDisagreesWithDatedCatalog_Rejects(string defect)
    {
        var catalog = Catalog();
        var row = Row();
        if (defect == "membership")
        {
            catalog = catalog with { Memberships = [new("default", "asset", new(2021, 1, 1))] };
        }
        row = defect switch
        {
            "instrument" => row with { InstrumentId = "current-issuer" },
            "provider-symbol" => row with { SourceProviderSymbol = "CURRENT" },
            "catalog" => row with { CatalogVersionId = "another-version" },
            _ => row
        };

        Assert.Throws<InvalidDataException>(() => Select([row], catalog));
    }

    [Test]
    public void Select_RemovedHistoricalMemberAndReusedTicker_ResolvesPastIssuerRatherThanCurrentConfiguration()
    {
        var selected = Select([Row()], Catalog());

        Assert.That(selected.Single().InstrumentId, Is.EqualTo("past-issuer"));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Select_PublisherReferencedIndexTransition_UsesEffectiveMembershipBoundary(bool added)
    {
        using var facts = JsonDocument.Parse(File.ReadAllText(Path.Combine(TestContext.CurrentContext.TestDirectory,
            "Catalog", "sp500-2022-twitter-transition-reference.json")));
        var root = facts.RootElement;
        var transition = DateOnly.Parse(root.GetProperty("EffectiveBeforeOpen").GetString()!);
        var constituent = root.GetProperty(added ? "Added" : "Removed");
        var id = constituent.GetProperty("InstrumentId").GetString()!;
        var symbol = constituent.GetProperty("Symbol").GetString()!;
        var from = added ? transition : new DateOnly(2022, 10, 1);
        DateOnly? until = added ? null : transition;
        var instrument = new InstrumentDefinition(id, symbol, id, "USD", constituent.GetProperty("Exchange").GetString()!,
            "America/New_York", "Equity", "NYSE");
        var catalog = new InstrumentCatalogSnapshot("sp500-transition-only", [instrument], [new("asset", id)],
            [new(id, "Primary", symbol, new(2022, 1, 1))],
            [new("asset", id, false, null, new(2022, 1, 1))], [new("default", "asset", from, until)]);
        var asset = new MarketDataAsset("asset", id, "USD", "US", "Equity", new Dictionary<string, string> { ["Primary"] = symbol });
        var inside = added ? transition : transition.AddDays(-1);
        var outside = added ? transition.AddDays(-1) : transition;
        var row = Row() with { RecordedAtUtc = DateTimeOffset.Parse("2022-11-02T00:00:00Z"), InstrumentId = id, SourceProviderSymbol = symbol, CatalogVersionId = catalog.Id,
            AvailableAtUtc = new DateTimeOffset(inside.ToDateTime(new TimeOnly(20, 0)), TimeSpan.Zero) };
        var cutoff = DateTimeOffset.Parse("2022-11-03T00:00:00Z");

        var selected = StoredMarketRevisionSelector.Select([row], asset, cutoff, cutoff, catalog);

        Assert.That(selected.Single().InstrumentId, Is.EqualTo(id));
        Assert.Throws<InvalidDataException>(() => StoredMarketRevisionSelector.Select(
            [row with { AvailableAtUtc = new DateTimeOffset(outside.ToDateTime(new TimeOnly(20, 0)), TimeSpan.Zero) }], asset, cutoff, cutoff, catalog));
        Assert.That(root.GetProperty("Scope").GetString(), Does.Contain("Not complete membership history"));
    }

    private static NativeMarketObservation[] Select(NativeMarketObservation[] rows, InstrumentCatalogSnapshot catalog)
    {
        var asset = new MarketDataAsset("asset", "Historical asset", "USD", "US", "Equity",
            new Dictionary<string, string> { ["Primary"] = "CURRENT" });
        return StoredMarketRevisionSelector.Select(rows, asset, DateTimeOffset.Parse("2020-06-03T00:00:00Z"),
            DateTimeOffset.Parse("2020-06-03T00:00:00Z"), catalog);
    }

    private static NativeMarketObservation Row() => new("revision", "asset", "Primary",
        DateTimeOffset.Parse("2020-06-01T20:00:00Z"), DateTimeOffset.Parse("2020-06-02T00:00:00Z"),
        10, 10, 10, 10, 1, "past-issuer", "historical-v1", "1d", "Raw", "hash", "REUSED");

    private static InstrumentCatalogSnapshot Catalog() => new("historical-v1",
        [new("past-issuer", "REUSED", "Past issuer", "USD", "XNYS", "America/New_York", "Equity", "NYSE")],
        [new("asset", "Historical asset")], [new("past-issuer", "Primary", "REUSED", new(2020, 1, 1), new(2021, 1, 1))],
        [new("asset", "past-issuer", false, null, new(2020, 1, 1), new(2021, 1, 1))],
        [new("default", "asset", new(2020, 1, 1), new(2021, 1, 1))]);
}
