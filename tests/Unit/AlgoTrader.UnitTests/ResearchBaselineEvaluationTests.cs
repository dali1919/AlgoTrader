using AlgoTrader.Prediction;

namespace AlgoTrader.UnitTests;

public sealed class ResearchBaselineEvaluationTests
{
    [Test]
    public void Evaluate_TiedProbabilities_ReportsIndependentReferenceScoresAndOrderInvariantPrecision()
    {
        var rows = Rows();

        var metrics = ResearchBaselineEvaluation.Evaluate(rows);
        var reversed = ResearchBaselineEvaluation.Evaluate(rows.Reverse().ToArray());

        Assert.That(metrics.Brier, Is.EqualTo(0.25));
        Assert.That(metrics.GlobalBaselineBrier, Is.EqualTo(0.34).Within(1e-12));
        Assert.That(metrics.AssetBaselineBrier, Is.EqualTo(0.5));
        Assert.That(metrics.AveragePrecision, Is.EqualTo(0.5));
        Assert.That(reversed.AveragePrecision, Is.EqualTo(metrics.AveragePrecision));
        Assert.That(metrics.Calibration.Sum(bin => bin.Count), Is.EqualTo(2));
    }

    [Test]
    public void Evaluate_NoPositiveAndPerfectReference_LeavesUndefinedMetricsNull()
    {
        var rows = Rows().Select(row => row with { Outcome = false, GlobalBaseline = 0, AssetBaseline = 0 }).ToArray();

        var metrics = ResearchBaselineEvaluation.Evaluate(rows);

        Assert.That(metrics.AveragePrecision, Is.Null);
        Assert.That(metrics.GlobalSkill, Is.Null);
        Assert.That(metrics.AssetSkill, Is.Null);
        Assert.Throws<ArgumentException>(() => ResearchBaselineEvaluation.Evaluate([]));
        Assert.Throws<ArgumentException>(() => ResearchBaselineEvaluation.Evaluate([rows[0] with { Probability = double.NaN }]));
    }

    [Test]
    public void Estimate_CrossAssetTiesAndConstantDifference_PreservesBlocksAndDeterministicInterval()
    {
        var rows = Rows().Select(row => row with { Outcome = false, Probability = 0.5, GlobalBaseline = 0 }).ToArray();

        var interval = ResearchBaselineBootstrap.Estimate(rows, 1, 100);
        var reversed = ResearchBaselineBootstrap.Estimate(rows.Reverse().ToArray(), 1, 100);

        Assert.That(interval.LowerBrierDifference, Is.EqualTo(0.25));
        Assert.That(interval.UpperBrierDifference, Is.EqualTo(0.25));
        Assert.That(reversed, Is.EqualTo(interval));
        Assert.Throws<ArgumentException>(() => ResearchBaselineBootstrap.Estimate(rows, 0));
        Assert.Throws<ArgumentException>(() => ResearchBaselineBootstrap.Estimate(rows, 1, 0));
        Assert.Throws<ArgumentException>(() => ResearchBaselineBootstrap.Estimate([], 1, 100));
    }

    private static ResearchBaselinePrediction[] Rows() =>
    [
        new("SPY", DateTimeOffset.Parse("2020-01-02T23:59:00Z"), "model", 0.5, 0.2, 0, true),
        new("QQQ", DateTimeOffset.Parse("2020-01-02T23:59:00Z"), "model", 0.5, 0.2, 0, false)
    ];
}
