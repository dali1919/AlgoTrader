using AlgoTrader.Domain;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.Macro;
using AlgoTrader.Testing;
using AlgoTrader.Tests.DataCertification.Fixtures;

namespace AlgoTrader.Tests.DataCertification.Tests;

[TestFixture]
[Category("DataCertification")]
[Category("QuantSupplement")]
[Category("Offline")]
public sealed class MacroReferenceSupplementTests
{
    private static readonly DateTimeOffset Cutoff = new(2024, 3, 1, 0, 0, 0, TimeSpan.Zero);

    [TestCase("FEDFUNDS", 5.25, 5.50, 0.25)]
    [TestCase("UNRATE", 4.0, 4.2, 0.2)]
    [Property("Requirement", "DBR-033")]
    public async Task Compute_PersistedMonthlyRateRevision_PreservesPercentUnitsAndVintageEvidenceAsync(
        string series, double previous, double current, double expectedChange)
    {
        // Arrange: hand-calculated percentage-point differences, not relative returns.
        await using var database = SqliteTestDatabase.Create(nameof(MacroReferenceSupplementTests));
        var store = new SqliteMacroSourceStore(database.ConnectionString, new FixedCertificationClock(Cutoff.AddDays(-1)));
        await store.InitializeAsync(CancellationToken.None);
        await store.SaveAsync(series, new(2023, 12, 1), previous, Cutoff.AddDays(-20), "fixture", CancellationToken.None);
        await store.SaveAsync(series, new(2024, 1, 1), current, Cutoff.AddDays(-10), "fixture", CancellationToken.None);
        await store.SaveAsync(series, new(2024, 1, 1), 99, Cutoff.AddTicks(1), "fixture", CancellationToken.None);
        var rows = await store.ReadVintagesAsync(series, Cutoff, "HistoricalReconstruction", CancellationToken.None);

        // Act
        var result = DeterministicMacroAgent.Compute(Context(series), rows.Reverse().ToArray());

        // Assert
        Assert.That(result.Metrics.Single(x => x.Name == series + ".level").Unit, Is.EqualTo("percent"));
        var change = result.Metrics.Single(x => x.Name == series + ".change");
        Assert.That(change.Unit, Is.EqualTo("percentage_points"));
        Assert.That(change.Value, Is.EqualTo(expectedChange).Within(1e-12));
        Assert.That(result.Evidence!.Single(x => x.Metric == series + ".change").SourceVersionIds,
            Is.EquivalentTo(rows.Select(x => x.VersionId)));
        Assert.That(rows, Has.Length.EqualTo(2));
    }

    [TestCase(false)]
    [TestCase(true)]
    [Property("Requirement", "DBR-033")]
    public void Compute_CpiIndexReferenceAndMissingMonth_UsesThirteenMonthlyLevels(bool removeMonth)
    {
        // Arrange: index 200 -> 220 is 10 percent YoY; eleven months cannot be annualized.
        var rows = Enumerable.Range(0, 13).Where(i => !removeMonth || i != 6)
            .Select(i => Vintage("cpi-" + i, "CPIAUCSL", new DateOnly(2023, 1, 1).AddMonths(i), 200 + i * 20d / 12)).ToArray();

        // Act
        var result = DeterministicMacroAgent.Compute(Context("CPIAUCSL"), rows);

        // Assert
        Assert.That(result.Metrics.Single(x => x.Name == "CPIAUCSL.level").Unit, Is.EqualTo("index:1982-1984=100"));
        var yoy = result.Metrics.Single(x => x.Name == "CPIAUCSL.yoy");
        Assert.That(yoy.Unit, Is.EqualTo("percent"));
        if (removeMonth)
        {
            Assert.That(yoy.Value, Is.Null);
            Assert.That(result.Evidence!.Single(x => x.Metric == yoy.Name).SourceVersionIds, Is.Empty);
        }
        else
        {
            Assert.That(yoy.Value, Is.EqualTo(10).Within(1e-12));
            Assert.That(result.Evidence!.Single(x => x.Metric == yoy.Name).SourceVersionIds, Has.Length.EqualTo(13));
        }
    }

    [TestCase("GDPC1", 1)]
    [TestCase("FEDFUNDS", 15)]
    [Property("Requirement", "DBR-033")]
    public void Compute_UnsupportedQuarterlySeriesOrNonMonthlyDate_DoesNotInferMonthlyMetric(string series, int day)
    {
        // Arrange
        var rows = new[] { Vintage("unsupported", series, new(2024, 1, day), 100) };

        // Act
        var result = DeterministicMacroAgent.Compute(Context(series), rows);

        // Assert
        Assert.That(result.Metrics.All(x => x.Value is null), Is.True);
        Assert.That(result.Warnings, Is.Not.Empty);
    }

    [TestCase("StrictObservedAsOf", -1, 0)]
    [TestCase("StrictObservedAsOf", 0, 1)]
    [TestCase("HistoricalReconstruction", -1, 1)]
    [Property("Requirement", "DBR-034")]
    public async Task ReadVintagesAsync_DateOnlyAlfredEligibilityThenCapture_AppliesIndependentBoundariesAsync(
        string mode, int captureTicks, int expectedCount)
    {
        // Arrange: provider vintage date is NOT a proven publication instant.
        const string json = """{"observations":[{"date":"2024-01-01","realtime_start":"2024-02-02","value":"5.5"}]}""";
        var parsed = FredAlfredMacroDataProvider.ParseObservations(json, "FEDFUNDS").Single();
        var eligibility = new DateTimeOffset(2024, 2, 3, 23, 59, 0, TimeSpan.Zero);
        var capturedAt = eligibility.AddDays(2);
        await using var database = SqliteTestDatabase.Create(nameof(MacroReferenceSupplementTests));
        var store = new SqliteMacroSourceStore(database.ConnectionString, new FixedCertificationClock(capturedAt));
        await store.InitializeAsync(CancellationToken.None);
        await store.SaveAsync(parsed.Series, parsed.ObservationDate, parsed.Value, parsed.AvailableAtUtc, parsed.Source, CancellationToken.None);

        // Act
        var beforeEligibility = await store.ReadVintagesAsync("FEDFUNDS", eligibility.AddTicks(-1), mode, CancellationToken.None);
        var atCapture = await store.ReadVintagesAsync("FEDFUNDS", capturedAt.AddTicks(captureTicks), mode, CancellationToken.None);

        // Assert
        Assert.That(parsed.AvailableAtUtc, Is.EqualTo(eligibility));
        Assert.That(beforeEligibility, Is.Empty);
        Assert.That(atCapture, Has.Length.EqualTo(expectedCount));
        if (atCapture.Length > 0)
        {
            Assert.That(atCapture.Single().RecordedAtUtc, Is.EqualTo(capturedAt));
            Assert.That(atCapture.Single().AvailableAtUtc, Is.EqualTo(eligibility));
        }
    }

    private static AnalysisContext Context(string series) => new("supplement", Cutoff, 1, "months",
        "HistoricalReconstruction", "native-source-v1", [series], [], "fixture", new string('A', 64));

    private static NativeMacroVintage Vintage(string id, string series, DateOnly date, double value) =>
        new(id, series, date, value, Cutoff.AddDays(-1), "synthetic-reference", Cutoff.AddDays(-1));
}
