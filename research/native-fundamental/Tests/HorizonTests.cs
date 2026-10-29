using System.Text.Json;
using AlgoTrader.MachineLearning;
using AlgoTrader.Technical.ML;
using NativeFundamental;
using NUnit.Framework;

namespace NativeFundamentalTests;

public sealed class HorizonTests
{
    [TestCase("Medium", 63)]
    [TestCase("Long", 252)]
    public void Train_ExplicitHorizon_ReproducesMatchingNativeAndRejectsAnotherTarget(string horizon, int sessions)
    {
        var protocol = CorporateHorizon.Resolve(JsonDocument.Parse("{\"id\":\"native-medium-long-corporate-ablation-v1\"}").RootElement, horizon);
        var start = DateTimeOffset.Parse("2020-01-01T20:00:00Z");
        var returns = horizon == "Medium" ? new[] { -.2, -.1, 0, .1, .2 } : [-.5, -.2, 0, .2, .5];
        var rows = Enumerable.Range(0, 2000).Select(index => new TechnicalMlRow("SYNTHETIC", start.AddDays(index),
            Enumerable.Range(0, 50).Select(column => (float)Math.Sin(index * (column + 1) * .13)).ToArray(),
            start.AddDays(index + sessions), returns[index % 5], returns[index % 5] > 0)).ToArray();
        var split = TechnicalMlSplit.Create(rows, start.AddDays(1000), start.AddDays(1700), start.AddDays(1900), start.AddDays(2000));
        var native = new TechnicalTrendTrainer().Train(split, protocol, TechnicalMlAlgorithm.LightGbm, "synthetic-only");
        AugmentedRow Convert(TechnicalMlRow row) => new(row.Symbol, row.AsOf, row.LabelEndAt!.Value,
            protocol.Classify(row.ForwardReturn!.Value), row.Features, "synthetic");
        var model = LightGbmAdapter.Train(split.Train.Select(Convert).ToArray(), split.Calibration.Select(Convert).ToArray(),
            split.CalibrationStart, split.TestStart, "Combined", TechnicalMlDataset.FeatureNames.ToArray(), protocol);
        model = ResearchJson.Decode<AugmentedModel>(ResearchJson.Encode(model));

        var expected = new TechnicalTrendPredictor().PredictMany(native, split.Test);
        var actual = LightGbmAdapter.Predict(model, split.Test.Select(Convert).ToArray(), protocol);
        Assert.That(model.TargetId, Is.EqualTo(protocol.TargetId));
        Assert.That(model.HorizonSessions, Is.EqualTo(sessions));
        Assert.That(actual.SelectMany((values, index) => values.Select((value, label) => Math.Abs(value - expected[index][label]))).Max(), Is.LessThan(1e-12));
        var wrong = new TechnicalTrendProtocol("Short", 5, [-.03, -.01, .01, .03]);
        Assert.Throws<ArgumentException>(() => LightGbmAdapter.Predict(model, split.Test.Select(Convert).ToArray(), wrong));
        Assert.Throws<ArgumentException>(() => LightGbmAdapter.Predict(model, split.Test.Select(Convert).ToArray()));
    }

    [Test]
    public void ComputeId_LegacyShortArtifact_PreservesOriginalIdentity()
    {
        var at = DateTimeOffset.Parse("2024-01-01T00:00:00Z");
        var model = new AugmentedModel(string.Empty, "Technical", ["A"], [1, 2], 1, at, at.AddDays(1), "train", "calibration");
        var original = MlContentIdentity.Compute(new
        {
            model.Id, model.Variant, model.FeatureNames, model.Pipeline, model.InverseTemperature,
            model.TrainingKnowledgeThrough, model.CalibrationKnowledgeThrough, model.TrainingSha256, model.CalibrationSha256
        });

        Assert.That(AugmentedModel.ComputeId(model), Is.EqualTo(original));
    }

    [TestCase("Medium")]
    [TestCase("Long")]
    public void Split_UnmaturedTail_PreservesExplicitNoMatureLabels(string horizon)
    {
        var protocol = CorporateHorizon.Resolve(JsonDocument.Parse("{\"id\":\"native-medium-long-corporate-ablation-v1\"}").RootElement, horizon);
        var first = DateTimeOffset.Parse("2020-01-01T20:00:00Z");
        var bars = Enumerable.Range(0, 1000).Select(index => new TechnicalMlBar(DateOnly.FromDateTime(first.AddDays(index).UtcDateTime),
            first.AddDays(index), 100, 101, 99, 100, 1000)).ToArray();
        var rows = TechnicalMlDataset.Build(new("A", "SplitAdjustedOHLCNoDividends", bars), protocol.ReturnProtocol);
        var split = TechnicalMlSplit.Create(rows, first.AddDays(500), first.AddDays(980), first.AddDays(1000), first.AddDays(1000));

        Assert.That(CorporateHorizon.Status(split), Is.EqualTo("NoMatureLabels"));
    }

    [Test]
    public void Resolve_ConflictingRegisteredBoundaries_Refuses()
    {
        var specification = JsonDocument.Parse("{\"id\":\"native-medium-long-corporate-ablation-v1\",\"horizons\":[{\"name\":\"Medium\",\"horizonSessions\":5,\"boundaries\":[-0.03,-0.01,0.01,0.03],\"blockSessions\":20}]}").RootElement;

        Assert.Throws<ArgumentException>(() => CorporateHorizon.Resolve(specification, "Medium"));
    }

    [Test]
    public void Resolve_UnsupportedOrImplicitMultiHorizon_Refuses()
    {
        var specification = JsonDocument.Parse("{\"id\":\"native-medium-long-corporate-ablation-v1\"}").RootElement;

        Assert.Throws<ArgumentException>(() => CorporateHorizon.Resolve(specification, null));
        Assert.Throws<ArgumentException>(() => CorporateHorizon.Resolve(specification, "Short"));
    }
}
