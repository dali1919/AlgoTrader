using System.Text.Json;
using AlgoTrader.Ensemble.ML;
using AlgoTrader.MachineLearning;
using NUnit.Framework;

namespace AlgoTrader.Fundamental.ML.Tests;

[TestFixture]
public sealed class LearnedEnsembleTests
{
    [Test]
    public void PredictMany_MixedNativeAndFallbackRows_MatchesSinglePredictionExactly()
    {
        var model = new LearnedEnsembleTrainer().Train(Enumerable.Range(0, 300).Select(Row).ToArray(), Options(), Start.AddDays(310), ["asset"]);
        var rows = Enumerable.Range(320, 6).Select(Row).ToArray();
        var technical = rows.Select(row => row.Technical).ToArray();
        var fundamental = rows.Select((row, index) => index == 2 ? null : row.Fundamental).ToArray();
        var predictor = new LearnedEnsemblePredictor();
        var expected = rows.Select((row, index) => predictor.Predict(model, row.Technical, fundamental[index])).ToArray();

        var actual = predictor.PredictMany(model, technical, fundamental);

        Assert.That(actual.Select(row => row.Mode), Is.EqualTo(expected.Select(row => row.Mode)));
        Assert.That(actual.SelectMany(row => row.Probabilities), Is.EqualTo(expected.SelectMany(row => row.Probabilities)));
        Assert.That(actual.SelectMany(row => row.RawProbabilities), Is.EqualTo(expected.SelectMany(row => row.RawProbabilities)));
        Assert.That(predictor.PredictMany(model, technical, new MulticlassEngineSignal?[rows.Length]).All(row => row.Mode == "TechnicalOnlyFallback"), Is.True);
        Assert.That(predictor.PredictMany(model, [], []), Is.Empty);
        Assert.Throws<ArgumentException>(() => predictor.PredictMany(model, technical, []));
        technical[^1] = technical[^1] with { TargetId = "wrong" };
        Assert.Throws<ArgumentException>(() => predictor.PredictMany(model, technical, fundamental));
    }

    private static readonly DateTimeOffset Start = DateTimeOffset.Parse("2020-01-01T21:00:00Z");

    private static EnsembleValidationRow Row(int index)
    {
        var label = index % 3;
        var technical = new MulticlassEngineSignal("Technical", "technical-model", "asset", "target", 5, "USD",
            ["Down", "Stable", "Up"], Start.AddDays(index), Start.AddDays(-1), [0.3, 0.4, 0.3]);
        var probabilities = Enumerable.Range(0, 3).Select(value => value == label ? 0.8 : 0.1).ToArray();
        var fundamental = technical with { Engine = "Fundamental", ModelId = "fundamental-model", Probabilities = probabilities };
        return new(technical, fundamental, Start.AddDays(index + 5), label);
    }

    private static LearnedEnsembleOptions Options() => new(MinimumClassSupport: 5,
        MinimumTrainingDates: 40, MinimumCalibrationRows: 30, MinimumCalibrationDates: 20);

    [Test]
    public void Train_NativeLearnedCoefficients_ReopensAndPredictsUsefulDistribution()
    {
        var rows = Enumerable.Range(0, 300).Select(Row).ToArray();

        var model = new LearnedEnsembleTrainer().Train(rows, Options(), Start.AddDays(310), ["asset"]);
        var reopened = JsonSerializer.Deserialize<LearnedEnsembleModel>(JsonSerializer.Serialize(model))!;
        var test = Row(320);
        var prediction = new LearnedEnsemblePredictor().Predict(reopened, test.Technical, test.Fundamental);

        Assert.That(prediction.Probabilities.Sum(), Is.EqualTo(1).Within(1e-9));
        Assert.That(prediction.Probabilities[test.Class], Is.GreaterThan(0.65));
        Assert.That(model.Coefficients.Length, Is.EqualTo(3));
        Assert.That(model.Coefficients.All(weights => weights.Length == 4), Is.True);
        Assert.That(model.Coefficients.SelectMany(weights => weights).Any(value => Math.Abs(value) > 0.01), Is.True);
        Assert.That(model.TrainingKnowledgeThrough, Is.LessThan(model.CalibrationStart));
        Assert.That(model.CalibrationKnowledgeThrough, Is.LessThan(Start.AddDays(310)));
        Assert.That(prediction.Mode, Is.EqualTo("LearnedFusion"));
    }

    [Test]
    public void Train_BaseModelKnowsItsOutcome_RejectsInSampleInput()
    {
        var rows = Enumerable.Range(0, 300).Select(Row).ToArray();
        rows[10] = rows[10] with { Technical = rows[10].Technical with { KnowledgeThrough = rows[10].Technical.DecisionAt } };

        Assert.Throws<ArgumentException>(() => new LearnedEnsembleTrainer().Train(rows, Options(), Start.AddDays(310), ["asset"]));
    }

    [Test]
    public void Train_ExternalIssuer_RejectsContaminatedTraining()
    {
        var rows = Enumerable.Range(0, 300).Select(Row).ToArray();

        Assert.Throws<ArgumentException>(() => new LearnedEnsembleTrainer().Train(rows, Options(), Start.AddDays(310), ["external"]));
    }

    [Test]
    public void Train_LabelAtOuterCutoff_RejectsFutureOutcome()
    {
        var rows = Enumerable.Range(0, 300).Select(Row).ToArray();
        rows[^1] = rows[^1] with { LabelAvailableAt = Start.AddDays(310) };

        Assert.Throws<ArgumentException>(() => new LearnedEnsembleTrainer().Train(rows, Options(), Start.AddDays(310), ["asset"]));
    }

    [Test]
    public void Train_MissingCoefficientClass_RejectsUnsupportedModel()
    {
        var rows = Enumerable.Range(0, 300).Select(Row).Where(row => row.Class != 2).ToArray();

        Assert.Throws<ArgumentException>(() => new LearnedEnsembleTrainer().Train(rows, Options(), Start.AddDays(310), ["asset"]));
    }

    [Test]
    public void Predict_MissingFundamental_ReturnsExplicitTechnicalFallback()
    {
        var model = new LearnedEnsembleTrainer().Train(Enumerable.Range(0, 300).Select(Row).ToArray(), Options(), Start.AddDays(310), ["asset"]);
        var test = Row(320);

        var result = new LearnedEnsemblePredictor().Predict(model, test.Technical, null);

        Assert.That(result.Mode, Is.EqualTo("TechnicalOnlyFallback"));
        Assert.That(result.Probabilities, Is.EqualTo(test.Technical.Probabilities));
    }

    [Test]
    public void Predict_TamperedModel_RejectsArtifact()
    {
        var model = new LearnedEnsembleTrainer().Train(Enumerable.Range(0, 300).Select(Row).ToArray(), Options(), Start.AddDays(310), ["asset"]);
        var test = Row(320);

        Assert.Throws<ArgumentException>(() => new LearnedEnsemblePredictor().Predict(model with { Id = "tampered" }, test.Technical, test.Fundamental));
    }

    [Test]
    public void Train_DuplicateAssetDate_RejectsRepeatedEvidence()
    {
        var rows = Enumerable.Range(0, 300).Select(Row).ToArray();

        Assert.Throws<ArgumentException>(() => new LearnedEnsembleTrainer().Train([.. rows, rows[0]], Options(), Start.AddDays(310), ["asset"]));
    }

    [Test]
    public void Train_CalibrationLabelsChanged_DoesNotChangeLearnedCoefficients()
    {
        var original = Enumerable.Range(0, 300).Select(Row).ToArray();
        var changed = original.Select((row, index) => index >= 225 ? row with { Class = (row.Class + 1) % 3 } : row).ToArray();

        var first = new LearnedEnsembleTrainer().Train(original, Options(), Start.AddDays(310), ["asset"]);
        var second = new LearnedEnsembleTrainer().Train(changed, Options(), Start.AddDays(310), ["asset"]);

        Assert.That(second.Coefficients, Is.EqualTo(first.Coefficients));
        Assert.That(second.Biases, Is.EqualTo(first.Biases));
    }

    [Test]
    public void Predict_AtMetaKnowledgeBoundary_RejectsLookAhead()
    {
        var model = new LearnedEnsembleTrainer().Train(Enumerable.Range(0, 300).Select(Row).ToArray(), Options(), Start.AddDays(310), ["asset"]);
        var row = Row(299);
        var technical = row.Technical with { DecisionAt = model.CalibrationKnowledgeThrough };
        var fundamental = row.Fundamental with { DecisionAt = model.CalibrationKnowledgeThrough };

        Assert.Throws<ArgumentException>(() => new LearnedEnsemblePredictor().Predict(model, technical, fundamental));
    }

    [Test]
    public void Build_ZeroProbabilities_ProducesFiniteUnweightedLogRatios()
    {
        var row = Row(10);
        var technical = row.Technical with { Probabilities = [1, 0, 0] };
        var fundamental = row.Fundamental with { Probabilities = [0, 1, 0] };

        var features = LearnedEnsembleFeatures.Build(technical, fundamental, 1e-12);

        Assert.That(features.Length, Is.EqualTo(4));
        Assert.That(features.All(float.IsFinite), Is.True);
    }
}
