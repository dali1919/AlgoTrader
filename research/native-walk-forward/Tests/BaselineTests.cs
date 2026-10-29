using AlgoTrader.Technical.ML;
using NativeWalkForward;
using NUnit.Framework;

namespace NativeWalkForwardTests;

public sealed class BaselineTests
{
    private static TechnicalMlRow Row(string symbol, int day, double target, float momentum)
    {
        var features = new float[50];
        features[11] = momentum;
        var at = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero).AddDays(day);
        return new(symbol, at, features, at.AddDays(5), target, target > 0);
    }

    [Test]
    public void Fit_FutureMaturity_RefusesReferenceLeakage()
    {
        var row = Row("A", 0, .04, .1f);

        Assert.Throws<ArgumentException>(() => MomentumReference.Fit([row], TechnicalTrendProtocol.Defaults()[0], row.LabelEndAt!.Value));
    }

    [Test]
    public void Predict_ConditionalFitCounts_HasExactSmoothedProbabilities()
    {
        var rows = new[] { Row("A", 0, .04, .1f), Row("A", 1, -.04, -.1f), Row("A", 2, .04, .1f) };
        var reference = MomentumReference.Fit(rows, TechnicalTrendProtocol.Defaults()[0], rows[^1].AsOf.AddDays(10));

        var positive = reference.Predict(rows[0]);
        var negative = reference.Predict(rows[1]);

        Assert.That(positive[4], Is.EqualTo(3d / 7).Within(1e-15));
        Assert.That(negative[0], Is.EqualTo(2d / 6).Within(1e-15));
        Assert.That(reference.Predict(Row("NEW", 3, 0, 0)), Is.All.EqualTo(.2));
    }

    [TestCase(-.02f, 0)]
    [TestCase(0f, 1)]
    [TestCase(.02f, 2)]
    public void Bucket_FixedBoundaries_UsesDeclaredInclusiveEdges(float value, int expected)
    {
        Assert.That(MomentumReference.Bucket(value), Is.EqualTo(expected));
    }

    [Test]
    public void Score_KnownDistribution_UsesMulticlassSumBrier()
    {
        var score = ProbabilityMetrics.Score([.1, .2, .3, .2, .2], 2);

        Assert.That(score.LogLoss, Is.EqualTo(-Math.Log(.3)).Within(1e-15));
        Assert.That(score.Brier, Is.EqualTo(.62).Within(1e-15));
    }

    [Test]
    public void Score_InvalidDistribution_RefusesInsteadOfRenormalizing()
    {
        Assert.Throws<ArgumentException>(() => ProbabilityMetrics.Score([.1, .2, .3, .2, .3], 2));
        Assert.Throws<ArgumentException>(() => ProbabilityMetrics.Score([double.NaN, 0, 0, 0, 1], 2));
    }

    [Test]
    public void Split_LabelCrossesBoundary_PurgesTrainingAndCalibration()
    {
        var rows = Enumerable.Range(0, 30).Select(i => Row("A", i, .04, .1f)).ToArray();
        var split = TechnicalMlSplit.Create(rows, rows[10].AsOf, rows[20].AsOf, rows[29].AsOf, rows[29].AsOf.AddDays(10));

        Assert.That(split.Train.Select(r => (r.AsOf - rows[0].AsOf).Days), Is.EqualTo(Enumerable.Range(0, 5)));
        Assert.That(split.Calibration.Select(r => (r.AsOf - rows[0].AsOf).Days), Is.EqualTo(Enumerable.Range(10, 5)));
        Assert.That(split.Test.All(r => r.AsOf >= rows[20].AsOf), Is.True);
    }
    [Test]
    public void Features_FuturePricesChanged_PreserveEarlierFrames()
    {
        var start = new DateTimeOffset(2020, 1, 1, 20, 0, 0, TimeSpan.Zero);
        var bars = Enumerable.Range(0, 300).Select(index =>
        {
            var at = start.AddDays(index);
            var close = 100 + .05 * index + Math.Sin(index / 5d);
            return new TechnicalMlBar(DateOnly.FromDateTime(at.UtcDateTime), at, close, close + 1, close - 1, close, 1000, false);
        }).ToArray();
        var original = new TechnicalMlSeries("A", "SplitAdjustedOHLCNoDividends", bars);
        var changed = original with { Bars = bars.Select((bar, index) => index < 280 ? bar : bar with
            { Open = bar.Open * 2, High = bar.High * 2, Low = bar.Low * 2, Close = bar.Close * 2 }).ToArray() };

        var first = TechnicalFeatureBuilder.Build(original);
        var second = TechnicalFeatureBuilder.Build(changed);

        for (var index = 0; index < 280 - 219; index++)
        {
            Assert.That(second[index].Features, Is.EqualTo(first[index].Features));
            Assert.That(second[index].SourceSha256, Is.EqualTo(first[index].SourceSha256));
        }
    }
}
