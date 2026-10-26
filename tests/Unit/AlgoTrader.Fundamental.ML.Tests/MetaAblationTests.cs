using System.Text.Json;
using AlgoTrader.Ensemble.ML;
using NUnit.Framework;

namespace AlgoTrader.Fundamental.ML.Tests;

[TestFixture]
public sealed class MetaAblationTests
{
    [Test]
    public void CreateSnapshot_ExpertSubset_PreservesEvidenceAndMasksOnlyNativeFeatures()
    {
        var input = LightGbmMetaTests.Input(20);
        var options = LightGbmMetaTests.Options() with { ExpertSubset = ["Technical"] };
        var snapshot = LightGbmMetaFeatures.CreateSnapshot(input, options, input.Technical.DecisionAt);

        var masked = LightGbmMetaFeatures.ApplyExpertMask(snapshot.Values, LightGbmMetaFeatures.Names(input.Technical.ClassOrder, options), options);

        Assert.That(snapshot.Values[3], Is.GreaterThan(0));
        Assert.That(masked.Take(3), Is.EqualTo(snapshot.Values.Take(3)));
        Assert.That(masked.Skip(3).Take(4), Is.All.Zero);
        Assert.That(masked.Skip(7), Is.EqualTo(snapshot.Values.Skip(7)));
        Assert.That(snapshot.SchemaId, Is.Not.EqualTo(LightGbmMetaFeatures.CreateSnapshot(input, options with { ExpertSubset = null }, input.Technical.DecisionAt).SchemaId));
        Assert.That(JsonSerializer.Serialize(options with { ExpertSubset = null }), Does.Not.Contain("ExpertSubset"));
        Assert.Throws<ArgumentException>(() => (options with { ExpertSubset = [] }).Validate());
        Assert.Throws<ArgumentException>(() => (options with { ExpertSubset = ["Technical", "Technical"] }).Validate());
        Assert.Throws<ArgumentException>(() => (options with { ExpertSubset = ["News"] }).Validate());
        Assert.Throws<ArgumentException>(() => (options with { ExpertSubset = ["Macro"] }).Validate());
    }

    [Test]
    public void PredictMany_MaskedExpertAndFallbacks_ReplaysOriginalSinglePathExactly()
    {
        var start = LightGbmMetaTests.Input(0).Technical.DecisionAt;
        var rows = Enumerable.Range(0, 360).Select(i => new LightGbmMetaRow(LightGbmMetaTests.Input(i), start.AddDays(i + 3), i % 3)).ToArray();
        var options = LightGbmMetaTests.Options() with { Context = [], ExpertSubset = ["Technical"] };
        rows = rows.Select(row => row with { Input = row.Input with { Context = [] } }).ToArray();
        var model = new LightGbmMetaTrainer().Train(rows, options, start.AddDays(400), ["AAPL"]);
        var predictor = new LightGbmMetaPredictor(model);
        var input = LightGbmMetaTests.Input(500) with { Context = [] };
        var changed = input with { Fundamental = input.Fundamental! with { Probabilities = [.99, .005, .005] } };
        var snapshots = new[] { input, changed, input with { Fundamental = null } }.Select(value => LightGbmMetaFeatures.CreateSnapshot(value, options, value.Technical.DecisionAt)).ToArray();

        var predictions = predictor.PredictMany(snapshots);

        Assert.That(predictions[0].Probabilities, Is.EqualTo(predictions[1].Probabilities));
        Assert.That(predictions.SelectMany(value => value.Probabilities), Is.EqualTo(snapshots.SelectMany(value => predictor.Predict(value).Probabilities)));
        Assert.That(predictions.SelectMany(value => value.RawProbabilities), Is.EqualTo(snapshots.SelectMany(value => predictor.Predict(value).RawProbabilities)));
        Assert.That(predictions[2].Mode, Is.EqualTo("TechnicalOnlyMissingFundamental"));
        Assert.That(predictor.PredictMany([]), Is.Empty);
    }
}
