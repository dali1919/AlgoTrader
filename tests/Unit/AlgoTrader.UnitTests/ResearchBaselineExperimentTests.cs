using AlgoTrader.Domain;
using AlgoTrader.Prediction;

namespace AlgoTrader.UnitTests;

public sealed class ResearchBaselineExperimentTests
{
    [Test]
    public void Run_MultipleAssets_PreservesChronologyArtifactsAndDeterministicReplay()
    {
        var series = Series();
        var fold = Fold(series);
        var protocol = Protocol();

        var report = ResearchBaselineExperiment.Run([series, series with { Symbol = "QQQ", InstrumentId = "qqq" }],
            [fold], protocol, series.Points[^1].DecisionAtUtc);
        var replay = ResearchBaselineExperiment.Run([series with { Symbol = "QQQ", InstrumentId = "qqq" }, series],
            [fold], protocol, series.Points[^1].DecisionAtUtc);

        Assert.That(report.Models, Has.Length.EqualTo(1));
        Assert.That(report.Predictions.Length, Is.GreaterThan(0));
        Assert.That(report.Models[0].TrainingCutoff, Is.LessThan(fold.TestStart));
        Assert.That(report.Predictions.All(row => row.AsOf >= fold.TestStart && row.AsOf < fold.TestEnd), Is.True);
        Assert.That(report.Metrics.Count, Is.EqualTo(report.Predictions.Length));
        Assert.That(report.Id, Is.EqualTo(replay.Id));
        Assert.That(report.Decision, Is.EqualTo("ResearchControlsExecuted"));
    }

    [Test]
    public void Run_FuturePricesChanged_PreservesModelAndPredictionBeforeChange()
    {
        var series = Series();
        var changed = series with { Points = series.Points.Select((point, i) => i > 30
            ? point with { GrossWealth = point.GrossWealth * 0.1 } : point).ToArray() };

        var first = ResearchBaselineExperiment.Run([series], [Fold(series)], Protocol(), series.Points[^1].DecisionAtUtc);
        var second = ResearchBaselineExperiment.Run([changed], [Fold(series)], Protocol(), series.Points[^1].DecisionAtUtc);

        Assert.That(second.Models[0].Id, Is.EqualTo(first.Models[0].Id));
        Assert.That(second.Predictions[0].Probability, Is.EqualTo(first.Predictions[0].Probability));
    }

    [Test]
    public void Run_NoMaturePositiveTrainingLabels_FailsRatherThanReportingSuccess()
    {
        var series = Series() with { Points = ResearchBaselineDatasetTests.Series().Points.Select((point, i) =>
            point with { GrossWealth = 100 * Math.Exp(i * 0.001) }).ToArray() };

        Assert.Throws<InvalidOperationException>(() => ResearchBaselineExperiment.Run([series], [Fold(series)], Protocol(),
            series.Points[^1].DecisionAtUtc));
    }

    [Test]
    public void Run_OverlappingFoldsOrDuplicateAssets_RejectsDoubleCounting()
    {
        var series = Series();

        Assert.Throws<ArgumentException>(() => ResearchBaselineExperiment.Run([series], [Fold(series), Fold(series)], Protocol(), series.Points[^1].DecisionAtUtc));
        Assert.Throws<ArgumentException>(() => ResearchBaselineExperiment.Run([series, series], [Fold(series)], Protocol(), series.Points[^1].DecisionAtUtc));
    }

    [Test]
    public void Run_ImmatureFoldThenEligibleFold_RecordsExclusionAndReplaysEmbargo()
    {
        var series = Series();
        var empty = new ResearchBaselineFold("early", series.Points[6].DecisionAtUtc, series.Points[9].DecisionAtUtc);

        var report = ResearchBaselineExperiment.Run([series], [empty, Fold(series)], Protocol() with { EmbargoSessions = 2 },
            series.Points[^1].DecisionAtUtc);

        Assert.That(report.SkippedFolds, Has.Length.EqualTo(1));
        Assert.That(report.Models, Has.Length.EqualTo(1));
        Assert.That(report.PredictiveValidation, Is.EqualTo("NotEstablished"));
    }

    private static ResearchBaselineSeries Series()
    {
        var original = ResearchBaselineDatasetTests.Series();
        return original with { Points = original.Points.Select((point, i) => point with
        {
            GrossWealth = 100 * Math.Exp(i * 0.001 - (i >= 16 ? 0.3 : 0) - (i >= 26 ? 0.3 : 0))
        }).ToArray() };
    }

    private static ResearchBaselineFold Fold(ResearchBaselineSeries series) => new("test", series.Points[24].DecisionAtUtc,
        series.Points[35].DecisionAtUtc);

    private static ResearchBaselineProtocol Protocol() => new(LookbackSessions: 5, EmbargoSessions: 0,
        MinimumTrainingRows: 10, MinimumClassRows: 1, Epochs: 10);
}
