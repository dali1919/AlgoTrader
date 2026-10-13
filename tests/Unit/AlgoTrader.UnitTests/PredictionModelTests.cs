using AlgoTrader.Prediction;
using NUnit.Framework;

namespace AlgoTrader.UnitTests;

public sealed class PredictionModelTests
{
    [Test]
    public void EventProbabilityTrainer_Train_UsesOnlyMaturedRowsInCategory()
    {
        var rows = TrainingRows();
        rows.Add(new EventFeatureRow("future", Cutoff().AddDays(7), Cutoff().AddDays(9), "policy", new[] { 1.0 }, true, 0.02));
        rows.Add(new EventFeatureRow("other-category", Cutoff().AddDays(-1), Cutoff(), "earnings", new[] { 1.0 }, true, 0.02));

        var model = EventProbabilityTrainer.Train(
            "policy",
            rows,
            Cutoff(),
            new TrainingOptions(Epochs: 500, EmbargoDays: 0, MinimumSamples: 30));

        Assert.That(model.TrainSamples, Is.EqualTo(80));
        Assert.That(model.ValidationSamples, Is.EqualTo(20));
        Assert.That(model.FeatureCount, Is.EqualTo(1));
        Assert.That(model.PositiveImpactSamples, Is.GreaterThanOrEqualTo(10));
    }

    [Test]
    public void EventProbabilityTrainer_Train_IsDeterministicForTheSameTrainingData()
    {
        var options = new TrainingOptions(Epochs: 500, EmbargoDays: 0, MinimumSamples: 30);
        var first = EventProbabilityTrainer.Train("policy", TrainingRows(), Cutoff(), options);
        var second = EventProbabilityTrainer.Train("policy", TrainingRows(), Cutoff(), options);

        Assert.That(first.TrainingDataHash, Is.EqualTo(second.TrainingDataHash));
        Assert.That(first.Coefficients, Is.EqualTo(second.Coefficients));
        Assert.That(first.ValidationBrier, Is.EqualTo(second.ValidationBrier).Within(1e-12));
    }

    [Test]
    public void EventProbabilityTrainer_Forecast_RejectsHistoricalLookahead()
    {
        var model = TrainModel();

        Assert.Throws<InvalidOperationException>(() => EventProbabilityTrainer.Forecast(
            model,
            model.TrainingCutoff.AddTicks(-1),
            new[] { 0.5 }));
    }

    [Test]
    public void EventProbabilityTrainer_Forecast_RejectsFeatureSchemaMismatch()
    {
        var model = TrainModel();

        Assert.Throws<ArgumentException>(() => EventProbabilityTrainer.Forecast(
            model,
            model.TrainingCutoff,
            new[] { 0.5, 0.2 }));
    }

    [Test]
    public void EventProbabilityTrainer_Evaluate_ComputesProperScoringRules()
    {
        var report = EventProbabilityTrainer.Evaluate(
            new[] { true, false },
            new[] { 0.8, 0.4 },
            baseline: 0.5);

        Assert.That(report.Brier, Is.EqualTo(0.10).Within(1e-12));
        Assert.That(report.BaselineBrier, Is.EqualTo(0.25).Within(1e-12));
        Assert.That(report.LogLoss, Is.EqualTo((-Math.Log(0.8) - Math.Log(0.6)) / 2).Within(1e-12));
        Assert.That(report.Bins.Sum(x => x.Count), Is.EqualTo(2));
    }

    [Test]
    public void EventProbabilityTrainer_Train_RejectsDuplicateEventIds()
    {
        var rows = TrainingRows();
        rows.Add(rows[0] with { AsOf = rows[0].AsOf.AddDays(1), OutcomeKnownAt = rows[0].OutcomeKnownAt.AddDays(1) });

        Assert.Throws<InvalidOperationException>(() => EventProbabilityTrainer.Train(
            "policy",
            rows,
            Cutoff(),
            new TrainingOptions(Epochs: 20, EmbargoDays: 0, MinimumSamples: 30)));
    }

    [Test]
    public void EventProbabilityTrainer_Train_RejectsFutureKnownOutcomes()
    {
        var rows = TrainingRows().Select(x => x with { OutcomeKnownAt = Cutoff().AddDays(1) });

        Assert.Throws<InvalidOperationException>(() => EventProbabilityTrainer.Train(
            "policy",
            rows,
            Cutoff(),
            new TrainingOptions(Epochs: 20, EmbargoDays: 0, MinimumSamples: 30)));
    }

    [Test]
    public void EventProbabilityTrainer_RejectsInvalidOptionsAndUndersizedMaturedWindows()
    {
        var baseline = new TrainingOptions(EmbargoDays: 0, MinimumSamples: 30);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            EventProbabilityTrainer.Train("policy", TrainingRows(), Cutoff(), baseline with { Epochs = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            EventProbabilityTrainer.Train("policy", TrainingRows(), Cutoff(), baseline with { LearningRate = double.NaN }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            EventProbabilityTrainer.Train("policy", TrainingRows(), Cutoff(), baseline with { L2 = -0.1 }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            EventProbabilityTrainer.Train("policy", TrainingRows(), Cutoff(), baseline with { ValidationFraction = 0.5 }));
        Assert.Throws<InvalidOperationException>(() =>
            EventProbabilityTrainer.Train(
                "policy",
                TrainingRows(),
                Cutoff().AddDays(-1000),
                baseline));
        Assert.Throws<InvalidOperationException>(() =>
            EventProbabilityTrainer.Train(
                "policy",
                TrainingRows(),
                Cutoff(),
                baseline with { EmbargoDays = 10000 }));
    }

    [Test]
    public void EventProbabilityTrainer_RejectsNonfiniteAndInconsistentTrainingData()
    {
        var rows = TrainingRows();
        Assert.Throws<ArgumentException>(() =>
            EventProbabilityTrainer.Train(
                "policy",
                rows.Select((row, index) => index == 0 ? row with { Features = new[] { 1.0, 2.0 } } : row),
                Cutoff(),
                new TrainingOptions(EmbargoDays: 0)));
        Assert.Throws<ArgumentException>(() =>
            EventProbabilityTrainer.Train(
                "policy",
                rows.Select((row, index) => index == 0 ? row with { Features = new[] { double.NaN } } : row),
                Cutoff(),
                new TrainingOptions(EmbargoDays: 0)));
        Assert.Throws<ArgumentException>(() =>
            EventProbabilityTrainer.Train(
                "policy",
                rows.Select((row, index) => index == 0 ? row with { ForwardAbnormalReturn = double.PositiveInfinity } : row),
                Cutoff(),
                new TrainingOptions(EmbargoDays: 0)));
    }

    [Test]
    public void EventProbabilityTrainer_Evaluate_RejectsMismatchedAndOutOfRangeInputs()
    {
        Assert.Throws<ArgumentException>(() => EventProbabilityTrainer.Evaluate([], [], 0.5));
        Assert.Throws<ArgumentException>(() => EventProbabilityTrainer.Evaluate([true], [], 0.5));
        Assert.Throws<ArgumentException>(() => EventProbabilityTrainer.Evaluate([true], [double.NaN], 0.5));
        Assert.Throws<ArgumentException>(() => EventProbabilityTrainer.Evaluate([true], [1.1], 0.5));
        Assert.Throws<ArgumentException>(() => EventProbabilityTrainer.Evaluate([true], [0.5], double.PositiveInfinity));
        Assert.Throws<ArgumentException>(() => EventProbabilityTrainer.Evaluate([true], [0.5], -0.1));
    }

    [Test]
    public void EventProbabilityTrainer_Forecast_ExposesUncertaintyWarningsAndRejectsNonfiniteFeatures()
    {
        var model = TrainModel();

        Assert.Throws<ArgumentException>(() => EventProbabilityTrainer.Forecast(
            model,
            model.TrainingCutoff,
            new[] { double.NaN }));
        var forecast = EventProbabilityTrainer.Forecast(
            model,
            model.TrainingCutoff,
            new[] { 0.5 });

        Assert.That(forecast.Probability, Is.InRange(0, 1));
        Assert.That(forecast.Warnings, Does.Contain("Forecast is experimental; not a trading instruction"));
        if (model.PositiveImpactSamples < 10)
        {
            Assert.That(forecast.ExpectedAbnormalReturnIfEvent, Is.Null);
        }
        if (model.PositiveImpactSamples < 30)
        {
            Assert.That(forecast.Warnings, Does.Contain("Conditional impact estimate has a small sample"));
        }
    }

    private static DateTimeOffset Cutoff() => new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static List<EventFeatureRow> TrainingRows()
    {
        var first = Cutoff().AddDays(-700);
        return Enumerable.Range(0, 100).Select(i =>
        {
            var occurred = i % 2 == 0;
            var asOf = first.AddDays(i * 7);
            return new EventFeatureRow(
                "event-" + i,
                asOf,
                asOf.AddDays(2),
                "policy",
                new[] { occurred ? 1.0 : -1.0 },
                occurred,
                occurred ? 0.02 : null);
        }).ToList();
    }

    private static ModelArtifact TrainModel() => EventProbabilityTrainer.Train(
        "policy",
        TrainingRows(),
        Cutoff(),
        new TrainingOptions(Epochs: 500, EmbargoDays: 0, MinimumSamples: 30));
}