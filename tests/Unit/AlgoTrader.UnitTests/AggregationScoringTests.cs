using AlgoTrader.Aggregation;

namespace AlgoTrader.UnitTests;

[TestFixture]
public sealed class AggregationScoringTests
{
    private static ParameterScoringRule Rule => new("Macro", "FEDFUNDS.change", "percentage_points", 0, 1);

    [Test]
    public void Calculate_LargerRateShock_IncreasesAndCapsIntensity()
    {
        var small = ParameterScorer.Calculate(Rule, 0.25);
        var large = ParameterScorer.Calculate(Rule, 2);

        Assert.Multiple(() =>
        {
            Assert.That(small.Score, Is.EqualTo(25));
            Assert.That(large.Score, Is.EqualTo(100));
            Assert.That(large.SignedPressure, Is.EqualTo(100));
        });
    }

    [Test]
    public void Calculate_ReversalAfterStableTrend_ReportsTrendShiftAndDirectionSeparately()
    {
        var result = ParameterScorer.Calculate(Rule, -0.5, 0.5, 0.5);

        Assert.Multiple(() =>
        {
            Assert.That(result.Amplitude, Is.EqualTo(50));
            Assert.That(result.Change, Is.EqualTo(100));
            Assert.That(result.TrendShift, Is.EqualTo(100));
            Assert.That(result.Score, Is.EqualTo(100));
            Assert.That(result.SignedPressure, Is.EqualTo(-100));
        });
    }

    [Test]
    public void Calculate_ExplicitProbability_WeightsEventWithoutInventingLikelihood()
    {
        var rule = Rule with { ProbabilityMetric = "event.probability" };
        var probable = ParameterScorer.Calculate(rule, 2, eventProbability: 0.9);
        var unknown = ParameterScorer.Calculate(rule, 2);

        Assert.Multiple(() =>
        {
            Assert.That(probable.Score, Is.EqualTo(90));
            Assert.That(unknown.Score, Is.Null);
            Assert.That(unknown.Reasons, Does.Contain("event-probability-unavailable"));
        });
    }

    [Test]
    public void Calculate_MissingValue_DoesNotMeanNeutral()
    {
        var result = ParameterScorer.Calculate(Rule, null);

        Assert.That(result.Score, Is.Null);
        Assert.That(result.Reasons, Does.Contain("metric-unavailable"));
    }

    [TestCase(-0.1)]
    [TestCase(1.1)]
    [TestCase(double.NaN)]
    public void Calculate_InvalidProbability_RejectsLikelihood(double probability)
    {
        Assert.Throws<ArgumentException>(() => ParameterScorer.Calculate(Rule with { ProbabilityMetric = "event.probability" }, 1, eventProbability: probability));
    }

    [Test]
    public void Calculate_OverflowingDifference_RejectsNonfiniteIntensity()
    {
        Assert.Throws<ArgumentException>(() => ParameterScorer.Calculate(Rule with { Reference = -double.MaxValue }, double.MaxValue));
    }

    [TestCase(0)]
    [TestCase(-1)]
    [TestCase(double.NaN)]
    public void Calculate_InvalidScale_RejectsRule(double scale)
    {
        Assert.Throws<ArgumentException>(() => ParameterScorer.Calculate(Rule with { Scale = scale }, 1));
    }

    [TestCase(double.PositiveInfinity)]
    [TestCase(double.NaN)]
    public void Calculate_NonfiniteValue_RejectsInput(double value)
    {
        Assert.Throws<ArgumentException>(() => ParameterScorer.Calculate(Rule, value));
    }
}
