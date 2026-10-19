using System.Text.Json;
using AlgoTrader.Domain;
using AlgoTrader.HostV6;
using AlgoTrader.MarketData;

namespace AlgoTrader.Tests.DataCertification.Tests;

[TestFixture]
[Category("DataCertification")]
[Category("Offline")]
public sealed class ReferenceSourceIntegrityCertificationTests
{
    private static readonly DateOnly Day = new(2020, 1, 1);
    private static readonly DateTimeOffset Cutoff = DateTimeOffset.Parse("2020-01-02T23:00:00Z");

    [TestCase("version")]
    [TestCase("publisher")]
    [TestCase("url")]
    [TestCase("userinfo")]
    [TestCase("hash")]
    [TestCase("dates")]
    [TestCase("publication")]
    [TestCase("capture")]
    [TestCase("duplicate")]
    [TestCase("empty")]
    public void Validate_MalformedSourceMetadata_Rejects(string defect)
    {
        var source = Source();
        source = defect switch
        {
            "version" => source with { VersionId = " " },
            "publisher" => source with { Publisher = " " },
            "url" => source with { Url = "http://example.org/reference" },
            "userinfo" => source with { Url = "https://secret@example.org/reference" },
            "hash" => source with { ContentSha256 = "invalid" },
            "dates" => source with { To = Day.AddDays(-1) },
            "publication" => source with { PublishedAtUtc = default },
            "capture" => source with { CapturedAtUtc = source.PublishedAtUtc.AddDays(-1) },
            _ => source
        };
        var sources = defect == "empty" ? Array.Empty<ReferenceSourceVintage>() : defect == "duplicate" ? [source, source] : new[] { source };

        Assert.Throws<ArgumentException>(() => ReferenceSourceIntegrity.Validate(sources));
    }

    [TestCase("missing")]
    [TestCase("gap")]
    [TestCase("future-publication")]
    [TestCase("future-capture")]
    [TestCase("overlapping-future-dependency")]
    public void RequireEligible_MissingOrFutureDependency_Rejects(string defect)
    {
        var source = Source();
        ReferenceSourceVintage[]? sources = defect switch
        {
            "missing" => null,
            "gap" => [source with { To = Day }],
            "future-publication" => [source with { PublishedAtUtc = Cutoff.AddDays(1), CapturedAtUtc = Cutoff.AddDays(1) }],
            "future-capture" => [source with { CapturedAtUtc = Cutoff.AddDays(1) }],
            _ => [source, source with { VersionId = "exception-v2", CapturedAtUtc = Cutoff.AddDays(1) }]
        };

        Assert.Throws<InvalidDataException>(() => ReferenceSourceIntegrity.RequireEligible(sources, Day, Day.AddDays(1), Cutoff, Cutoff));
    }

    [Test]
    public void RequireEligible_AdjacentCompleteWindows_AcceptsWithoutDateGap()
    {
        var first = Source() with { To = Day };
        var second = Source() with { VersionId = "next", From = Day.AddDays(1) };

        Assert.DoesNotThrow(() => ReferenceSourceIntegrity.RequireEligible([first, second], Day, Day.AddDays(1), Cutoff, Cutoff));
    }

    [TestCase("unknown")]
    [TestCase("currency")]
    [TestCase("mapping")]
    public void Resolve_InvalidHistoricalDefinition_Rejects(string defect)
    {
        var instrument = new InstrumentDefinition("issuer", "OLD", "Issuer", "USD", "XNYS", "America/New_York", "Equity", "NYSE");
        var catalog = new InstrumentCatalogSnapshot("v1", [instrument, instrument with { Id = "next", Currency = "EUR" }],
            [new("asset", "Historical asset")], [new("issuer", "Primary", "OLD", Day)],
            [new("asset", "issuer", false, null, Day, Day.AddDays(1)), new("asset", "next", false, null, Day.AddDays(1))],
            [new("default", "asset", Day)]);
        if (defect == "mapping")
        {
            catalog = catalog with { Bindings = [new("asset", "next", false, null, Day)] };
        }

        Assert.Throws(defect == "unknown" ? typeof(ArgumentException) : typeof(InvalidDataException),
            () => HistoricalMarketAssetResolver.Resolve(catalog, defect == "unknown" ? "unknown" : "asset", Day, Day.AddDays(1)));
    }

    [Test]
    public void Canonicalize_EquivalentSourceOrderAndOffsets_ProducesIdenticalCatalogBytes()
    {
        var first = Source();
        var second = Source() with { VersionId = "another", CapturedAtUtc = Source().CapturedAtUtc.ToOffset(TimeSpan.FromHours(2)) };
        var instrument = new InstrumentDefinition("issuer", "OLD", "Issuer", "USD", "XNYS", "America/New_York", "Equity", "NYSE");
        var catalog = new InstrumentCatalogSnapshot("v1", [instrument], [new("asset", "Asset")],
            [new("issuer", "Primary", "OLD", Day)], [new("asset", "issuer", false, null, Day)],
            [new("default", "asset", Day)], [first, second]);

        var left = JsonSerializer.Serialize(InstrumentCatalog.Canonicalize(catalog));
        var right = JsonSerializer.Serialize(InstrumentCatalog.Canonicalize(catalog with
        {
            ReferenceSources = [second with { CapturedAtUtc = second.CapturedAtUtc.ToUniversalTime() }, first]
        }));

        Assert.That(left, Is.EqualTo(right));
    }

    [Test]
    public void Select_CurrencyChangesAcrossHistoricalBindings_RejectsUnconvertedPriceSeries()
    {
        var old = new InstrumentDefinition("old", "OLD", "Old", "USD", "XNYS", "America/New_York", "Equity", "NYSE");
        var next = old with { Id = "next", Symbol = "NEW", Currency = "EUR" };
        var catalog = new InstrumentCatalogSnapshot("v1", [old, next], [new("asset", "Asset")],
            [new("old", "Primary", "OLD", Day), new("next", "Primary", "NEW", Day)],
            [new("asset", "old", false, null, Day, Day.AddDays(1)), new("asset", "next", false, null, Day.AddDays(1))],
            [new("default", "asset", Day)]);
        var asset = new MarketDataAsset("asset", "Asset", "EUR", "US", "Equity",
            new Dictionary<string, string> { ["Primary"] = "NEW" }, Instrument: next);
        var first = new NativeMarketObservation("v1", "asset", "Primary", Cutoff.AddDays(-1), Cutoff,
            100, 100, 100, 100, 1, "old", "v1", "1d", "Raw", "hash", "OLD");
        var second = first with { VersionId = "v2", InstrumentId = "next", SourceProviderSymbol = "NEW", AvailableAtUtc = Cutoff };

        Assert.Throws<InvalidDataException>(() => StoredMarketRevisionSelector.Select([first, second], asset, Cutoff, Cutoff, catalog));
    }

    private static ReferenceSourceVintage Source() => new("reference-v1", "Synthetic publisher", "https://example.org/reference",
        Cutoff.AddDays(-5), Cutoff.AddDays(-4), new string('a', 64), Day, Day.AddDays(1));
}
