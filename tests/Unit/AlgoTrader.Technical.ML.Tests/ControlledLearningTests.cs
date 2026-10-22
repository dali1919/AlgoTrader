using System.Text.Json;
using AlgoTrader.Technical.ML;
using NUnit.Framework;

namespace AlgoTrader.Technical.ML.Tests;

public sealed class ControlledLearningTests
{
    [TestCase("Baseline")]
    [TestCase("Fixed")]
    [TestCase("AdaptivePi")]
    public void Train_ThreeModes_LearnAndRoundTrip(string mode)
    {
        var (features, labels) = Data();
        var options = new ControlledTrainingOptions(Mode: mode, Blocks: 12, StepsPerBlock: 5);

        var model = ControlledSoftmaxTrainer.Train(features, labels, 3, 1919, options);
        var restored = JsonSerializer.Deserialize<ControlledSoftmaxModel>(JsonSerializer.Serialize(model))!;

        Assert.That(model.Trace, Has.Length.EqualTo(12));
        Assert.That(model.Trace.Last().CrossEntropy, Is.LessThan(model.Trace.First().CrossEntropy));
        Assert.That(features.Select((row, i) => Array.IndexOf(restored.Predict(row), restored.Predict(row).Max()) == labels[i]).Count(value => value), Is.GreaterThan(90));
        foreach (var row in features)
        {
            Assert.That(restored.Predict(row), Is.EqualTo(model.Predict(row)));
            Assert.That(restored.Predict(row).Sum(), Is.EqualTo(1).Within(1e-12));
        }
        if (mode == "Baseline")
        {
            Assert.That(model.Trace.All(row => row.Penalty == 0), Is.True);
        }
    }

    [Test]
    public void Gradient_ProbabilityPenalty_MatchesFiniteDifferences()
    {
        double[][] x = [[1, -.5, 1], [-.2, .7, 1]];
        double[][] weights = [[.1, .2, .3], [-.2, .1, -.1], [.3, -.2, .1]];
        double[][] anchor = [[.2, .3, .5], [.6, .2, .2]];
        int[] labels = [2, 0];

        var result = ControlledSoftmaxTrainer.ObjectiveGradient(x, labels, anchor, weights, .03, .002, .01);

        for (var c = 0; c < 3; c++)
        {
            for (var j = 0; j < 3; j++)
            {
                const double step = 1e-6;
                weights[c][j] += step;
                var upper = ControlledSoftmaxTrainer.ObjectiveGradient(x, labels, anchor, weights, .03, .002, .01).Loss;
                weights[c][j] -= 2 * step;
                var lower = ControlledSoftmaxTrainer.ObjectiveGradient(x, labels, anchor, weights, .03, .002, .01).Loss;
                weights[c][j] += step;

                Assert.That(result.Gradient[c][j], Is.EqualTo((upper - lower) / (2 * step)).Within(1e-7));
            }
        }
    }

    [Test]
    public void Controller_SaturationAndRecovery_DoesNotWindUp()
    {
        var options = new ControlledTrainingOptions(InitialPenalty: 0, ProportionalGain: .01,
            IntegralGain: .01, MaximumPenalty: .02, Smoothing: 1);
        var controller = new StabilityPiController(options);

        for (var i = 0; i < 100; i++)
        {
            Assert.That(controller.Update(options.Budget * 100), Is.EqualTo(.02));
        }
        var released = controller.Update(0);

        Assert.That(released, Is.Zero);
        Assert.Throws<ArgumentException>(() => controller.Update(double.NaN));
    }

    [Test]
    public void Train_SameSeedAndZeroFixedPenalty_ReproducesBaseline()
    {
        var (features, labels) = Data();
        var options = new ControlledTrainingOptions(Mode: "Baseline", Blocks: 4);

        var baseline = ControlledSoftmaxTrainer.Train(features, labels, 3, 7, options);
        var zero = ControlledSoftmaxTrainer.Train(features, labels, 3, 7, options with
        {
            Mode = "Fixed",
            FixedPenalty = 0
        });

        Assert.That(zero.Weights, Is.EqualTo(baseline.Weights));
        Assert.That(zero.Mean, Is.EqualTo(baseline.Mean));
    }

    [Test]
    public void Train_HugeStep_BacktracksAndKeepsFiniteModel()
    {
        var (features, labels) = Data();

        var model = ControlledSoftmaxTrainer.Train(features, labels, 3, 7,
            new ControlledTrainingOptions(Mode: "Fixed", Blocks: 4, StepSize: 1e8));

        Assert.That(model.Trace.Sum(row => row.Backtracks), Is.GreaterThan(0));
        Assert.That(model.Predict(features[0]).All(double.IsFinite), Is.True);
    }

    [Test]
    public void Options_InvalidValues_RejectBeforeTraining()
    {
        var options = new ControlledTrainingOptions();
        ControlledTrainingOptions[] invalid = [options with { Mode = "PID" },
            options with { Budget = 0 },
            options with { StepSize = double.NaN },
            options with { Blocks = 0 },
            options with { StepsPerBlock = 0 },
            options with { Smoothing = 0 },
            options with { MaximumPenalty = -1 },
            options with { InitialPenalty = 2 },
            options with { ProportionalGain = -1 },
            options with { IntegralGain = double.PositiveInfinity },
            options with { FixedPenalty = -1 },
            options with { L2 = -1 },
            options with { FeatureClip = 0 },
            options with { WarmupBlocks = -1 }];

        foreach (var item in invalid)
        {
            Assert.Throws<ArgumentException>(item.Validate);
        }
    }

    [Test]
    public void Train_InvalidData_RejectsMissingClassesAndNonfiniteFeatures()
    {
        var (features, labels) = Data();

        Assert.Throws<ArgumentException>(() => ControlledSoftmaxTrainer.Train(features, labels, 4, 1, new()));
        features[0][0] = float.NaN;
        Assert.Throws<ArgumentException>(() => ControlledSoftmaxTrainer.Train(features, labels, 3, 1, new()));
    }

    [TestCase("Baseline")]
    [TestCase("Fixed")]
    [TestCase("AdaptivePi")]
    public void NativeTrainer_ControlledModes_PreservePurgingAndArtifactIntegrity(string mode)
    {
        var protocol = new TechnicalTrendProtocol("Short", 5, [-.05, .05], Classes: ["Down", "Flat", "Up"],
            MinimumClassSupport: 5, Training: new(Stability: new(Mode: mode, Blocks: 5)), Calibration: new(Enabled: false));
        TechnicalMlRow Row(int i) => new("A", DateTimeOffset.UnixEpoch.AddDays(i),
            Enumerable.Range(0, TechnicalMlDataset.FeatureCount).Select(j => (float)(i % 3 + j * .01)).ToArray(),
            DateTimeOffset.UnixEpoch.AddDays(i + 5), new[] { -.1, 0, .1 }[i % 3], i % 3 == 2);
        var split = new TechnicalMlSplit(Enumerable.Range(0, 120).Select(Row).ToArray(),
            Enumerable.Range(200, 60).Select(Row).ToArray(), Enumerable.Range(400, 30).Select(Row).ToArray(),
            DateTimeOffset.UnixEpoch.AddDays(200), DateTimeOffset.UnixEpoch.AddDays(400));

        var model = new TechnicalTrendTrainer().Train(split, protocol, TechnicalMlAlgorithm.LogisticRegression, "controlled-test");
        var restored = JsonSerializer.Deserialize<TechnicalTrendModel>(JsonSerializer.Serialize(model))!;
        var predictor = new TechnicalTrendPredictor();

        Assert.That(predictor.PredictMany(restored, split.Test), Has.Length.EqualTo(30));
        Assert.Throws<ArgumentException>(() => predictor.PredictMany(restored with { Pipeline = [0] }, split.Test));
        Assert.Throws<ArgumentException>(() => predictor.PredictMany(restored, split.Train));
        Assert.Throws<ArgumentException>(() => new TechnicalTrendTrainer().Train(split, protocol, TechnicalMlAlgorithm.LightGbm, "bad"));
        var changedCalibration = split with
        {
            Calibration = split.Calibration.Select(row => row with { ForwardReturn = -row.ForwardReturn }).ToArray()
        };
        var second = new TechnicalTrendTrainer().Train(changedCalibration, protocol, TechnicalMlAlgorithm.LogisticRegression, "changed");
        Assert.That(second.Pipeline, Is.EqualTo(model.Pipeline), "Calibration labels must not enter controller or optimizer.");
    }

    private static (float[][] Features, int[] Labels) Data()
    {
        var labels = Enumerable.Range(0, 120).Select(i => i % 3).ToArray();
        var features = labels.Select((label, i) => new[] { (float)(label - 1), (float)((label - 1) * (label - 1)), i % 2 * .01f }).ToArray();
        return (features, labels);
    }
}
