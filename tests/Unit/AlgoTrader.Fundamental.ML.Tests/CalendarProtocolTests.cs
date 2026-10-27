using System.Text.Json;
using AlgoTrader.Ensemble.ML;
using AlgoTrader.Macro.ML;
using NUnit.Framework;

namespace AlgoTrader.Fundamental.ML.Tests;

[TestFixture]
public sealed class CalendarProtocolTests
{
    [Test]
    public void Train_CalendarCalibration_UsesFixedRecentBoundaryAndKeepsLegacyJson()
    {
        var start = LightGbmMetaTests.Input(0).Technical.DecisionAt;
        var cutoff = start.AddDays(2200);
        var rows = Enumerable.Range(0, 2195).Select(index => new LightGbmMetaRow(
            LightGbmMetaTests.Input(index) with
            {
                Context = []
            }, start.AddDays(index + 3), index % 3)).ToArray();
        var partition = new LearnedEnsembleOptions(MinimumClassSupport: 3, MinimumTrainingDates: 20,
            MinimumCalibrationRows: 20, MinimumCalibrationDates: 20, CalibrationMonths: 12);

        var model = new LightGbmMetaTrainer().Train(rows, new(Context: [], NumberOfIterations: 5, Partition: partition), cutoff, ["AAPL"]);
        var learned = new LearnedEnsembleTrainer().Train(rows.Select(row => new EnsembleValidationRow(
            row.Input.Technical, row.Input.Fundamental ?? throw new InvalidOperationException("Fixture fundamental signal is required."), row.LabelAvailableAt, row.Class)).ToArray(), partition, cutoff, ["AAPL"]);
        var macroOptions = new MacroMlOptions("target", 63, "USD", ["Down", "Stable", "Up"], CalibrationMonths: 12,
            NumberOfIterations: 5, MinimumClassSupport: 3, MinimumTrainingDates: 20, MinimumCalibrationDates: 20);
        var macroRows = rows.Select(row =>
        {
            var features = new MacroMlFeatures(string.Empty, "AAPL", row.Input.Technical.DecisionAt, macroOptions.SchemaId,
                [1, 1, 0, 1, .02f, 1, 0, 1, 4, 1, 0, 1], ["captured"]);
            return new MacroMlTrainingRow(features with
            {
                Id = MacroMlFeatures.ComputeId(features)
            }, row.LabelAvailableAt, row.Class);
        }).ToArray();
        var macro = new MacroMlTrainer().Train(macroRows, macroOptions, cutoff, ["AAPL"]);

        Assert.That(learned.CalibrationStart, Is.EqualTo(cutoff.AddMonths(-12)));
        Assert.That(model.CalibrationStart, Is.EqualTo(cutoff.AddMonths(-12)));
        Assert.That(macro.CalibrationStart, Is.EqualTo(cutoff.AddMonths(-12)));
        Assert.That(model.TrainingKnowledgeThrough, Is.LessThan(model.CalibrationStart));
        Assert.That(macro.TrainingKnowledgeThrough, Is.LessThan(macro.CalibrationStart));
        Assert.That(JsonSerializer.Serialize(new LearnedEnsembleOptions()), Does.Not.Contain("CalibrationMonths"));
        Assert.That(JsonSerializer.Serialize(macroOptions with
        {
            CalibrationMonths = null
        }), Does.Not.Contain("CalibrationMonths"));
        Assert.Throws<ArgumentException>(() => (partition with { CalibrationMonths = 0 }).Validate());
        Assert.Throws<ArgumentException>(() => (macroOptions with { CalibrationMonths = 0 }).Validate());
    }
}
