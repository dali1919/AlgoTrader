using System.Text.Json;
using AlgoTrader.Ensemble.ML;
using AlgoTrader.MachineLearning;
using NUnit.Framework;

namespace AlgoTrader.Fundamental.ML.Tests;

[TestFixture]
public sealed class LightGbmMetaTests
{
    private static readonly DateTimeOffset Start = DateTimeOffset.Parse("2015-01-01T00:00:00Z");

    internal static LightGbmMetaOptions Options() => new(Context: [new("VIX", "index-points", 2)],
        NumberOfLeaves: 15, NumberOfIterations: 60, MinimumExampleCountPerLeaf: 5,
        Partition: new LearnedEnsembleOptions(MinimumClassSupport: 5, MinimumTrainingDates: 60,
            MinimumCalibrationRows: 30, MinimumCalibrationDates: 20));

    internal static LightGbmMetaInput Input(int index, DateTimeOffset? date = null, bool? highVix = null)
    {
        var decision = date ?? Start.AddDays(index);
        var technicalClass = index % 3;
        var fundamentalClass = index / 3 % 3;
        double[] Probabilities(int label) => Enumerable.Range(0, 3).Select(value => value == label ? .8 : .1).ToArray();
        var technical = new MulticlassEngineSignal("Technical", "t", "AAPL", "target", 63, "USD", ["Down", "Stable", "Up"],
            decision, decision.AddDays(-1), Probabilities(technicalClass));
        return new(technical, technical with { Engine = "Fundamental", ModelId = "f", Probabilities = Probabilities(fundamentalClass) },
            "Equity", [new("VIX", "index-points", (highVix ?? index % 2 == 0) ? 35 : 12, decision.AddHours(-1), decision.AddHours(-1), "vix-capture")], "OutOfSample");
    }

    internal static LightGbmMetaModel Model()
    {
        var rows = Enumerable.Range(0, 360).Select(index => new LightGbmMetaRow(Input(index), Start.AddDays(index + 3),
            index % 2 == 0 ? index / 3 % 3 : index % 3)).ToArray();
        return new LightGbmMetaTrainer().Train(rows, Options(), Start.AddDays(400), ["AAPL"]);
    }

    [Test]
    public void Train_ContextDependentExperts_ChangesDominantExpertAndReplaysSavedPipeline()
    {
        var model = Model();
        var reopened = JsonSerializer.Deserialize<LightGbmMetaModel>(JsonSerializer.Serialize(model))!;
        var predictor = new LightGbmMetaPredictor(reopened);
        var date = Start.AddDays(500);
        var high = LightGbmMetaFeatures.CreateSnapshot(Input(2, date, true), Options(), date);
        var low = LightGbmMetaFeatures.CreateSnapshot(Input(2, date, false), Options(), date);

        var highPrediction = predictor.Predict(high);
        var lowPrediction = predictor.Predict(low);

        Assert.That(Array.IndexOf(highPrediction.Probabilities, highPrediction.Probabilities.Max()), Is.EqualTo(0));
        Assert.That(Array.IndexOf(lowPrediction.Probabilities, lowPrediction.Probabilities.Max()), Is.EqualTo(2));
        Assert.That(highPrediction.Probabilities.Sum(), Is.EqualTo(1).Within(1e-9));
        Assert.That(new LightGbmMetaPredictor(model).Predict(high).Probabilities, Is.EqualTo(highPrediction.Probabilities));
    }

    [Test]
    public void CreateSnapshot_FutureContextOrWrongUnit_RejectsLeakageAndScaleConfusion()
    {
        var input = Input(20);
        var future = input.Context[0] with { AvailableAt = input.Technical.DecisionAt.AddDays(1) };

        Assert.Throws<ArgumentException>(() => LightGbmMetaFeatures.CreateSnapshot(input with { Context = [future] }, Options(), input.Technical.DecisionAt));
        Assert.Throws<ArgumentException>(() => LightGbmMetaFeatures.CreateSnapshot(input with
        {
            Context = [input.Context[0] with { Unit = "percent" }]
        }, Options(), input.Technical.DecisionAt));
    }

    [Test]
    public void CreateSnapshot_MissingContext_StoresExplicitMissingMask()
    {
        var input = Input(20) with { Context = [] };

        var snapshot = LightGbmMetaFeatures.CreateSnapshot(input, Options(), input.Technical.DecisionAt);

        Assert.That(snapshot.Values[7], Is.Zero);
        Assert.That(snapshot.Values[8], Is.Zero);
    }

    [Test]
    public void Train_InSampleExternalOrFutureLabels_RejectsInvalidTrainingEvidence()
    {
        var rows = Enumerable.Range(0, 360).Select(index => new LightGbmMetaRow(Input(index), Start.AddDays(index + 3), index % 3)).ToArray();

        Assert.Throws<ArgumentException>(() => new LightGbmMetaTrainer().Train(rows, Options(), Start.AddDays(400), ["MSFT"]));
        Assert.Throws<ArgumentException>(() => new LightGbmMetaTrainer().Train([rows[0] with { Input = Input(0) with { Origin = "InSample" } }], Options(), Start.AddDays(400), ["AAPL"]));
        Assert.Throws<ArgumentException>(() => new LightGbmMetaTrainer().Train([rows[0] with { LabelAvailableAt = Start.AddDays(401) }], Options(), Start.AddDays(400), ["AAPL"]));
    }

    [Test]
    public void Predict_MissingFundamental_ExplicitlyFallsBackToTechnical()
    {
        var model = Model();
        var input = Input(2, Start.AddDays(500)) with { Fundamental = null };
        var snapshot = LightGbmMetaFeatures.CreateSnapshot(input, Options(), input.Technical.DecisionAt);

        var prediction = new LightGbmMetaPredictor(model).Predict(snapshot);

        Assert.That(prediction.Mode, Is.EqualTo("TechnicalOnlyMissingFundamental"));
        Assert.That(prediction.Probabilities, Is.EqualTo(input.Technical.Probabilities));
        Assert.Throws<ArgumentException>(() => new LightGbmMetaPredictor(model with { Id = "tampered" }));
    }
    [Test]
    public void Train_CalibrationLabelPermutation_DoesNotChangeNativeTreePredictions()
    {
        var rows = Enumerable.Range(0, 360).Select(index => new LightGbmMetaRow(Input(index), Start.AddDays(index + 3),
            index % 2 == 0 ? index / 3 % 3 : index % 3)).ToArray();
        var original = new LightGbmMetaTrainer().Train(rows, Options(), Start.AddDays(400), ["AAPL"]);
        var changedRows = rows.Select((row, index) => index >= 270 ? row with { Class = (row.Class + 1) % 3 } : row).ToArray();
        var changed = new LightGbmMetaTrainer().Train(changedRows, Options(), Start.AddDays(400), ["AAPL"]);
        var input = Input(2, Start.AddDays(500));
        var snapshot = LightGbmMetaFeatures.CreateSnapshot(input, Options(), input.Technical.DecisionAt);

        var first = new LightGbmMetaPredictor(original).Predict(snapshot);
        var second = new LightGbmMetaPredictor(changed).Predict(snapshot);

        Assert.That(second.RawProbabilities, Is.EqualTo(first.RawProbabilities));
        Assert.That(changed.TrainingClassCounts, Is.EqualTo(original.TrainingClassCounts));
    }

    [Test]
    public void Predict_WrongTargetStaleContextOrMalformedMask_RejectsIncompatibleInputs()
    {
        var model = Model();
        var input = Input(2, Start.AddDays(500));
        var other = input with { Technical = input.Technical with { TargetId = "other" },
            Fundamental = input.Fundamental! with { TargetId = "other" } };
        var snapshot = LightGbmMetaFeatures.CreateSnapshot(input, Options(), input.Technical.DecisionAt);
        var invalid = snapshot with { Values = snapshot.Values.ToArray() };
        invalid.Values[6] = 2;
        invalid = invalid with { Id = invalid.ContentId() };

        Assert.Throws<ArgumentException>(() => new LightGbmMetaPredictor(model).Predict(
            LightGbmMetaFeatures.CreateSnapshot(other, Options(), other.Technical.DecisionAt)));
        Assert.Throws<ArgumentException>(() => new LightGbmMetaPredictor(model).Predict(invalid));
        Assert.Throws<ArgumentException>(() => LightGbmMetaFeatures.CreateSnapshot(input with
        {
            Context = [input.Context[0] with { AvailableAt = input.Technical.DecisionAt.AddDays(-3), ObservedAt = input.Technical.DecisionAt.AddDays(-3) }]
        }, Options(), input.Technical.DecisionAt));
    }

    [Test]
    public void Train_MissingClassDuplicateRowsOrUnobservedContext_RejectsUnsupportedEstimation()
    {
        var rows = Enumerable.Range(0, 360).Select(index => new LightGbmMetaRow(Input(index), Start.AddDays(index + 3), index % 3)).ToArray();

        Assert.Throws<ArgumentException>(() => new LightGbmMetaTrainer().Train(rows.Where(row => row.Class != 2).ToArray(), Options(), Start.AddDays(400), ["AAPL"]));
        Assert.Throws<ArgumentException>(() => new LightGbmMetaTrainer().Train(rows.Append(rows[0]).ToArray(), Options(), Start.AddDays(400), ["AAPL"]));
        Assert.Throws<ArgumentException>(() => new LightGbmMetaTrainer().Train(rows.Select(row => row with { Input = row.Input with { Context = [] } }).ToArray(), Options(), Start.AddDays(400), ["AAPL"]));
    }

    [Test]
    public void Train_DifferentDeclaredExpertHorizons_PreservesInputsAndPredictsSeparateOutputTarget()
    {
        var classes = new[] { "Down", "Stable", "Up" };
        var settings = Options() with
        {
            TechnicalTarget = new("technical-1m", 21, "USD", ["StrongDown", "Down", "Stable", "Up", "StrongUp"]),
            FundamentalTarget = new("fundamental-12m", 252, "USD", classes),
            OutputTarget = new("aggregate-3m", 63, "USD", classes)
        };
        LightGbmMetaInput Mixed(int index, DateTimeOffset? date = null)
        {
            var input = Input(index, date);
            return input with
            {
                Technical = input.Technical with { TargetId = "technical-1m", HorizonSessions = 21,
                    ClassOrder = settings.TechnicalTarget.ClassOrder, Probabilities = [.1, .1, .1, .1, .6] },
                Fundamental = input.Fundamental! with { TargetId = "fundamental-12m", HorizonSessions = 252 }
            };
        }
        var rows = Enumerable.Range(0, 360).Select(index => new LightGbmMetaRow(Mixed(index), Start.AddDays(index + 100), index % 3)).ToArray();

        var model = new LightGbmMetaTrainer().Train(rows, settings, Start.AddDays(500), ["AAPL"]);
        var input = Mixed(2, Start.AddDays(600));
        var snapshot = LightGbmMetaFeatures.CreateSnapshot(input, settings, input.Technical.DecisionAt);
        var prediction = new LightGbmMetaPredictor(model).Predict(snapshot);

        Assert.That(model.TargetId, Is.EqualTo("aggregate-3m"));
        Assert.That(model.HorizonSessions, Is.EqualTo(63));
        Assert.That(input.Fundamental!.HorizonSessions, Is.EqualTo(252));
        Assert.That(prediction.Probabilities, Has.Length.EqualTo(3));
        var missing = LightGbmMetaFeatures.CreateSnapshot(input with { Fundamental = null }, settings, input.Technical.DecisionAt);
        Assert.Throws<InvalidOperationException>(() => new LightGbmMetaPredictor(model).Predict(missing));
    }

    [Test]
    public void CreateSnapshot_ConcurrentMarketRegimes_UsesSeparateFlagsWithoutOrdinalEncoding()
    {
        var input = Input(20);
        var settings = Options() with { Categories = [new("MarketRegime", ["Bull", "Bear", "HighInflation", "RateHike"], 5)] };
        input = input with { Categories = [new("MarketRegime", ["HighInflation", "RateHike"], input.Technical.DecisionAt.AddDays(-1), input.Technical.DecisionAt.AddDays(-1), "regime-model")] };

        var snapshot = LightGbmMetaFeatures.CreateSnapshot(input, settings, input.Technical.DecisionAt);
        var names = LightGbmMetaFeatures.Names(input.Technical.ClassOrder, settings);

        Assert.That(snapshot.Values[Array.IndexOf(names, "MarketRegime.HighInflation")], Is.EqualTo(1));
        Assert.That(snapshot.Values[Array.IndexOf(names, "MarketRegime.RateHike")], Is.EqualTo(1));
        Assert.That(snapshot.Values[Array.IndexOf(names, "MarketRegime.Bear")], Is.Zero);
        Assert.Throws<ArgumentException>(() => LightGbmMetaFeatures.CreateSnapshot(input with
        {
            Categories = [input.Categories![0] with { Values = ["invented-regime"] }]
        }, settings, input.Technical.DecisionAt));
    }

    [Test]
    public void CreateSnapshot_HistoricalContextCapture_PreservesActualObservationAndRequiresExplicitPolicy()
    {
        var input = Input(20);
        var observed = input.Technical.DecisionAt.AddYears(10);
        input = input with { Context = [input.Context[0] with { ObservedAt = observed }] };

        Assert.Throws<ArgumentException>(() => LightGbmMetaFeatures.CreateSnapshot(input, Options(), observed));
        var reconstructed = LightGbmMetaFeatures.CreateSnapshot(input,
            Options() with { ContextKnowledgeMode = "HistoricalReconstruction" }, observed);

        Assert.That(reconstructed.RecordedAt, Is.EqualTo(observed));
        Assert.That(input.Context[0].ObservedAt, Is.EqualTo(observed));
        Assert.That(reconstructed.SchemaId, Is.Not.EqualTo(LightGbmMetaFeatures.SchemaId(input.Technical.ClassOrder,
            Options(), input.Technical.TargetId, input.Technical.HorizonSessions, input.Technical.Currency)));
    }

}
