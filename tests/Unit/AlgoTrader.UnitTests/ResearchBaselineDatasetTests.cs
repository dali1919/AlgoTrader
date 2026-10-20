using AlgoTrader.Domain;
using AlgoTrader.Prediction;

namespace AlgoTrader.UnitTests;

public sealed class ResearchBaselineDatasetTests
{
    [Test]
    public void Build_FiveSessionsAcrossWeekend_UsesFifthObservedSessionAndLeavesTailUnlabelled()
    {
        var series = Series();

        var dataset = ResearchBaselineDatasetBuilder.Build(series, new(LookbackSessions: 10));

        Assert.That(dataset.Observations, Has.Length.EqualTo(30));
        Assert.That(dataset.Labels, Has.Length.EqualTo(25));
        Assert.That(dataset.Labels[0].OutcomeKnownAt, Is.EqualTo(series.Points[15].DecisionAtUtc));
        Assert.That(dataset.Labels[0].OutcomeKnownAt, Is.GreaterThan(dataset.Labels[0].AsOf.AddDays(5)));
        Assert.That(dataset.Labels.Any(row => row.Occurred), Is.True);
        Assert.That(dataset.OutcomeDefinition.HorizonUnit, Is.EqualTo("TradingSessions"));
        Assert.That(TrainingDatasetIntegrity.Canonicalize(dataset), Is.Not.Null);
    }

    [Test]
    public void Build_FuturePricesChanged_PreservesEarlierFeaturesButChangesFutureLabel()
    {
        var series = Series();
        var changed = series with { Points = series.Points.Select((point, i) => i > 10
            ? point with { GrossWealth = point.GrossWealth * 0.5 } : point).ToArray() };

        var first = ResearchBaselineDatasetBuilder.Build(series, new(LookbackSessions: 10));
        var second = ResearchBaselineDatasetBuilder.Build(changed, new(LookbackSessions: 10));

        Assert.That(second.Observations[0].Values, Is.EqualTo(first.Observations[0].Values));
        Assert.That(second.Labels[0].Occurred, Is.True);
        Assert.That(first.Labels[0].Occurred, Is.False);
        Assert.That(second.Id, Is.Not.EqualTo(first.Id));
    }

    [TestCase("duplicate")]
    [TestCase("unordered")]
    [TestCase("nonfinite")]
    [TestCase("negative")]
    [TestCase("identity")]
    [TestCase("hash")]
    [TestCase("timestamp")]
    public void Build_InvalidSeries_Rejects(string fault)
    {
        var series = Series();
        switch (fault)
        {
            case "duplicate":
                series.Points[1] = series.Points[0];
                break;
            case "unordered":
                Array.Reverse(series.Points);
                break;
            case "nonfinite":
                series.Points[0] = series.Points[0] with { GrossWealth = double.NaN };
                break;
            case "negative":
                series.Points[0] = series.Points[0] with { GrossWealth = 0 };
                break;
            case "identity":
                series = series with { InstrumentId = "" };
                break;
            case "hash":
                series = series with { SourceSha256 = "fake" };
                break;
            case "timestamp":
                series.Points[0] = series.Points[0] with { DecisionAtUtc = series.Points[1].DecisionAtUtc };
                break;
        }

        Assert.Throws<ArgumentException>(() => ResearchBaselineDatasetBuilder.Build(series, new(LookbackSessions: 10)));
    }

    [TestCase(0, 90, 4)]
    [TestCase(5, 4, 4)]
    [TestCase(5, 90, 0)]
    [TestCase(5, 90, double.NaN)]
    public void Build_InvalidProtocol_Rejects(int horizon, int lookback, double threshold)
    {
        Assert.Throws<ArgumentException>(() => ResearchBaselineDatasetBuilder.Build(Series(),
            new(HorizonSessions: horizon, LookbackSessions: lookback, ShockThreshold: threshold)));
    }

    internal static ResearchBaselineSeries Series()
    {
        var day = new DateOnly(2020, 1, 2);
        var points = new List<ResearchSessionPoint>();
        for (var i = 0; points.Count < 40; i++)
        {
            var current = day.AddDays(i);
            if (current.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
            {
                continue;
            }
            var value = 100 * Math.Exp(points.Count * 0.001 + Math.Sin(points.Count) * 0.002);
            if (points.Count >= 25)
            {
                value *= 0.85;
            }
            points.Add(new(current, new(current.ToDateTime(new TimeOnly(23, 59)), TimeSpan.Zero), value));
        }
        return new("SPY", "spy", "catalog", "US_EQUITY", new string('a', 64), points.ToArray());
    }

    [Test]
    public void Build_ExplicitSessionUnit_PreservesLegacyWireFormatAndRejectsUnknownUnit()
    {
        var dataset = ResearchBaselineDatasetBuilder.Build(Series(), new(LookbackSessions: 10));

        Assert.That(System.Text.Json.JsonSerializer.Serialize(new OutcomeDefinitionVersion("legacy", 5, "calendar")),
            Does.Not.Contain("HorizonUnit"));
        Assert.Throws<ArgumentException>(() => TrainingDatasetIntegrity.Canonicalize(dataset with
        {
            OutcomeDefinition = dataset.OutcomeDefinition with { HorizonUnit = "Unknown" }
        }));
    }
}
