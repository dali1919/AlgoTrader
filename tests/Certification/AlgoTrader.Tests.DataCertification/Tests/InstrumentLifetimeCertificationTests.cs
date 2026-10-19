using System.Text.Json;
using AlgoTrader.Domain;
using AlgoTrader.MarketData;

namespace AlgoTrader.Tests.DataCertification.Tests;

[TestFixture]
[Category("DataCertification")]
[Category("Offline")]
public sealed class InstrumentLifetimeCertificationTests
{
    [TestCase("2019-12-31")]
    [TestCase("2021-01-01")]
    [TestCase("2022-01-01")]
    public void Resolve_OutsideTradableLifetime_RejectsEvenWhenMappingAndMembershipAreOpen(string date)
    {
        var catalog = Catalog();

        Assert.Throws<InvalidOperationException>(() => InstrumentCatalog.Resolve(catalog, "asset", "Primary", DateOnly.Parse(date)));
    }

    [TestCase("2020-01-01")]
    [TestCase("2020-12-31")]
    public void Resolve_InsideTradableLifetime_ResolvesHistoricalInstrument(string date)
    {
        var resolved = InstrumentCatalog.Resolve(Catalog(), "asset", "Primary", DateOnly.Parse(date));

        Assert.That(resolved.Instrument.Id, Is.EqualTo("old-issuer"));
    }

    [TestCase("2020-01-01", "2020-01-01")]
    [TestCase("2021-01-01", "2020-01-01")]
    [TestCase(null, "2020-01-01")]
    public void Validate_InvalidOrIncompleteLifetime_Rejects(string? from, string until)
    {
        var instrument = JsonSerializer.Deserialize<InstrumentDefinition>(JsonSerializer.Serialize(new
        {
            Id = "old-issuer", Symbol = "REUSED", Name = "Old issuer", Currency = "USD", Exchange = "XNYS",
            TimeZoneId = "America/New_York", AssetClass = "Equity", TradingCalendarId = "NYSE",
            TradableFrom = from, TradableUntil = until
        }))!;

        Assert.Throws<ArgumentException>(() => InstrumentCatalog.Validate(Catalog() with { Instruments = [instrument] }));
    }

    [Test]
    public void Create_OpenMappingsAcrossDelisting_RequestsOnlyTradableDates()
    {
        var asset = new MarketDataAsset("asset", "Old issuer", "USD", "US", "Equity",
            new Dictionary<string, string> { ["Primary"] = "REUSED" }, "NYSE");

        var requests = CatalogMarketHistoryRequests.Create(Catalog(), [asset], "Primary", new(2019, 1, 1), new(2022, 1, 1));

        Assert.That(requests, Has.Count.EqualTo(1));
        Assert.That(requests[0].From, Is.EqualTo(new DateOnly(2020, 1, 1)));
        Assert.That(requests[0].To, Is.EqualTo(new DateOnly(2020, 12, 31)));
    }

    private static InstrumentCatalogSnapshot Catalog()
    {
        var instrument = JsonSerializer.Deserialize<InstrumentDefinition>("""
            {"Id":"old-issuer","Symbol":"REUSED","Name":"Old issuer","Currency":"USD",
             "Exchange":"XNYS","TimeZoneId":"America/New_York","AssetClass":"Equity","TradingCalendarId":"NYSE",
             "TradableFrom":"2020-01-01","TradableUntil":"2021-01-01"}
            """)!;
        return new("lifecycle-v1", [instrument], [new("asset", "Historical asset")],
            [new("old-issuer", "Primary", "REUSED", new(2010, 1, 1))],
            [new("asset", "old-issuer", false, null, new(2010, 1, 1))],
            [new("default", "asset", new(2010, 1, 1))]);
    }
}
