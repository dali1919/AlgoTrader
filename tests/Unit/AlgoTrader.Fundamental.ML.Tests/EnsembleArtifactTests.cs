using AlgoTrader.Ensemble.ML;
using AlgoTrader.MachineLearning;
using NUnit.Framework;

namespace AlgoTrader.Fundamental.ML.Tests;

[TestFixture]
public sealed class EnsembleArtifactTests
{
    [Test]
    public void Predict_WeightChosenUsingFutureLabels_RejectsInference()
    {
        var decision = DateTimeOffset.Parse("2020-01-01T00:00:00Z");
        var signal = new MulticlassEngineSignal("Technical", "id", "asset", "target", 63, "USD", ["Down", "Up"],
            decision, decision.AddDays(-10), [0.5, 0.5]);
        var model = new EnsembleWeightSelection(string.Empty, 0.5, "target", ["Down", "Up"], decision, "hash", []);
        model = model with { Id = MlContentIdentity.Compute(model) };

        Assert.Throws<ArgumentException>(() => new EnsemblePredictor().Predict(model, signal, signal with { Engine = "Fundamental" }));
    }

    [Test]
    public void Predict_TamperedWeightArtifact_RejectsInference()
    {
        var decision = DateTimeOffset.Parse("2020-01-01T00:00:00Z");
        var signal = new MulticlassEngineSignal("Technical", "id", "asset", "target", 63, "USD", ["Down", "Up"],
            decision, decision.AddDays(-10), [0.5, 0.5]);
        var model = new EnsembleWeightSelection("invalid", 0.5, "target", ["Down", "Up"], decision.AddDays(-1), "hash", []);

        Assert.Throws<ArgumentException>(() => new EnsemblePredictor().Predict(model, signal, signal));
    }
}
