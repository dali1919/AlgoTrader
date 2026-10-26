using AlgoTrader.Fundamental.Features;
using AlgoTrader.Fundamental.ML;
using NUnit.Framework;

namespace AlgoTrader.Fundamental.ML.Tests;

[TestFixture]
public sealed class FundamentalTrainerTests
{
    private static readonly DateTimeOffset Start = DateTimeOffset.Parse("2015-01-01T00:00:00Z");

    private static FundamentalTrainingRow Row(int index)
    {
        var snapshot = new FundamentalFeatureSnapshot(string.Empty, "asset", Start.AddDays(index), "fixture",
            ["Signal", "Optional"], [index % 3 - 1, index % 5 == 0 ? null : index % 3], [1, 1],
            FundamentalKnowledgeMode.HistoricalReconstruction, []);
        snapshot = snapshot with { Id = FundamentalFeatureSnapshot.ComputeId(snapshot) };
        return new(snapshot, Start.AddDays(index + 1), index % 3);
    }

    private static FundamentalTrainingOptions Options() => new("target", 5, "USD", ["Down", "Stable", "Up"],
        MinimumClassSupport: 5, MinimumCalibrationRows: 15, MinimumCalibrationDates: 10, MinimumCoverage: 0.5);

    internal static FundamentalModelArtifact CreateModel() => new FundamentalTrainer().Train(
        Enumerable.Range(0, 90).Select(Row).ToArray(), Enumerable.Range(100, 30).Select(Row).ToArray(),
        Options(), Start.AddDays(100), Start.AddDays(140));

    [Test]
    public void Train_NativeLogisticAndSerialization_ReplaysOutOfSampleProbabilities()
    {
        var train = Enumerable.Range(0, 90).Select(Row).ToArray();
        var calibration = Enumerable.Range(100, 30).Select(Row).ToArray();
        var test = Row(150).Features;

        var model = new FundamentalTrainer().Train(train, calibration, Options(), Start.AddDays(100), Start.AddDays(140));
        var json = System.Text.Json.JsonSerializer.Serialize(model);
        var reopened = System.Text.Json.JsonSerializer.Deserialize<FundamentalModelArtifact>(json)!;
        var prediction = new FundamentalPredictor().Predict(reopened, test);

        Assert.That(prediction.RawProbabilities.Sum(), Is.EqualTo(1).Within(1e-9));
        Assert.That(prediction.Signal.Probabilities.Sum(), Is.EqualTo(1).Within(1e-9));
        Assert.That(prediction.Signal.Probabilities[0], Is.GreaterThan(prediction.Signal.Probabilities[2]));
        Assert.That(reopened.Id, Is.EqualTo(model.Id));
    }

    [Test]
    public void Train_LabelCrossesCalibration_RejectsLeakage()
    {
        var train = Enumerable.Range(0, 90).Select(Row).ToArray();
        train[^1] = train[^1] with { LabelAvailableAt = Start.AddDays(100) };

        Assert.Throws<ArgumentException>(() => new FundamentalTrainer().Train(train,
            Enumerable.Range(100, 30).Select(Row).ToArray(), Options(), Start.AddDays(100), Start.AddDays(140)));
    }

    [Test]
    public void Predict_TamperedArtifact_RejectsModel()
    {
        var model = new FundamentalTrainer().Train(Enumerable.Range(0, 90).Select(Row).ToArray(),
            Enumerable.Range(100, 30).Select(Row).ToArray(), Options(), Start.AddDays(100), Start.AddDays(140));

        Assert.Throws<ArgumentException>(() => new FundamentalPredictor().Predict(model with { Id = "tampered" }, Row(150).Features));
    }

    [Test]
    public void Train_MissingClass_RejectsUnsupportedEstimation()
    {
        var train = Enumerable.Range(0, 90).Select(Row).Where(row => row.Class != 2).ToArray();

        Assert.Throws<ArgumentException>(() => new FundamentalTrainer().Train(train,
            Enumerable.Range(100, 30).Select(Row).ToArray(), Options(), Start.AddDays(100), Start.AddDays(140)));
    }
}
