using AlgoTrader.Domain;
using AlgoTrader.HostV6;
using AlgoTrader.MarketData;

namespace AlgoTrader.Tests.DataCertification.Tests;

[TestFixture]
[Category("DataCertification")]
[Category("Offline")]
public sealed class MarketPointInTimeCertificationTests
{
    private static readonly DateTimeOffset Session = new(2008, 9, 15, 20, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset FirstCapture = new(2026, 10, 1, 12, 0, 0, TimeSpan.Zero);

    [TestCase(-1, 0)]
    [TestCase(0, 1)]
    [TestCase(1, 1)]
    [Property("CertificationCase", "LC-PIT-001")]
    public void Select_AvailabilityBoundary_UsesInclusiveCutoff(int ticks, int expectedCount)
    {
        // Arrange
        var row = Observation("original", FirstCapture);

        // Act
        var selected = StoredMarketRevisionSelector.Select([row], Asset(), Session.AddTicks(ticks), FirstCapture);

        // Assert
        Assert.That(selected, Has.Length.EqualTo(expectedCount));
    }

    [TestCase(-1, 0)]
    [TestCase(0, 1)]
    [TestCase(1, 1)]
    [Property("CertificationCase", "LC-PIT-002")]
    public void Select_KnowledgeBoundary_UsesInclusiveCaptureCutoff(int ticks, int expectedCount)
    {
        // Arrange
        var row = Observation("original", FirstCapture);

        // Act
        var selected = StoredMarketRevisionSelector.Select([row], Asset(), Session, FirstCapture.AddTicks(ticks));

        // Assert
        Assert.That(selected, Has.Length.EqualTo(expectedCount));
    }

    [Test]
    [Property("CertificationCase", "LC-PIT-003")]
    public void Select_LaterCorrection_PreservesEarlierKnowledgeSnapshot()
    {
        // Arrange
        var original = Observation("original", FirstCapture);
        var corrected = original with { VersionId = "correction", RecordedAtUtc = FirstCapture.AddDays(1), Close = 98 };

        // Act
        var before = StoredMarketRevisionSelector.Select([corrected, original], Asset(), Session, FirstCapture);
        var after = StoredMarketRevisionSelector.Select([original, corrected], Asset(), Session, corrected.RecordedAtUtc);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(before.Single().VersionId, Is.EqualTo("original"));
            Assert.That(before.Single().Close, Is.EqualTo(100));
            Assert.That(after.Single().VersionId, Is.EqualTo("correction"));
            Assert.That(after.Single().Close, Is.EqualTo(98));
        });
    }

    [Test]
    [Property("CertificationCase", "LC-PIT-004")]
    public void Select_HistoricalBackfill_IsAbsentBeforeFirstCapture()
    {
        // Arrange
        var historicalRow = Observation("backfill", FirstCapture);

        // Act
        var selected = StoredMarketRevisionSelector.Select([historicalRow], Asset(), Session, Session.AddDays(1));

        // Assert
        Assert.That(selected, Is.Empty, "A 2008 session imported in 2026 is not evidence of knowledge in 2008.");
    }

    [Test]
    [Property("CertificationCase", "LC-SRC-001")]
    public void Select_ProviderConflict_UsesConfiguredPriorityBeforeRecency()
    {
        // Arrange
        var primary = Observation("primary", FirstCapture);
        var backup = primary with { VersionId = "backup", Provider = "Backup", Close = 200, RecordedAtUtc = FirstCapture.AddDays(1) };

        // Act
        var selected = StoredMarketRevisionSelector.Select([backup, primary], Asset(), Session, backup.RecordedAtUtc);

        // Assert
        Assert.That(selected.Single().VersionId, Is.EqualTo("primary"));
    }

    [Test]
    [Property("CertificationCase", "LC-SRC-002")]
    public void Select_PrimaryNotYetKnown_UsesEligibleBackup()
    {
        // Arrange
        var backup = Observation("backup", FirstCapture) with { Provider = "Backup" };
        var primary = Observation("primary", FirstCapture.AddDays(1));

        // Act
        var selected = StoredMarketRevisionSelector.Select([primary, backup], Asset(), Session, FirstCapture);

        // Assert
        Assert.That(selected.Single().VersionId, Is.EqualTo("backup"));
    }

    [Test]
    [Property("CertificationCase", "LC-PIT-005")]
    public void Select_InputPermutation_ProducesSameOrderedVersions()
    {
        // Arrange
        var first = Observation("first", FirstCapture);
        var second = first with { VersionId = "second", AvailableAtUtc = Session.AddDays(1) };
        var correction = first with { VersionId = "corrected-first", RecordedAtUtc = FirstCapture.AddTicks(1) };
        var permutations = new[]
        {
            new[] { first, second, correction }, new[] { first, correction, second },
            new[] { second, first, correction }, new[] { second, correction, first },
            new[] { correction, first, second }, new[] { correction, second, first }
        };

        // Act
        var results = permutations.Select(rows => StoredMarketRevisionSelector.Select(rows, Asset(),
            Session.AddDays(1), FirstCapture.AddDays(1)).Select(row => row.VersionId).ToArray()).ToArray();

        // Assert
        foreach (var result in results)
        {
            Assert.That(result, Is.EqualTo(new[] { "corrected-first", "second" }));
        }
    }

    [TestCase("SPY", "Primary")]
    [TestCase("spy", "primary")]
    [Property("CertificationCase", "LC-ID-001")]
    public void Select_CaseDifferences_PreservesAssetAndProviderIdentity(string symbol, string provider)
    {
        // Arrange
        var row = Observation("original", FirstCapture) with { Symbol = symbol, Provider = provider };

        // Act
        var selected = StoredMarketRevisionSelector.Select([row], Asset(), Session, FirstCapture);

        // Assert
        Assert.That(selected.Single().VersionId, Is.EqualTo("original"));
    }

    [Test]
    [Property("CertificationCase", "LC-ID-002")]
    public void Select_DifferentInstrument_RejectsMixedAssetInput()
    {
        // Arrange
        var row = Observation("foreign", FirstCapture) with { Symbol = "QQQ" };

        // Act / Assert
        Assert.Throws<InvalidDataException>(() => StoredMarketRevisionSelector.Select([row], Asset(), Session, FirstCapture));
    }

    [TestCase("1wk", "Raw")]
    [TestCase("1d", "SplitAdjusted")]
    [Property("CertificationCase", "LC-PRICE-001")]
    public void Select_IncompatibleProfiles_RejectsMixedTimeSeries(string barSize, string adjustment)
    {
        // Arrange
        var first = Observation("first", FirstCapture);
        var incompatible = first with
        {
            VersionId = "incompatible", AvailableAtUtc = Session.AddDays(1), BarSize = barSize, Adjustment = adjustment
        };

        // Act / Assert
        Assert.Throws<InvalidDataException>(() => StoredMarketRevisionSelector.Select([first, incompatible],
            Asset(), Session.AddDays(1), FirstCapture));
    }

    [Test]
    [Property("CertificationCase", "LC-PRICE-002")]
    public void Select_AdjustedPriceRevision_PreservesRawPriceAndHistoricalAdjustment()
    {
        // Arrange
        var first = Observation("first", FirstCapture) with { AdjustedClose = 50, AdjustedCloseBasis = "SplitAndDividendAdjusted" };
        var revised = first with { VersionId = "revised", RecordedAtUtc = FirstCapture.AddDays(1), AdjustedClose = 49 };

        // Act
        var old = StoredMarketRevisionSelector.Select([revised, first], Asset(), Session, FirstCapture).Single();
        var current = StoredMarketRevisionSelector.Select([first, revised], Asset(), Session, revised.RecordedAtUtc).Single();

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(old.Close, Is.EqualTo(100));
            Assert.That(current.Close, Is.EqualTo(100));
            Assert.That(old.AdjustedClose, Is.EqualTo(50));
            Assert.That(current.AdjustedClose, Is.EqualTo(49));
            Assert.That(current.AdjustedCloseBasis, Is.EqualTo("SplitAndDividendAdjusted"));
        });
    }

    private static MarketDataAsset Asset() => new("SPY", "Synthetic SPY fixture", "USD", "US", "ETF",
        new Dictionary<string, string> { ["Primary"] = "SPY", ["Backup"] = "SPY" });

    private static NativeMarketObservation Observation(string id, DateTimeOffset captured) =>
        new(id, "SPY", "Primary", Session, captured, 100, 102, 98, 100, 1000,
            "fixture-spy", "fixture-catalog-v1", "1d", "Raw", "fixture:" + id, "SPY");
}
