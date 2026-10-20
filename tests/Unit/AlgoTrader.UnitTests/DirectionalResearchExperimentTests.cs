using System.Text.Json;
using AlgoTrader.Domain;
using AlgoTrader.Prediction;

namespace AlgoTrader.UnitTests;

public sealed class DirectionalResearchExperimentTests
{
    [Test]
    public void Run_ChronologicalMultiAssetExperiment_PreservesProbabilitySimplexAndAuditArtifacts()
    {
        var series = DirectionalResearchDatasetTests.Series();
        var second = series with
        {
            Symbol = "QQQ",
            InstrumentId = "qqq"
        };
        var fold = Fold(series);

        var result = DirectionalResearchExperiment.Run([series, second], [fold], Protocol(), series.Points[^1].DecisionAtUtc);
        var replay = DirectionalResearchExperiment.Run([second, series], [fold], Protocol(), series.Points[^1].DecisionAtUtc);

        Assert.That(result.Id, Is.EqualTo(replay.Id));
        Assert.That(result.Models, Has.Length.EqualTo(1));
        Assert.That(result.Models[0].KnowledgeLimits.Values.All(time => time < fold.TestStart), Is.True);
        Assert.That(result.Predictions.All(row => row.AsOf >= fold.TestStart && row.AsOf < fold.TestEnd
            && row.OutcomeKnownAt <= series.Points[^1].DecisionAtUtc), Is.True);
        Assert.That(result.Predictions.All(row => row.Probabilities.Length == 3
            && Math.Abs(row.Probabilities.Sum() - 1) < 1e-12 && row.Probabilities.All(value => value is >= 0 and <= 1)), Is.True);
        Assert.That(result.LatestForecasts, Has.Length.EqualTo(2));
        Assert.That(result.LatestForecasts.All(row => row.Outcome is null), Is.True);
        Assert.That(result.ByAsset.Keys, Is.EquivalentTo(new[] { "SPY", "QQQ" }));
        Assert.That(result.Metrics.Calibration, Has.Length.EqualTo(30));
        Assert.That(result.PredictiveValidation, Is.EqualTo("NotEstablished"));
        var restored = JsonSerializer.Deserialize<DirectionalResearchReport>(JsonSerializer.Serialize(result))!;
        var last = DirectionalResearchDataset.Build(series, Protocol())[^1];
        Assert.That(restored.LatestModel.Classifier.Predict(last.Features),
            Is.EqualTo(result.LatestForecasts.Single(row => row.Symbol == "SPY").Probabilities));
    }

    [Test]
    public void Run_TestFuturePerturbation_PreservesTrainingAndFirstPrediction()
    {
        var series = DirectionalResearchDatasetTests.Series();
        var changed = series with
        {
            Points = series.Points.Select((point, index) => index > 110
            ? point with
            {
                GrossWealth = point.GrossWealth * 0.5
            } : point).ToArray()
        };

        var original = DirectionalResearchExperiment.Run([series], [Fold(series)], Protocol(), series.Points[^1].DecisionAtUtc);
        var mutated = DirectionalResearchExperiment.Run([changed], [Fold(series)], Protocol(), series.Points[^1].DecisionAtUtc);

        Assert.That(mutated.Models[0].Id, Is.EqualTo(original.Models[0].Id));
        Assert.That(mutated.Predictions[0].Probabilities, Is.EqualTo(original.Predictions[0].Probabilities));
    }

    [Test]
    public void Run_InsufficientClassesOrMatureLabels_RejectsUnjustifiedResult()
    {
        var series = DirectionalResearchDatasetTests.Series(flat: true);

        Assert.Throws<InvalidOperationException>(() => DirectionalResearchExperiment.Run([series], [Fold(series)], Protocol(), series.Points[^1].DecisionAtUtc));
        Assert.Throws<InvalidOperationException>(() => DirectionalResearchExperiment.Run([DirectionalResearchDatasetTests.Series()],
            [Fold(series)], Protocol(), series.Points[30].DecisionAtUtc));
    }

    [Test]
    public void Run_InvalidFoldsAndIdentities_RejectsDuplicateEvaluation()
    {
        var series = DirectionalResearchDatasetTests.Series();

        Assert.Throws<ArgumentException>(() => DirectionalResearchExperiment.Run([series, series], [Fold(series)], Protocol(), series.Points[^1].DecisionAtUtc));
        Assert.Throws<ArgumentException>(() => DirectionalResearchExperiment.Run([series], [Fold(series), Fold(series) with { Id = "duplicate" }], Protocol(), series.Points[^1].DecisionAtUtc));
        Assert.Throws<ArgumentException>(() => DirectionalResearchExperiment.Run([series], [], Protocol(), series.Points[^1].DecisionAtUtc));
    }

    [Test]
    public void Run_ImmatureFold_RecordsSkipWithoutContaminatingLaterTraining()
    {
        var series = DirectionalResearchDatasetTests.Series();
        var early = new ResearchBaselineFold("early", series.Points[10].DecisionAtUtc, series.Points[15].DecisionAtUtc);

        var result = DirectionalResearchExperiment.Run([series], [early, Fold(series)], Protocol(), series.Points[^1].DecisionAtUtc);

        Assert.That(result.SkippedFolds, Has.Length.EqualTo(1));
        Assert.That(result.Models, Has.Length.EqualTo(1));
    }

    [Test]
    public void Fit_ThreeSeparableClasses_LearnsDistinctProbabilitiesAndStableSoftmax()
    {
        var features = new[] { -2, -1, -1.5, 0, 0.1, -0.1, 1, 2, 1.5 }
            .Select(value => new[] { value, 0, 0, 0, 0, 0, 0 }).ToArray();
        MarketDirection[] outcomes = [MarketDirection.Down, MarketDirection.Down, MarketDirection.Down,
            MarketDirection.Stable, MarketDirection.Stable, MarketDirection.Stable,
            MarketDirection.Up, MarketDirection.Up, MarketDirection.Up];

        var model = DirectionalClassifier.Fit(features, outcomes, Protocol() with
        {
            Epochs = 300
        });

        Assert.That(model.Predict(features[0])[0], Is.GreaterThan(model.Predict(features[0])[2]));
        Assert.That(model.Predict(features[7])[2], Is.GreaterThan(model.Predict(features[7])[0]));
        Assert.That(model.Predict(features[3])[1], Is.GreaterThan(model.Predict(features[3])[0]));
        Assert.That(model.Predict([10000, 0, 0, 0, 0, 0, 0]).Sum(), Is.EqualTo(1).Within(1e-12));
        Assert.That(model.Predict([-10000, 0, 0, 0, 0, 0, 0]).All(double.IsFinite), Is.True);
        Assert.Throws<ArgumentException>(() => model.Predict([double.NaN]));
        Assert.Throws<ArgumentException>(() => model.Predict([1, 2]));
        Assert.Throws<ArgumentException>(() => (model with { Scales = new double[7] }).Predict(features[0]));
        Assert.Throws<ArgumentException>(() => DirectionalClassifier.Fit([[0]], [], Protocol()));
        Assert.Throws<ArgumentException>(() => DirectionalClassifier.Fit([[double.NaN]], [MarketDirection.Down], Protocol()));
    }

    [Test]
    public void Evaluate_KnownProbabilities_ComputesMulticlassScoresAndRejectsMalformedRows()
    {
        var row = new DirectionalResearchPrediction("SPY", DateTimeOffset.UtcNow, "model", 100, 99, 101, 0.01,
            [0.2, 0.3, 0.5], [1.0 / 3, 1.0 / 3, 1.0 / 3], [0.2, 0.3, 0.5], MarketDirection.Up, DateTimeOffset.UtcNow);

        var metrics = DirectionalResearchExperiment.Evaluate([row]);

        Assert.That(metrics.Brier, Is.EqualTo(0.38).Within(1e-12));
        Assert.That(metrics.LogLoss, Is.EqualTo(-Math.Log(0.5)).Within(1e-12));
        Assert.That(metrics.Accuracy, Is.EqualTo(1));
        Assert.That(metrics.ConfusionMatrix[2][2], Is.EqualTo(1));
        Assert.Throws<ArgumentException>(() => DirectionalResearchExperiment.Evaluate([]));
        Assert.Throws<ArgumentException>(() => DirectionalResearchExperiment.Evaluate([row with { Outcome = null }]));
        Assert.Throws<ArgumentException>(() => DirectionalResearchExperiment.Evaluate([row with { Probabilities = [0.2, 0.3, 0.7] }]));
    }

    private static DirectionalResearchProtocol Protocol() => DirectionalResearchDatasetTests.Protocol();

    private static ResearchBaselineFold Fold(ResearchBaselineSeries series) => new("test",
        series.Points[100].DecisionAtUtc, series.Points[150].DecisionAtUtc);
}
