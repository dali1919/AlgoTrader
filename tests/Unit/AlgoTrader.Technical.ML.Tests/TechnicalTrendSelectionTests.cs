using System.Text.Json;
using NUnit.Framework;

namespace AlgoTrader.Technical.ML.Tests;

[TestFixture]
public sealed class TechnicalTrendSelectionTests
{
    [Test]
    public void Select_CalibrationRegimeReverses_PreservesRawCandidateWithoutReadingTest()
    {
        var protocol = Protocol();
        var rows = Rows(300, 120);
        var scores = rows.Select((row, index) => Scores(index < 60 ? (index + 1) % 3 : index % 3, .98f)).ToArray();

        var decision = TechnicalTrendSelection.Select(rows, scores, protocol, [.333, .333, .334], new());

        Assert.That(decision.Mode, Is.EqualTo("Raw"));
        Assert.That(decision.InverseTemperature, Is.EqualTo(1));
        Assert.That(decision.FittingKnowledgeThrough, Is.LessThan(decision.ValidationStart));
        Assert.That(decision.ValidationKnowledgeThrough, Is.LessThan(At(600)));
        Assert.That(decision.Candidates.Single(item => item.Mode == "Calibrated").InverseTemperature, Is.LessThan(.1));
    }

    [Test]
    public void Select_OverconfidentErrorsRepeat_SelectsIndependentlyValidatedCalibration()
    {
        var rows = Rows(300, 120);
        var scores = rows.Select((row, index) => Scores(index % 5 == 0 ? (index + 1) % 3 : index % 3, .999f)).ToArray();

        var decision = TechnicalTrendSelection.Select(rows, scores, Protocol(), [.333, .333, .334], new());

        Assert.That(decision.Mode, Is.EqualTo("Calibrated"));
        Assert.That(decision.InverseTemperature, Is.InRange(.01, .99));
        Assert.That(decision.Candidates.Single(item => item.Mode == "Calibrated").LogLoss,
            Is.LessThan(decision.Candidates.Single(item => item.Mode == "Raw").LogLoss));
    }

    [Test]
    public void Select_NoGainOnEitherProperScore_UsesReferenceAndRetainsDiagnostics()
    {
        var rows = Rows(300, 120);
        var scores = rows.Select(row => new[] { 1f, 1f, 1f }).ToArray();

        var decision = TechnicalTrendSelection.Select(rows, scores, Protocol(), [1d / 3, 1d / 3, 1d / 3], new());

        Assert.That(decision.Mode, Is.EqualTo("Reference"));
        Assert.That(decision.Reason, Is.EqualTo("NoCandidateImprovesBothProperScores"));
        Assert.That(decision.Candidates, Has.Length.EqualTo(3));
    }

    [Test]
    public void Select_OverlappingLabelsOrMissingValidationClass_UsesReferenceWithoutRelaxingSupport()
    {
        var rows = Rows(300, 120);
        var scores = rows.Select((row, index) => Scores(index % 3, .9f)).ToArray();

        var overlapping = TechnicalTrendSelection.Select(rows.Select(row => row with { LabelEndAt = At(500) }).ToArray(),
            scores, Protocol(), [.2, .3, .5], new());
        var missingClass = TechnicalTrendSelection.Select(rows.Select((row, index) => index >= 60
            ? row with { ForwardReturn = .2 } : row).ToArray(), scores, Protocol(), [.2, .3, .5], new());

        Assert.That(overlapping.Mode, Is.EqualTo("Reference"));
        Assert.That(overlapping.Reason, Is.EqualTo("InsufficientPurgedSelectionSupport"));
        Assert.That(missingClass.Mode, Is.EqualTo("Reference"));
        Assert.That(missingClass.Reason, Is.EqualTo("InsufficientPurgedSelectionSupport"));
    }

    [Test]
    public void Select_AssetReferenceAndDisabledCalibration_UsesKnownAssetPriorAndSkipsTemperatureFit()
    {
        var rows = Rows(300, 120);
        var scores = rows.Select((row, index) => Scores(index % 3, .9f)).ToArray();
        var protocol = Protocol() with { Calibration = new(Enabled: false) };

        var decision = TechnicalTrendSelection.Select(rows, scores, protocol, [.2, .3, .5],
            new() { ["A"] = [1d / 3, 1d / 3, 1d / 3] });

        Assert.That(decision.Mode, Is.EqualTo("Raw"));
        Assert.That(decision.Candidates.Select(item => item.Mode), Is.EquivalentTo(new[] { "Raw", "Reference" }));
        Assert.That(decision.Candidates.Single(item => item.Mode == "Reference").BrierScore, Is.EqualTo(2d / 3).Within(1e-12));
    }

    [Test]
    public void Options_InvalidFractionsDatesAndMargins_RejectsConfiguration()
    {
        var options = new TechnicalTrendSelectionOptions();

        Assert.Throws<ArgumentException>(() => (options with { ValidationFraction = 0 }).Validate());
        Assert.Throws<ArgumentException>(() => (options with { ValidationFraction = 1 }).Validate());
        Assert.Throws<ArgumentException>(() => (options with { ValidationFraction = double.NaN }).Validate());
        Assert.Throws<ArgumentException>(() => (options with { MinimumValidationDates = 0 }).Validate());
        Assert.Throws<ArgumentException>(() => (options with { MinimumLogLossImprovement = -.1 }).Validate());
        Assert.Throws<ArgumentException>(() => (options with { MinimumBrierImprovement = double.PositiveInfinity }).Validate());
        Assert.Throws<ArgumentException>(() => (Protocol() with { Calibration = new(MinimumInverseTemperature: 2) }).Validate());
    }

    [Test]
    public void Train_InsufficientSelectionHistory_ReloadsExplicitReferenceAndRetainsNativeDiagnostics()
    {
        var protocol = Protocol() with { Selection = new(MinimumValidationDates: 1000) };
        var test = Rows(600, 6);
        var split = new TechnicalMlSplit(Rows(0, 120), Rows(300, 120), test, At(300), At(600));

        var model = new TechnicalTrendTrainer().Train(split, protocol, TechnicalMlAlgorithm.LogisticRegression, "selection-test");
        var restored = JsonSerializer.Deserialize<TechnicalTrendModel>(JsonSerializer.Serialize(model))!;
        var predictor = new TechnicalTrendPredictor();
        var diagnostics = predictor.PredictVariants(restored, [test[0], test[0] with { Symbol = "Unseen" }]);
        var probabilities = predictor.PredictMany(restored, [test[0], test[0] with { Symbol = "Unseen" }]);

        Assert.That(restored.Selection!.Mode, Is.EqualTo("Reference"));
        Assert.That(restored.DescribeCalibration(), Is.EqualTo("InsufficientSupportIdentityOnly"));
        Assert.That(probabilities[0], Is.EqualTo(restored.AssetTrainingFrequencies["A"]));
        Assert.That(probabilities[1], Is.EqualTo(restored.TrainingFrequencies));
        Assert.That(diagnostics.All(item => item.Raw.Length == 3 && item.Calibrated.Length == 3), Is.True);
        Assert.That(diagnostics[0].Selected, Is.EqualTo(probabilities[0]));
        Assert.Throws<ArgumentException>(() => predictor.PredictMany(restored with { Selection = null }, test));
        Assert.Throws<ArgumentException>(() => predictor.PredictMany(restored with
        {
            Selection = restored.Selection with { Mode = "Raw" }
        }, test));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void Train_SupportedSelection_ReloadsChosenNativeVariantAndRetainsInnerTemporalEvidence(bool calibration)
    {
        var protocol = Protocol() with { Calibration = new(Enabled: calibration) };
        var test = Rows(600, 6);
        var split = new TechnicalMlSplit(Rows(0, 120), Rows(300, 120), test, At(300), At(600));

        var model = new TechnicalTrendTrainer().Train(split, protocol, TechnicalMlAlgorithm.LogisticRegression, "supported-selection-test");
        var variants = new TechnicalTrendPredictor().PredictVariants(model, test);

        Assert.That(model.Selection!.Mode, Is.AnyOf("Raw", "Calibrated"));
        Assert.That(model.Selection.FittingKnowledgeThrough, Is.LessThan(model.Selection.ValidationStart));
        Assert.That(model.Selection.ValidationKnowledgeThrough, Is.LessThan(split.TestStart));
        Assert.That(model.Selection.FittingClassSupport.All(count => count >= protocol.MinimumClassSupport), Is.True);
        Assert.That(variants.All(item => item.Mode == model.Selection.Mode), Is.True);
        Assert.That(variants.All(item => item.Selected.SequenceEqual(item.Mode == "Raw" ? item.Raw : item.Calibrated)), Is.True);
        Assert.That(model.DescribeCalibration(), Is.EqualTo(calibration ? "FittedOnPurgedInnerPartition" : "DisabledIdentity"));
    }

    private static TechnicalTrendProtocol Protocol() => new("Short", 5, [-.05, .05], MinimumClassSupport: 3,
        Classes: ["Bearish", "Neutral", "Bullish"], Selection: new(MinimumValidationDates: 20));

    private static DateTimeOffset At(int day) => new DateTimeOffset(2018, 1, 1, 0, 0, 0, TimeSpan.Zero).AddDays(day);

    private static TechnicalMlRow[] Rows(int start, int count) => Enumerable.Range(0, count).Select(index =>
    {
        var features = new float[TechnicalMlDataset.FeatureCount];
        features[0] = index % 3;
        return new TechnicalMlRow("A", At(start + index), features, At(start + index + 1), new[] { -.2, 0, .2 }[index % 3], null);
    }).ToArray();

    private static float[] Scores(int label, float confidence) => Enumerable.Range(0, 3)
        .Select(index => index == label ? confidence : (1 - confidence) / 2).ToArray();
}
