using AlgoTrader.Domain;
using AlgoTrader.Prediction;

namespace AlgoTrader.UnitTests;

public sealed class DirectionalResearchDatasetTests
{
    [TestCase(-0.006, MarketDirection.Down)]
    [TestCase(-0.005, MarketDirection.Stable)]
    [TestCase(0, MarketDirection.Stable)]
    [TestCase(0.005, MarketDirection.Stable)]
    [TestCase(0.006, MarketDirection.Up)]
    public void Classify_FrozenInclusiveBand_AssignsThreeDirections(double change, MarketDirection expected)
    {
        Assert.That(DirectionalResearchDataset.Classify(change, 0.005), Is.EqualTo(expected));
    }

    [Test]
    public void Build_FlatHistory_UsesPriceRelativeFloorAndLeavesTailUnlabelled()
    {
        var series = Series(flat: true);

        var rows = DirectionalResearchDataset.Build(series, Protocol());

        Assert.That(rows[0].ReferenceLevel, Is.EqualTo(100));
        Assert.That(rows[0].UpperLevel, Is.EqualTo(100.5).Within(1e-10));
        Assert.That(rows[0].LowerLevel, Is.EqualTo(100 / 1.005).Within(1e-10));
        Assert.That(rows[0].Outcome, Is.EqualTo(MarketDirection.Stable));
        Assert.That(rows.TakeLast(3).All(row => row.Outcome is null && row.OutcomeKnownAt is null), Is.True);
        Assert.That(rows[^4].OutcomeKnownAt, Is.EqualTo(series.Points[^1].DecisionAtUtc));
    }

    [Test]
    public void Build_RecentTrendAndVolatility_WidensBandWithoutMovingItsCentre()
    {
        var series = Series();
        var protocol = Protocol();

        var rows = DirectionalResearchDataset.Build(series, protocol);
        var withoutTrend = DirectionalResearchDataset.Build(series, protocol with
        {
            TrendMultiplier = 0
        });

        Assert.That(rows.Any(row => row.LogHalfWidth > Math.Log(1 + protocol.MinimumMove)), Is.True);
        Assert.That(rows.Zip(withoutTrend).Any(pair => pair.First.LogHalfWidth > pair.Second.LogHalfWidth), Is.True);
        Assert.That(rows.All(row => Math.Abs(Math.Log(row.UpperLevel / row.ReferenceLevel)
            + Math.Log(row.LowerLevel / row.ReferenceLevel)) < 1e-12), Is.True);
    }

    [Test]
    public void Build_FutureMutation_DoesNotChangeFeaturesOrFrozenBands()
    {
        var series = Series();
        var changed = series with
        {
            Points = series.Points.Select((point, index) => index > 60
            ? point with
            {
                GrossWealth = point.GrossWealth * 0.5
            } : point).ToArray()
        };

        var original = DirectionalResearchDataset.Build(series, Protocol()).Single(row => row.AsOf == series.Points[60].DecisionAtUtc);
        var mutated = DirectionalResearchDataset.Build(changed, Protocol()).Single(row => row.AsOf == original.AsOf);

        Assert.That(mutated.Features, Is.EqualTo(original.Features));
        Assert.That(mutated.LogHalfWidth, Is.EqualTo(original.LogHalfWidth));
        Assert.That(mutated.ForwardLogReturn, Is.Not.EqualTo(original.ForwardLogReturn));
    }

    [Test]
    public void Build_RescaledInstrument_PreservesFeaturesLabelsAndRelativeBand()
    {
        var series = Series();
        var scaled = series with
        {
            Points = series.Points.Select(point => point with { GrossWealth = point.GrossWealth * 7 }).ToArray()
        };

        var original = DirectionalResearchDataset.Build(series, Protocol());
        var changed = DirectionalResearchDataset.Build(scaled, Protocol());

        Assert.That(changed.Select(row => row.Outcome), Is.EqualTo(original.Select(row => row.Outcome)));
        for (var index = 0; index < original.Length; index++)
        {
            Assert.That(changed[index].Features, Is.EqualTo(original[index].Features).Within(1e-12));
            Assert.That(changed[index].UpperLevel, Is.EqualTo(original[index].UpperLevel * 7).Within(1e-9));
        }
    }

    [Test]
    public void Build_InvalidSeriesOrProtocol_RejectsUnsafeInputs()
    {
        var series = Series();

        Assert.Throws<ArgumentException>(() => DirectionalResearchDataset.Build(series, Protocol() with { TrendSessions = 100 }));
        Assert.Throws<ArgumentException>(() => DirectionalResearchDataset.Build(series, Protocol() with { MinimumMove = double.NaN }));
        Assert.Throws<ArgumentException>(() => DirectionalResearchDataset.Build(series, Protocol() with { HorizonSessions = 0 }));
        Assert.Throws<ArgumentException>(() => DirectionalResearchDataset.Build(series with { Points = series.Points.Reverse().ToArray() }, Protocol()));
        Assert.Throws<ArgumentException>(() => DirectionalResearchDataset.Classify(double.NaN, 0.01));
        Assert.Throws<ArgumentException>(() => DirectionalResearchDataset.Classify(0, -1));
    }

    internal static DirectionalResearchProtocol Protocol() => new(LookbackSessions: 20, TrendSessions: 10,
        HorizonSessions: 3, Epochs: 20, EmbargoSessions: 2, MinimumTrainingRows: 10, MinimumClassRows: 1);

    internal static ResearchBaselineSeries Series(bool flat = false)
    {
        var level = 100.0;
        var date = new DateOnly(2016, 1, 4);
        var points = new List<ResearchSessionPoint>();
        for (var index = 0; index < 180; index++)
        {
            if (!flat)
            {
                level *= Math.Exp(0.018 * Math.Sin(index * 0.55) + 0.003 * Math.Sin(index * 0.09));
            }
            points.Add(new(date, new(date.ToDateTime(TimeOnly.MaxValue), TimeSpan.Zero), level));
            do
            {
                date = date.AddDays(1);
            }
            while (date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday);
        }
        return new("SPY", "spy", "catalog", "calendar", new string('A', 64), points.ToArray());
    }
}
