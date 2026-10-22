using System.Text.Json;
using NUnit.Framework;

namespace AlgoTrader.Technical.ML.Tests;

[TestFixture]
public sealed class TechnicalTrendSimpleLearningTests
{
    [Test]
    public void ClassifyValidated_PrevalidatedProtocol_PreservesEveryBoundaryAndRejectsNonfiniteReturns()
    {
        var protocol = Protocol();
        protocol.Validate();

        foreach (var value in new[] { -.9, -.05, -.049, 0, .05, .051, .9 })
        {
            Assert.That(protocol.ClassifyValidated(value), Is.EqualTo(protocol.Classify(value)));
            var lower = protocol with
            {
                BoundaryRule = "LowerInclusive"
            };
            Assert.That(lower.ClassifyValidated(value), Is.EqualTo(lower.Classify(value)));
        }
        Assert.Throws<ArgumentException>(() => protocol.ClassifyValidated(double.NaN));
    }

    [Test]
    public void Select_ExplicitAggregateSupport_EvaluatesMissingClassAndReportsItsAbsence()
    {
        var rows = Rows(300, 180).Select((row, index) => row with { ForwardReturn = index % 2 == 0 ? 0 : .2 }).ToArray();
        var protocol = Protocol() with
        {
            Support = new(),
            Selection = new(MinimumValidationDates: 40)
        };
        var scores = rows.Select(row => Enumerable.Range(0, 3)
            .Select(c => c == protocol.Classify(row.ForwardReturn!.Value) ? .9f : .05f).ToArray()).ToArray();

        var result = TechnicalTrendSelection.Select(rows, scores, protocol, [.2, .4, .4], new());

        Assert.That(result.Candidates, Has.Length.EqualTo(3));
        Assert.That(result.Mode, Is.AnyOf("Raw", "Calibrated"));
        Assert.That(result.FittingClassSupport[0], Is.Zero);
        Assert.That(result.ValidationClassSupport[0], Is.Zero);
        Assert.That(TechnicalTrendSelection.Select(rows, scores, protocol with
        {
            Support = null
        }, [.2, .4, .4], new()).Candidates, Is.Empty);
    }

    [Test]
    public void Select_SingleClassOrPurgedAwayHistory_RemainsUnsupported()
    {
        var protocol = Protocol() with
        {
            Support = new(),
            Selection = new()
        };
        var rows = Rows(300, 180).Select(row => row with { ForwardReturn = .2 }).ToArray();
        var scores = rows.Select(_ => new[] { .1f, .1f, .8f }).ToArray();

        var single = TechnicalTrendSelection.Select(rows, scores, protocol, [.2, .4, .4], new());
        var overlap = TechnicalTrendSelection.Select(rows.Select(row => row with { LabelEndAt = At(590) }).ToArray(),
            scores, protocol, [.2, .4, .4], new());

        Assert.That(single.Reason, Is.EqualTo("InsufficientPurgedSelectionSupport"));
        Assert.That(overlap.Candidates, Is.Empty);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Train_SeparateCalibrationSupport_RoundTripsWithoutWeakeningTrainingSupport(bool controlled)
    {
        var protocol = Protocol() with
        {
            Support = new(),
            Selection = new(),
            Training = new(Stability: controlled ? new(Blocks: 3, StepsPerBlock: 1) : null)
        };
        var calibration = Rows(300, 180).Select((row, index) => row with { ForwardReturn = index % 2 == 0 ? 0 : .2 }).ToArray();
        var split = new TechnicalMlSplit(Rows(0, 180), calibration, Rows(700, 12), At(300), At(700));

        var model = new TechnicalTrendTrainer().Train(split, protocol, TechnicalMlAlgorithm.LogisticRegression, "separate-support");
        var restored = JsonSerializer.Deserialize<TechnicalTrendModel>(JsonSerializer.Serialize(model))!;
        var variants = new TechnicalTrendPredictor().PredictVariants(restored, split.Test);

        if (controlled)
        {
            Assert.That(JsonSerializer.Deserialize<ControlledSoftmaxModel>(model.Pipeline)!.Trace, Has.Length.EqualTo(3));
        }
        Assert.That(variants, Has.Length.EqualTo(12));
        Assert.That(model.Selection!.Candidates, Has.Length.EqualTo(3));
        Assert.Throws<ArgumentException>(() => new TechnicalTrendTrainer().Train(split with
        {
            Train = split.Train.Where(row => row.ForwardReturn >= 0).ToArray()
        }, protocol, TechnicalMlAlgorithm.LogisticRegression, "missing-training-class"));
        Assert.Throws<ArgumentException>(() => new TechnicalTrendTrainer().Train(split with
        {
            Calibration = calibration.Take(10).ToArray()
        }, protocol, TechnicalMlAlgorithm.LogisticRegression, "short-calibration"));
    }

    [Test]
    public void FitRaw_ControlledTrainingConfigured_RejectsMixedOptimizerStudy()
    {
        var protocol = Protocol() with { Training = new(Stability: new()) };
        var split = new TechnicalMlSplit(Rows(0, 180), Rows(300, 180), [], At(300), At(600));

        Assert.Throws<ArgumentException>(() => TechnicalTrendTrainer.FitRawLogistic(split, protocol));
    }

    [Test]
    public void FitRaw_ValidationLabelsCannotAffectWeightsAndTemporalOverlapIsRejected()
    {
        var protocol = Protocol() with
        {
            Support = new()
        };
        var split = new TechnicalMlSplit(Rows(0, 180), Rows(300, 180), [], At(300), At(600));

        var fit = TechnicalTrendTrainer.FitRawLogistic(split, protocol);
        var changed = TechnicalTrendTrainer.FitRawLogistic(split with
        {
            Calibration = split.Calibration.Select(row => row with { ForwardReturn = -row.ForwardReturn }).ToArray()
        }, protocol);

        Assert.That(changed.Scores, Is.EqualTo(fit.Scores));
        Assert.That(changed.TrainingScores, Is.EqualTo(fit.TrainingScores));
        Assert.Throws<ArgumentException>(() => TechnicalTrendTrainer.FitRawLogistic(split with { CalibrationStart = At(100) }, protocol));
    }

    [Test]
    public void Options_DefaultGrid_IsFrozenAndRejectsInvalidSearches()
    {
        var options = new TechnicalTrendSimpleLearningOptions();

        options.Validate();

        Assert.That(options.Configurations().Length, Is.EqualTo(36));
        Assert.That(options.Configurations().Select(item => item.FeatureSet).Distinct().Count(), Is.EqualTo(3));
        Assert.Throws<ArgumentException>(() => (options with { CalibrationYears = 0 }).Validate());
        Assert.Throws<ArgumentException>(() => (options with { InnerFolds = 0 }).Validate());
        Assert.Throws<ArgumentException>(() => (options with { Iterations = [100, 0] }).Validate());
        Assert.Throws<ArgumentException>(() => (options with { L2Values = [float.NaN] }).Validate());
        Assert.Throws<ArgumentException>(() => (new TechnicalTrendSupportOptions(MinimumObservedClasses: 1)).Validate());
        Assert.Throws<ArgumentException>(() => (new TechnicalTrendSupportOptions(MinimumCalibrationDates: 0)).Validate());
    }

    [Test]
    public void Audit_PurgingAndAbsentClasses_AreExplicit()
    {
        var rows = Rows(0, 30).Where(row => row.ForwardReturn >= 0).ToArray();

        var audit = TechnicalTrendPartitionAudit.Create("calibration", rows, Protocol());

        Assert.That(audit.MissingClasses, Is.EqualTo(new[] { "Down" }));
        Assert.That(audit.Dates, Is.EqualTo(rows.Length));
        Assert.That(audit.ClassSupport.Sum(), Is.EqualTo(rows.Length));
        Assert.That(TechnicalTrendPartitionAudit.Create("empty", [], Protocol()).Dates, Is.Zero);
    }

    [Test]
    public void SelectCandidate_OnlyCompleteInnerFoldsParticipateAndTiesAreDeterministic()
    {
        var candidates = new[]
        {
            new TechnicalTrendSearchScore("a", 0, .01f, "Reduced10", 1, .5, .3, null),
            new TechnicalTrendSearchScore("b", 0, .01f, "Reduced10", 2, .6, .4, null),
            new TechnicalTrendSearchScore("c", 0, .01f, "Reduced10", 2, null, null, "InsufficientTrainingSupport")
        };

        var selected = TechnicalTrendSimpleLearningStudy.SelectCandidate(candidates, 2);

        Assert.That(selected.Id, Is.EqualTo("b"));
        Assert.Throws<InvalidOperationException>(() => TechnicalTrendSimpleLearningStudy.SelectCandidate(candidates, 3));
    }

    [Test]
    public async Task Study_ChangedOuterPrices_CannotChangeInnerWinner()
    {
        var root = Path.Combine(Path.GetTempPath(), "simple-study-" + Guid.NewGuid().ToString("N"));
        var bars = Enumerable.Range(0, 3000).Select(i =>
        {
            var price = 100 * Math.Exp(.3 * Math.Sin(i * .027) + .12 * Math.Sin(i * .11));
            return new TechnicalMlBar(DateOnly.FromDateTime(At(i).UtcDateTime), At(i), price, price * 1.01, price * .99, price);
        }).ToArray();
        var series = new TechnicalMlSeries("A", "SplitAdjustedOHLCNoDividends", bars);
        var protocol = Protocol() with
        {
            Boundaries = [-.01, .01]
        };
        var request = new TechnicalTrendCampaignRequest("synthetic-temporal-control", [series], [protocol],
            [new("outer", At(2000), At(2500), At(2550))], At(2900));
        var options = new TechnicalTrendSimpleLearningOptions(CalibrationYears: 1, InnerFolds: 1,
            Iterations: [10], L2Values: [.01f], WindowYears: [0], Seeds: [1919], IncludeReservedPeriod: false);

        try
        {
            await TechnicalTrendSimpleLearningStudy.RunAsync(request, options, root + "-first");
            await TechnicalTrendFeatureAblationStudy.RunAsync(request, options, root + "-ablation");
            await TechnicalTrendFeatureAblationStudy.AuditWindowsAsync(request, options, root + "-audit");
            Assert.That(File.Exists(Path.Combine(root + "-audit", "windows.json")), Is.True);
            Assert.That(JsonSerializer.Deserialize<JsonElement>(await File.ReadAllTextAsync(Path.Combine(root + "-ablation", "ablation.json"))).GetArrayLength(), Is.EqualTo(4));
            var changed = series with
            {
                Bars = bars.Select((bar, i) => i < 2500 ? bar : bar with
                {
                    Open = bar.Open * 1.2,
                    High = bar.High * 1.2,
                    Low = bar.Low * 1.2,
                    Close = bar.Close * 1.2
                }).ToArray()
            };
            await TechnicalTrendSimpleLearningStudy.RunAsync(request with
            {
                Series = [changed]
            }, options, root + "-second");

            Assert.That(await File.ReadAllTextAsync(Path.Combine(root + "-first", "Short-outer-winner.json")),
                Is.EqualTo(await File.ReadAllTextAsync(Path.Combine(root + "-second", "Short-outer-winner.json"))));
            Assert.That(File.ReadAllLines(Path.Combine(root + "-first", "observations.jsonl")), Is.Not.Empty);
            Assert.ThrowsAsync<ArgumentException>(() => TechnicalTrendSimpleLearningStudy.RunAsync(request, options, root + "-first"));
            Assert.That(File.Exists(root + "-first.plan.json"), Is.True);
        }
        finally
        {
            foreach (var suffix in new[] { "-first", "-second", "-ablation", "-audit" })
            {
                if (Directory.Exists(root + suffix))
                {
                    Directory.Delete(root + suffix, true);
                }
                File.Delete(root + suffix + ".plan.json");
            }
        }
    }

    private static TechnicalTrendProtocol Protocol() => new("Short", 5, [-.05, .05], MinimumClassSupport: 3,
        Classes: ["Down", "Flat", "Up"]);

    private static DateTimeOffset At(int day) => DateTimeOffset.UnixEpoch.AddDays(day);

    private static TechnicalMlRow[] Rows(int start, int count) => Enumerable.Range(0, count).Select(i =>
    {
        var features = new float[TechnicalMlDataset.FeatureCount];
        features[0] = i % 3;
        return new TechnicalMlRow("A", At(start + i), features, At(start + i + 1), new[] { -.2, 0, .2 }[i % 3], null);
    }).ToArray();
}
