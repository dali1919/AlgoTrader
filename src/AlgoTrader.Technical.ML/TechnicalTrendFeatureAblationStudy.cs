using System.Text.Json;
using AlgoTrader.MachineLearning;

namespace AlgoTrader.Technical.ML;

public static class TechnicalTrendFeatureAblationStudy
{
    public static async Task AuditWindowsAsync(TechnicalTrendCampaignRequest request, TechnicalTrendSimpleLearningOptions options,
        string outputDirectory, CancellationToken cancellationToken = default)
    {
        options.Validate();
        if (Directory.Exists(outputDirectory))
        {
            throw new ArgumentException("A new window audit directory is required.");
        }
        await using (var plan = new FileStream(outputDirectory + ".plan.json", FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            await JsonSerializer.SerializeAsync(plan, new
            {
                RequestHash = MlContentIdentity.Compute(request),
                Options = options,
                Purpose = "Descriptive phase feasibility; no fitting or test-based selection"
            }, cancellationToken: cancellationToken);
        }
        Directory.CreateDirectory(outputDirectory);
        var result = new List<object>();
        var series = request.Series.Select(item => item with { Bars = item.Bars.Where(bar => bar.AvailableAt <= request.EvaluationCutoff).ToArray() }).ToArray();
        foreach (var original in TechnicalTrendProtocol.ValidateHorizons(request.Horizons))
        {
            var protocol = original with
            {
                Support = new()
            };
            var benchmark = request.Benchmark is null ? null : request.Benchmark with
            {
                Bars = request.Benchmark.Bars.Where(bar => bar.AvailableAt <= request.EvaluationCutoff).ToArray()
            };
            var rows = series.SelectMany(item => TechnicalMlDataset.BuildWithFeatures(item, protocol.ReturnProtocol,
                TechnicalFeatureBuilder.Build(item), benchmark)).ToArray();
            foreach (var fold in request.Folds)
            {
                var calibrationStart = fold.TestStart.AddYears(-options.CalibrationYears);
                for (var index = 0; index < options.InnerFolds; index++)
                {
                    var end = calibrationStart.AddMonths(-options.InnerMonths * (options.InnerFolds - index - 1));
                    var start = end.AddMonths(-options.InnerMonths);
                    foreach (var years in options.WindowYears ?? [2, 5, 0])
                    {
                        var trainingBeforePurge = rows.Where(row => row.AsOf < start
                            && (years == 0 || row.AsOf >= start.AddYears(-years))).ToArray();
                        var validationBeforePurge = rows.Where(row => row.AsOf >= start && row.AsOf < end).ToArray();
                        var training = trainingBeforePurge.Where(row => row.LabelEndAt < start).ToArray();
                        var validation = validationBeforePurge.Where(row => row.LabelEndAt < end).ToArray();
                        var trainAudit = TechnicalTrendPartitionAudit.Create("InnerTrain", training, protocol);
                        result.Add(new
                        {
                            Horizon = protocol.Name,
                            Fold = fold.Id,
                            Inner = index,
                            WindowYears = years,
                            ValidationStart = start,
                            ValidationEnd = end,
                            CalibrationStart = calibrationStart,
                            fold.TestStart,
                            TrainingBeforePurge = trainingBeforePurge.Length,
                            TrainingPurged = trainingBeforePurge.Length - training.Length,
                            ValidationBeforePurge = validationBeforePurge.Length,
                            ValidationPurged = validationBeforePurge.Length - validation.Length,
                            Train = trainAudit,
                            Validation = TechnicalTrendPartitionAudit.Create("InnerValidation", validation, protocol),
                            TrainingEligible = trainAudit.ClassSupport.All(count => count >= protocol.MinimumClassSupport),
                            ValidationEligible = protocol.Support!.Accepts(validation, protocol, "Calibration")
                        });
                    }
                }
            }
        }
        await File.WriteAllTextAsync(Path.Combine(outputDirectory, "windows.json"), JsonSerializer.Serialize(result), cancellationToken);
    }

    public static Dictionary<string, string[]> FeatureSets() => new()
    {
        ["TrendMomentum"] = ["return5", "return20", "return60", "gapSma20", "gapSma50", "gapSma200", "slopeSma50", "rsi14", "macdRelative"],
        ["VolatilityRisk"] = ["atr14Relative", "volatility5", "volatility20", "volatility60", "downsideVolatility20", "drawdown60"],
        ["PriceStructure"] = ["bollingerPosition20", "gapDonchianHigh20", "gapDonchianLow20", "gapHigh120", "gapLow120", "efficiency20", "closeLocation"],
        ["Complete50"] = TechnicalMlDataset.FeatureNames.ToArray()
    };

    public static async Task RunAsync(TechnicalTrendCampaignRequest request, TechnicalTrendSimpleLearningOptions options,
        string outputDirectory, CancellationToken cancellationToken = default)
    {
        options.Validate();
        if (Directory.Exists(outputDirectory) || File.Exists(outputDirectory))
        {
            throw new ArgumentException("A new ablation output directory is required.");
        }
        await using (var plan = new FileStream(outputDirectory + ".plan.json", FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            await JsonSerializer.SerializeAsync(plan, new
            {
                RequestHash = MlContentIdentity.Compute(request),
                Options = options,
                Features = FeatureSets(),
                L2 = .01,
                WindowYears = 0,
                Phase = "InnerValidationOnly; no outer test used"
            }, cancellationToken: cancellationToken);
        }
        Directory.CreateDirectory(outputDirectory);
        var results = new List<object>();
        var series = request.Series.Select(item => item with { Bars = item.Bars.Where(bar => bar.AvailableAt <= request.EvaluationCutoff).ToArray() }).ToArray();
        var frames = series.ToDictionary(item => item.Symbol, TechnicalFeatureBuilder.Build);
        foreach (var original in request.Horizons.Where(item => item.HorizonSessions < 252))
        {
            var protocol = original with
            {
                Support = new(),
                Training = original.TrainingOptions with
                {
                    Stability = null,
                    LogisticIterations = options.EffectiveIterations.Max(),
                    LogisticL1Regularization = 0,
                    LogisticL2Regularization = .01f
                },
                Seed = options.EffectiveSeeds[0]
            };
            var benchmark = request.Benchmark is null ? null : request.Benchmark with
            {
                Bars = request.Benchmark.Bars.Where(bar => bar.AvailableAt <= request.EvaluationCutoff).ToArray()
            };
            var rows = series.SelectMany(item => TechnicalMlDataset.BuildWithFeatures(item, protocol.ReturnProtocol, frames[item.Symbol], benchmark)).ToArray();
            foreach (var fold in request.Folds)
            {
                var calibrationStart = fold.TestStart.AddYears(-options.CalibrationYears);
                for (var index = 0; index < options.InnerFolds; index++)
                {
                    var end = calibrationStart.AddMonths(-options.InnerMonths * (options.InnerFolds - index - 1));
                    var start = end.AddMonths(-options.InnerMonths);
                    var split = new TechnicalMlSplit(rows.Where(row => row.AsOf < start && row.LabelEndAt < start).ToArray(),
                        rows.Where(row => row.AsOf >= start && row.AsOf < end && row.LabelEndAt < end).ToArray(), [], start, end);
                    var train = TechnicalTrendPartitionAudit.Create("Train", split.Train, protocol);
                    foreach (var (name, features) in FeatureSets())
                    {
                        if (train.ClassSupport.Any(count => count < protocol.MinimumClassSupport)
                            || !protocol.Support!.Accepts(split.Calibration, protocol, "Calibration"))
                        {
                            results.Add(new
                            {
                                Horizon = protocol.Name,
                                Fold = fold.Id,
                                Inner = index,
                                Group = name,
                                Status = "InsufficientSupport"
                            });
                            continue;
                        }
                        var configured = protocol with
                        {
                            Features = features
                        };
                        var fit = TechnicalTrendTrainer.FitRawLogistic(split, configured);
                        var loss = 0d;
                        var brier = 0d;
                        for (var rowIndex = 0; rowIndex < split.Calibration.Length; rowIndex++)
                        {
                            var probabilities = TechnicalTrendCalibration.Apply(fit.Scores[rowIndex], 1, configured.CalibrationOptions.ProbabilityFloor);
                            var label = configured.ClassifyValidated(split.Calibration[rowIndex].ForwardReturn!.Value);
                            loss -= Math.Log(Math.Max(configured.CalibrationOptions.ProbabilityFloor, probabilities[label]));
                            brier += probabilities.Select((value, category) => Math.Pow(value - (category == label ? 1 : 0), 2)).Sum();
                        }
                        results.Add(new
                        {
                            Horizon = protocol.Name,
                            Fold = fold.Id,
                            Inner = index,
                            Group = name,
                            LogLoss = loss / split.Calibration.Length,
                            Brier = brier / split.Calibration.Length,
                            Train = train,
                            Validation = TechnicalTrendPartitionAudit.Create("InnerValidation", split.Calibration, protocol)
                        });
                    }
                }
            }
        }
        await File.WriteAllTextAsync(Path.Combine(outputDirectory, "ablation.json"), JsonSerializer.Serialize(results), cancellationToken);
    }
}
