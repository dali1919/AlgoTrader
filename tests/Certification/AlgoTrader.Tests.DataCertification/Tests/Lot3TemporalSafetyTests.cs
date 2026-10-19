using AlgoTrader.Domain;
using AlgoTrader.HostV6;
using AlgoTrader.MarketData;

namespace AlgoTrader.Tests.DataCertification.Tests;

[TestFixture]
[Category("DataCertification")]
[Category("Lot3")]
[Category("Offline")]
public sealed class Lot3TemporalSafetyTests
{
    private static readonly DateTimeOffset Session = new(2016, 1, 4, 21, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Capture = new(2026, 10, 16, 23, 0, 0, TimeSpan.Zero);

    [TestCase(false)]
    [TestCase(true)]
    public void ParseObservations_SameVintageConflictingValues_RejectsBothInputOrders(bool reverse)
    {
        // Arrange
        var first = "{\"date\":\"2016-01-01\",\"realtime_start\":\"2016-02-01\",\"value\":\"100\"}";
        var second = first.Replace("100", "99", StringComparison.Ordinal);
        var payload = "{\"observations\":[" + (reverse ? second + "," + first : first + "," + second) + "]}";

        // Act / Assert
        Assert.Throws<InvalidDataException>(() => FredAlfredMacroDataProvider.ParseObservations(payload, "GDP"));
    }

    [Test]
    public void ParseObservations_IdenticalVintageReplay_PreservesSingleValue()
    {
        // Arrange
        const string payload = "{\"observations\":[{\"date\":\"2016-01-01\",\"realtime_start\":\"2016-02-01\",\"value\":\"100\"},{\"date\":\"2016-01-01\",\"realtime_start\":\"2016-02-01\",\"value\":\"100\"}]}";

        // Act
        var rows = FredAlfredMacroDataProvider.ParseObservations(payload, "GDP");

        // Assert
        Assert.That(rows, Has.Count.EqualTo(1));
        Assert.That(rows.Single().Value, Is.EqualTo(100));
    }

    [TestCase("2016-03-13", "2016-03-14T23:59:00+00:00")]
    [TestCase("2016-11-06", "2016-11-07T23:59:00+00:00")]
    [TestCase("2026-10-16", "2026-10-17T23:59:00+00:00")]
    public void ParseObservations_DateOnlyVintage_UsesConservativeUtcEligibility(string vintage, string expected)
    {
        // Arrange
        var payload = "{\"observations\":[{\"date\":\"2016-01-01\",\"realtime_start\":\"" + vintage + "\",\"value\":\"100\"}]}";

        // Act
        var row = FredAlfredMacroDataProvider.ParseObservations(payload, "GDP").Single();

        // Assert
        Assert.That(row.AvailableAtUtc, Is.EqualTo(DateTimeOffset.Parse(expected, System.Globalization.CultureInfo.InvariantCulture)));
        Assert.That(row.Source, Is.EqualTo("ALFRED-vintage"));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Select_SameCaptureConflictingValues_RejectsBothInputOrders(bool reverse)
    {
        // Arrange
        var first = Observation("a");
        var second = first with { VersionId = "b", Close = 99 };

        // Act / Assert
        Assert.Throws<InvalidDataException>(() => StoredMarketRevisionSelector.Select(
            reverse ? [second, first] : [first, second], Asset(), Session, Capture));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Select_SameCaptureIdenticalValues_UsesStableIdentity(bool reverse)
    {
        // Arrange
        var first = Observation("a");
        var second = first with { VersionId = "b" };

        // Act
        var selected = StoredMarketRevisionSelector.Select(reverse ? [second, first] : [first, second], Asset(), Session, Capture);

        // Assert
        Assert.That(selected.Single().VersionId, Is.EqualTo("a"));
    }

    [Test]
    public void Select_ConflictingFutureCapture_DoesNotInvalidateEarlierKnowledge()
    {
        // Arrange
        var original = Observation("original");
        var later = original with { VersionId = "later", RecordedAtUtc = Capture.AddTicks(1), Close = 99 };
        var conflict = later with { VersionId = "conflict", Close = 98 };

        // Act
        var selected = StoredMarketRevisionSelector.Select([original, later, conflict], Asset(), Session, Capture);

        // Assert
        Assert.That(selected.Single().VersionId, Is.EqualTo("original"));
    }

    [TestCase("feature")]
    [TestCase("outcome")]
    [TestCase("label")]
    public void Canonicalize_FutureFeatureOrPrematureOutcome_RejectsTemporalLeakage(string defect)
    {
        // Arrange
        var snapshot = new TrainingDatasetSnapshot("dataset", "catalog", "instrument", "policy",
            new("schema", ["return"], "Declared historical reconstruction"),
            new("label", 2, "Two day return"),
            [new("event", Session, Session, [1.0])],
            [new("event", Session, Session.AddDays(2), Session.AddDays(3), true, 0.02)]);
        var invalid = defect switch
        {
            "feature" => snapshot with { Observations = [snapshot.Observations[0] with { AvailableAt = Session.AddTicks(1) }] },
            "outcome" => snapshot with { Labels = [snapshot.Labels[0] with { OutcomeKnownAt = Session }] },
            _ => snapshot with { Labels = [snapshot.Labels[0] with { AvailableAt = Session }] }
        };

        // Act / Assert
        Assert.Throws<ArgumentException>(() => TrainingDatasetIntegrity.Canonicalize(invalid));
    }

    private static MarketDataAsset Asset() => new("SPY", "Fixed-basket synthetic safety fixture", "USD", "US", "ETF",
        new Dictionary<string, string> { ["Primary"] = "SPY" });

    private static NativeMarketObservation Observation(string id) => new(id, "SPY", "Primary", Session, Capture,
        100, 102, 98, 100, 1000, "fixture-spy", "fixture-catalog", "1d", "Raw", "fixture:same-capture", "SPY");
}
