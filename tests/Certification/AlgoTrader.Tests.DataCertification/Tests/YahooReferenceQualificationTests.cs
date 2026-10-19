using System.Security.Cryptography;
using System.Text.Json;
using AlgoTrader.Domain;
using AlgoTrader.HostV6;
using AlgoTrader.MarketData;

namespace AlgoTrader.Tests.DataCertification.Tests;

[TestFixture]
[Category("DataCertification")]
[Category("Offline")]
public sealed class YahooReferenceQualificationTests
{
    private static readonly DateTimeOffset Session = DateTimeOffset.Parse("2020-03-12T20:00:00Z");
    private static readonly DateTimeOffset Capture = DateTimeOffset.Parse("2026-10-19T06:00:00Z");

    [Test]
    public void Select_PrimaryMatchesYahoo_DoesNotReplaceOriginalPricesOrRelabelAlpaca()
    {
        // Arrange
        var evidence = Evidence();
        var rows = new[] { Row("TwelveData", 100), Row("Alpaca", 110) with { CloseConvention = "ConsolidatedDaily" } };

        // Act
        var result = YahooReferenceQualifiedMarketSelector.Select(rows, Asset(), Session, Capture,
            evidence.Package, Hash(evidence.Package), evidence.Captures, "HistoricalReconstruction");

        // Assert
        Assert.That(result.Observations, Is.EqualTo(new[] { rows[0] }));
        Assert.That(result.PolicyVersion, Is.EqualTo(YahooReferenceQualifiedMarketSelector.PolicyVersion));
        Assert.That(result.ReferenceSnapshotSha256, Is.EqualTo(Hash(evidence.Package)));
        Assert.That(rows[1].Close, Is.EqualTo(110));
        Assert.That(rows[1].CloseConvention, Is.EqualTo("ConsolidatedDaily"));
        Assert.Throws<InvalidDataException>(() => StoredMarketRevisionSelector.Select(rows, Asset(), Session, Capture));
    }

    [TestCase("StrictObservedAsOf")]
    [TestCase("Unknown")]
    public void Select_UnsupportedTemporalMode_RejectsCurrentVintage(string mode)
    {
        var evidence = Evidence();

        Assert.Throws<InvalidDataException>(() => YahooReferenceQualifiedMarketSelector.Select([Row("TwelveData", 100)],
            Asset(), Session, Capture, evidence.Package, Hash(evidence.Package), evidence.Captures, mode));
    }

    [Test]
    public void Select_ReferenceCapturedAfterKnownBy_RejectsFutureKnowledge()
    {
        var evidence = Evidence();

        Assert.Throws<InvalidDataException>(() => YahooReferenceQualifiedMarketSelector.Select([Row("TwelveData", 100)],
            Asset(), Session, Capture.AddTicks(-1), evidence.Package, Hash(evidence.Package), evidence.Captures, "HistoricalReconstruction"));
    }

    [Test]
    public void Select_PackageOrCaptureTampering_RejectsAlteredBytes()
    {
        var evidence = Evidence();

        Assert.Throws<InvalidDataException>(() => YahooReferenceQualifiedMarketSelector.Select([Row("TwelveData", 100)],
            Asset(), Session, Capture, evidence.Package, new string('b', 64), evidence.Captures, "HistoricalReconstruction"));
        evidence.Captures[evidence.Captures.Keys.Single()] = "{}"u8.ToArray();
        Assert.Throws<InvalidDataException>(() => YahooReferenceQualifiedMarketSelector.Select([Row("TwelveData", 100)],
            Asset(), Session, Capture, evidence.Package, Hash(evidence.Package), evidence.Captures, "HistoricalReconstruction"));
    }

    [TestCase(101)]
    [TestCase(0)]
    [TestCase(-1)]
    public void Select_UnmatchedOrInvalidYahooClose_RejectsWithoutFallback(double referenceClose)
    {
        var evidence = Evidence(referenceClose);

        Assert.Throws<InvalidDataException>(() => YahooReferenceQualifiedMarketSelector.Select([Row("TwelveData", 100), Row("Alpaca", referenceClose)],
            Asset(), Session, Capture, evidence.Package, Hash(evidence.Package), evidence.Captures, "HistoricalReconstruction"));
    }

    [TestCase("symbol", "OTHER")]
    [TestCase("currency", "EUR")]
    [TestCase("exchangeTimezoneName", "UTC")]
    [TestCase("dataGranularity", "1m")]
    public void Select_WrongYahooMetadata_RejectsIdentityMismatch(string field, string value)
    {
        var evidence = Evidence(metadataField: field, metadataValue: value);

        Assert.Throws<InvalidDataException>(() => YahooReferenceQualifiedMarketSelector.Select([Row("TwelveData", 100)],
            Asset(), Session, Capture, evidence.Package, Hash(evidence.Package), evidence.Captures, "HistoricalReconstruction"));
    }

    [Test]
    public void Select_ChangedPrimaryHashOrMissingPrimary_RejectsUnboundObservation()
    {
        var evidence = Evidence();

        Assert.Throws<InvalidDataException>(() => YahooReferenceQualifiedMarketSelector.Select([Row("TwelveData", 100) with { ContentHash = new string('c', 64) }],
            Asset(), Session, Capture, evidence.Package, Hash(evidence.Package), evidence.Captures, "HistoricalReconstruction"));
        Assert.Throws<InvalidDataException>(() => YahooReferenceQualifiedMarketSelector.Select([Row("Alpaca", 100)],
            Asset(), Session, Capture, evidence.Package, Hash(evidence.Package), evidence.Captures, "HistoricalReconstruction"));
    }

    [TestCase(4, 1, 25)]
    [TestCase(1, 4, 400)]
    public void Select_SplitReference_ReconstructsRawCloseWithoutDividendAdjustment(double numerator, double denominator, double quoted)
    {
        var evidence = Evidence(quoted, numerator: numerator, denominator: denominator);

        var result = YahooReferenceQualifiedMarketSelector.Select([Row("TwelveData", 100)], Asset(), Session, Capture,
            evidence.Package, Hash(evidence.Package), evidence.Captures, "HistoricalReconstruction");

        Assert.That(result.Observations.Single().Close, Is.EqualTo(100));
    }

    [TestCase(1, false, true)]
    [TestCase(2, true, true)]
    [TestCase(2, false, false)]
    public void Select_UnsupportedPolicy_RejectsWithoutChangingDefaultQuorum(int quorum, bool adjusted, bool known)
    {
        var evidence = Evidence();
        var asset = Asset() with { PriceReconciliation = new(0.01, 0.0001, adjusted, quorum, known) };

        Assert.Throws<InvalidDataException>(() => YahooReferenceQualifiedMarketSelector.Select([Row("TwelveData", 100)],
            asset, Session, Capture, evidence.Package, Hash(evidence.Package), evidence.Captures, "HistoricalReconstruction"));
    }

    [Test]
    public void Select_MissingCatalogLineage_RejectsEvenMatchingPrice()
    {
        var evidence = Evidence();

        Assert.Throws<InvalidDataException>(() => YahooReferenceQualifiedMarketSelector.Select([Row("TwelveData", 100) with { CatalogVersionId = null }],
            Asset(), Session, Capture, evidence.Package, Hash(evidence.Package), evidence.Captures, "HistoricalReconstruction"));
    }

    [Test]
    public void Select_TwoNativeBarsInOneSession_RejectsAmbiguousDailyObservation()
    {
        var evidence = Evidence();
        var row = Row("TwelveData", 100);

        Assert.Throws<InvalidDataException>(() => YahooReferenceQualifiedMarketSelector.Select([row, row with { AvailableAtUtc = Session.AddTicks(-1) }],
            Asset(), Session, Capture, evidence.Package, Hash(evidence.Package), evidence.Captures, "HistoricalReconstruction"));
    }

    private static (byte[] Package, Dictionary<string, byte[]> Captures) Evidence(double close = 100,
        string? metadataField = null, string? metadataValue = null, double numerator = 1, double denominator = 1)
    {
        var meta = new Dictionary<string, string> { ["symbol"] = "SPY", ["currency"] = "USD", ["exchangeTimezoneName"] = "America/New_York", ["dataGranularity"] = "1d" };
        if (metadataField is not null)
        {
            meta[metadataField] = metadataValue ?? throw new ArgumentException("Metadata value is required.");
        }
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new
        {
            chart = new
            {
                error = (string?)null,
                result = new[] { new { meta, timestamp = new[] { Session.ToUnixTimeSeconds() },
                    indicators = new { quote = new[] { new { close = new[] { close } } }, adjclose = new[] { new { adjclose = new[] { 1.0 } } } },
                    events = new { splits = new { action = new { date = Session.AddDays(1).ToUnixTimeSeconds(), numerator, denominator } } } } }
            }
        });
        var source = new MarketCloseReferenceSource("spy", "SPY", "USD", Hash(bytes), Capture);
        var package = new MarketCloseReferencePackage(YahooReferenceQualifiedMarketSelector.PolicyVersion, "HistoricalReconstruction",
            "TwelveData", "YahooFinance", DateOnly.FromDateTime(Session.UtcDateTime), DateOnly.FromDateTime(Session.UtcDateTime),
            Capture, [source], [new("spy", DateOnly.FromDateTime(Session.UtcDateTime), new string('a', 64))]);
        return (JsonSerializer.SerializeToUtf8Bytes(package), new() { [Hash(bytes)] = bytes });
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private static MarketDataAsset Asset() => new("SPY", "SPY", "USD", "US", "ETF",
        new Dictionary<string, string> { ["TwelveData"] = "SPY", ["Alpaca"] = "SPY" }, Instrument:
        new("spy", "SPY", "SPY", "USD", "ARCX", "America/New_York", "ETF", "US_EQUITY"))
    {
        PriceReconciliation = new(0.01, 0.0001, MinimumProviderCount: 2, RequireKnownCloseConvention: true)
    };

    private static NativeMarketObservation Row(string provider, double close) => new(provider, "SPY", provider,
        Session, Capture, close, close, close, close, 1000, "spy", "catalog", "1d", "Raw", new string('a', 64), "SPY",
        CloseConvention: "ExchangeEndOfDay");
}
