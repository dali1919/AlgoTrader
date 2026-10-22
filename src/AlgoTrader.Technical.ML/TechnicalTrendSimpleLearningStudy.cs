using System.Text.Json;
using AlgoTrader.MachineLearning;

namespace AlgoTrader.Technical.ML;

public static class TechnicalTrendSimpleLearningStudy
{
    internal static TechnicalTrendSearchScore SelectCandidate(TechnicalTrendSearchScore[] candidates, int folds) =>
        candidates.Where(item => item.CompletedFolds == folds && item.SkipReason is null
            && item.LogLoss.HasValue && double.IsFinite(item.LogLoss.Value)
            && item.Brier.HasValue && double.IsFinite(item.Brier.Value))
            .OrderBy(item => item.LogLoss).ThenBy(item => item.Brier).ThenBy(item => item.Id, StringComparer.Ordinal)
            .FirstOrDefault() ?? throw new InvalidOperationException("No configuration completed every predeclared inner fold.");

    public static async Task RunAsync(TechnicalTrendCampaignRequest request, TechnicalTrendSimpleLearningOptions options,
        string outputDirectory, CancellationToken cancellationToken = default)
    {
        options.Validate();
        var protocols = TechnicalTrendProtocol.ValidateHorizons(request.Horizons);
        var externalSeries = request.EvaluationSeries ?? [];
        if (Directory.Exists(outputDirectory) || File.Exists(outputDirectory) || request.Series.Length == 0
            || request.Series.Select(item => item.Symbol).Distinct().Count() != request.Series.Length
            || externalSeries.Any(item => request.Series.Any(training => training.Symbol == item.Symbol))
            || request.EvaluationCutoff > DateTimeOffset.UtcNow || request.Folds.Length == 0
            || request.Folds.Any(fold => fold.TestStart >= fold.TestEnd || fold.TestEnd > request.EvaluationCutoff))
        {
            throw new ArgumentException("A new output path, disjoint asset cohorts and mature ordered folds are required.");
        }
        var json = new JsonSerializerOptions { WriteIndented = true };
        await using (var plan = new FileStream(outputDirectory + ".plan.json", FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            await JsonSerializer.SerializeAsync(plan, new
            {
                Schema = "SimpleLogisticStudy-v1",
                RequestHash = MlContentIdentity.Compute(request),
                Request = request,
                Options = options,
                Configurations = options.Configurations(),
                FeatureSets = TechnicalTrendSimpleLearningOptions.FeatureSets(),
                Support = new TechnicalTrendSupportOptions(),
                Optimizer = "NativeMLNetSdcaMaximumEntropy",
                PrimarySeed = options.EffectiveSeeds[0],
                GridIterationBudget = options.EffectiveIterations.Max(),
                Selection = "MeanRawInnerLogLossThenBrierThenOrdinalId; all inner folds required",
                HistoryStatus = "RetrospectiveDiagnostic; previously inspected outer periods; no prospective validation",
                ReservedPeriod = "2026H2 source suffix is scored only after each fold's inner selection; retrospective and possibly short",
                LongStatus = "AuditOnly; six-month inner validation cannot mature 252-session targets"
            }, json, cancellationToken);
        }
        Directory.CreateDirectory(outputDirectory);
        TechnicalMlSeries Prefix(TechnicalMlSeries series) => series with
        {
            Bars = series.Bars.Where(bar => bar.AvailableAt <= request.EvaluationCutoff).ToArray()
        };
        var series = request.Series.Select(Prefix).ToArray();
        var external = externalSeries.Select(Prefix).ToArray();
        var benchmark = request.Benchmark is null ? null : Prefix(request.Benchmark);
        var frames = series.ToDictionary(item => item.Symbol, TechnicalFeatureBuilder.Build);
        var externalFrames = external.ToDictionary(item => item.Symbol, TechnicalFeatureBuilder.Build);
        var audits = new List<object>();
        var decisions = new List<object>();
        var curves = new List<object>();
        await using var observations = new StreamWriter(new FileStream(Path.Combine(outputDirectory, "observations.jsonl"),
            FileMode.CreateNew, FileAccess.Write, FileShare.None));
        async Task SaveAsync(string name, object value) => await File.WriteAllTextAsync(
            Path.Combine(outputDirectory, name), JsonSerializer.Serialize(value, json), cancellationToken);
        foreach (var original in protocols)
        {
            var protocol = original with
            {
                Training = original.TrainingOptions with
                {
                    Stability = null,
                    LogisticL1Regularization = 0
                },
                Support = new(),
                Selection = new(MinimumValidationDates: 40)
            };
            var rows = series.SelectMany(item => TechnicalMlDataset.BuildWithFeatures(item, protocol.ReturnProtocol, frames[item.Symbol], benchmark)).ToArray();
            var externalRows = external.SelectMany(item => TechnicalMlDataset.BuildWithFeatures(item, protocol.ReturnProtocol, externalFrames[item.Symbol], benchmark)).ToArray();
            var folds = request.Folds.OrderBy(item => item.TestStart).ToList();
            var reservedStart = request.Folds.Max(item => item.TestEnd);
            if (options.IncludeReservedPeriod && reservedStart < request.EvaluationCutoff)
            {
                folds.Add(new("reserved-suffix", reservedStart.AddYears(-options.CalibrationYears), reservedStart, request.EvaluationCutoff));
            }
            foreach (var fold in folds)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var calibrationStart = fold.TestStart.AddYears(-options.CalibrationYears);
                var split = TechnicalMlSplit.Create(rows, calibrationStart, fold.TestStart, fold.TestEnd, request.EvaluationCutoff);
                var legacy = TechnicalMlSplit.Create(rows, fold.CalibrationStart, fold.TestStart, fold.TestEnd, request.EvaluationCutoff);
                var calibrationDates = split.Calibration.Select(row => row.AsOf.UtcDateTime.Date).Distinct().Order().ToArray();
                var middle = calibrationDates.Length == 0 ? fold.TestStart
                    : new DateTimeOffset(calibrationDates[calibrationDates.Length / 2], TimeSpan.Zero);
                audits.Add(new
                {
                    Horizon = protocol.Name,
                    Fold = fold.Id,
                    CalibrationStart = calibrationStart,
                    LegacyCalibrationStart = fold.CalibrationStart,
                    fold.TestStart,
                    fold.TestEnd,
                    Train = TechnicalTrendPartitionAudit.Create("Train", split.Train, protocol),
                    Calibration = TechnicalTrendPartitionAudit.Create("Calibration", split.Calibration, protocol),
                    Fitting = TechnicalTrendPartitionAudit.Create("TemperatureFit", split.Calibration.Where(row => row.AsOf < middle && row.LabelEndAt < middle).ToArray(), protocol),
                    Selection = TechnicalTrendPartitionAudit.Create("Selection", split.Calibration.Where(row => row.AsOf >= middle).ToArray(), protocol),
                    Test = TechnicalTrendPartitionAudit.Create("Test", split.Test, protocol),
                    LegacyTrain = TechnicalTrendPartitionAudit.Create("LegacyTrain", legacy.Train, protocol),
                    LegacyCalibration = TechnicalTrendPartitionAudit.Create("LegacyCalibration", legacy.Calibration, protocol)
                });
                await SaveAsync("partition-audit.json", audits);
                if (protocol.HorizonSessions >= 252)
                {
                    decisions.Add(new
                    {
                        Horizon = protocol.Name,
                        Fold = fold.Id,
                        Status = "AuditOnlyInsufficientIndependentLongHorizonHistory"
                    });
                    continue;
                }
                var innerSplits = Enumerable.Range(0, options.InnerFolds).Select(index =>
                {
                    var end = calibrationStart.AddMonths(-options.InnerMonths * (options.InnerFolds - index - 1));
                    var start = end.AddMonths(-options.InnerMonths);
                    return new TechnicalMlSplit(rows.Where(row => row.AsOf < start && row.LabelEndAt < start).ToArray(),
                        rows.Where(row => row.AsOf >= start && row.AsOf < end && row.LabelEndAt < end).ToArray(), [], start, end);
                }).ToArray();
                var search = new List<TechnicalTrendSearchScore>();
                foreach (var candidate in options.Configurations())
                {
                    var losses = new List<double>();
                    var briers = new List<double>();
                    string? reason = null;
                    for (var innerIndex = 0; innerIndex < innerSplits.Length; innerIndex++)
                    {
                        var inner = Window(innerSplits[innerIndex], candidate.WindowYears);
                        var configured = Configure(protocol, candidate, options.EffectiveIterations.Max(), options.EffectiveSeeds[0]);
                        if (!Supported(inner, configured))
                        {
                            reason = "InsufficientTrainingOrValidationSupport";
                            continue;
                        }
                        var fit = TechnicalTrendTrainer.FitRawLogistic(inner, configured);
                        var score = Measure(fit.Scores, inner.Calibration, configured);
                        losses.Add(score["LogLoss"]);
                        briers.Add(score["Brier"]);
                    }
                    search.Add(candidate with
                    {
                        CompletedFolds = losses.Count,
                        LogLoss = losses.Count == 0 ? null : losses.Average(),
                        Brier = briers.Count == 0 ? null : briers.Average(),
                        SkipReason = reason
                    });
                }
                await SaveAsync(protocol.Name + "-" + fold.Id + "-search.json", search);
                for (var innerIndex = 0; innerIndex < innerSplits.Length; innerIndex++)
                {
                    var inner = innerSplits[innerIndex];
                    var baseline = new TechnicalTrendSearchScore("Default", 0, .01f, "Complete50", 0, null, null, null);
                    foreach (var iterations in options.EffectiveIterations)
                    {
                        var configured = Configure(protocol, baseline, iterations, options.EffectiveSeeds[0]);
                        if (!Supported(inner, configured))
                        {
                            curves.Add(new
                            {
                                Horizon = protocol.Name,
                                Fold = fold.Id,
                                Inner = innerIndex,
                                Iterations = iterations,
                                Status = "InsufficientSupport"
                            });
                            continue;
                        }
                        var fit = TechnicalTrendTrainer.FitRawLogistic(inner, configured);
                        curves.Add(new
                        {
                            Horizon = protocol.Name,
                            Fold = fold.Id,
                            Inner = innerIndex,
                            Iterations = iterations,
                            Training = Measure(fit.TrainingScores, inner.Train, configured),
                            Validation = Measure(fit.Scores, inner.Calibration, configured)
                        });
                    }
                }
                await SaveAsync("convergence.json", curves);
                if (!search.Any(item => item.CompletedFolds == options.InnerFolds && item.SkipReason is null))
                {
                    decisions.Add(new
                    {
                        Horizon = protocol.Name,
                        Fold = fold.Id,
                        Status = "NoEligibleInnerCandidate"
                    });
                    continue;
                }
                var winner = SelectCandidate(search.ToArray(), options.InnerFolds);
                // Freeze the winner before either development or external test outcomes enter scoring.
                await SaveAsync(protocol.Name + "-" + fold.Id + "-winner.json", winner);
                var variants = new List<(string Name, TechnicalTrendSearchScore Configuration, int Iterations, int Seed)>
                {
                    ("Fixed100", new("Default", 0, .01f, "Complete50", 0, null, null, null), 100, options.EffectiveSeeds[0]),
                    ("FixedConverged", new("Default", 0, .01f, "Complete50", 0, null, null, null), options.EffectiveIterations.Max(), options.EffectiveSeeds[0])
                };
                variants.AddRange(options.EffectiveSeeds.Select(seed => ("Tuned", winner, options.EffectiveIterations.Max(), seed)));
                foreach (var variant in variants)
                {
                    var fitting = Window(split, variant.Configuration.WindowYears);
                    var configured = Configure(protocol, variant.Configuration, variant.Iterations, variant.Seed);
                    if (!Supported(fitting, configured) || split.Test.Length == 0)
                    {
                        decisions.Add(new
                        {
                            Horizon = protocol.Name,
                            Fold = fold.Id,
                            Variant = variant.Name,
                            variant.Seed,
                            Status = "InsufficientOuterSupport"
                        });
                        continue;
                    }
                    var model = new TechnicalTrendTrainer().Train(fitting, configured, TechnicalMlAlgorithm.LogisticRegression, request.DatasetVersion);
                    var modelName = protocol.Name + "-" + fold.Id + "-" + variant.Name + "-" + variant.Seed;
                    await SaveAsync(modelName + ".model.json", model);
                    decisions.Add(new
                    {
                        Horizon = protocol.Name,
                        Fold = fold.Id,
                        Variant = variant.Name,
                        variant.Seed,
                        Configuration = variant.Configuration.Id,
                        Status = "Evaluated",
                        model.Selection,
                        Training = TechnicalTrendPartitionAudit.Create("SelectedTraining", fitting.Train, configured)
                    });
                    var restored = JsonSerializer.Deserialize<TechnicalTrendModel>(await File.ReadAllTextAsync(Path.Combine(outputDirectory, modelName + ".model.json"), cancellationToken))
                        ?? throw new InvalidDataException("Cannot restore fitted model.");
                    foreach (var cohort in new[] { "Development", "ExternalAsset" })
                    {
                        var testRows = cohort == "Development" ? split.Test : TechnicalMlSplit.Create(externalRows,
                            calibrationStart, fold.TestStart, fold.TestEnd, request.EvaluationCutoff).Test;
                        var predictions = new TechnicalTrendPredictor().PredictVariants(restored, testRows);
                        for (var index = 0; index < testRows.Length; index++)
                        {
                            var row = testRows[index];
                            await observations.WriteLineAsync(JsonSerializer.Serialize(new
                            {
                                Horizon = protocol.Name,
                                protocol.HorizonSessions,
                                Fold = fold.Id,
                                Reserved = fold.Id == "reserved-suffix",
                                Variant = variant.Name,
                                variant.Seed,
                                Cohort = cohort,
                                row.Symbol,
                                row.AsOf,
                                row.LabelEndAt,
                                Class = protocol.Classify(row.ForwardReturn!.Value),
                                Raw = predictions[index].Raw,
                                Calibrated = predictions[index].Calibrated,
                                Selected = predictions[index].Selected,
                                predictions[index].Mode,
                                Reference = model.AssetTrainingFrequencies.GetValueOrDefault(row.Symbol) ?? model.TrainingFrequencies,
                                ModelId = model.Id,
                                model.TrainingKnowledgeThrough,
                                model.CalibrationKnowledgeThrough
                            }));
                        }
                    }
                }
                await observations.FlushAsync(cancellationToken);
                await SaveAsync("decisions.json", decisions);
                Console.WriteLine(protocol.Name + " " + fold.Id + " winner " + winner.Id);
            }
        }
        await SaveAsync("decisions.json", decisions);
        await SaveAsync("completion.json", new
        {
            Status = "CompletedRetrospectiveResearch",
            PredictiveValidation = "NotEstablished"
        });
    }

    private static TechnicalMlSplit Window(TechnicalMlSplit split, int years) => years == 0 ? split : split with
    {
        Train = split.Train.Where(row => row.AsOf >= split.CalibrationStart.AddYears(-years)).ToArray()
    };

    private static TechnicalTrendProtocol Configure(TechnicalTrendProtocol protocol, TechnicalTrendSearchScore candidate, int iterations, int seed) => protocol with
    {
        Features = TechnicalTrendSimpleLearningOptions.FeatureSets()[candidate.FeatureSet],
        Seed = seed,
        Training = protocol.TrainingOptions with
        {
            LogisticIterations = iterations,
            LogisticL1Regularization = 0,
            LogisticL2Regularization = candidate.L2
        }
    };

    private static bool Supported(TechnicalMlSplit split, TechnicalTrendProtocol protocol) =>
        TechnicalTrendPartitionAudit.Create("Train", split.Train, protocol).ClassSupport.All(count => count >= protocol.MinimumClassSupport)
        && protocol.Support!.Accepts(split.Calibration, protocol, "Calibration");

    private static Dictionary<string, double> Measure(float[][] scores, TechnicalMlRow[] rows, TechnicalTrendProtocol protocol)
    {
        var loss = 0d;
        var brier = 0d;
        for (var index = 0; index < rows.Length; index++)
        {
            var probabilities = TechnicalTrendCalibration.Apply(scores[index], 1, protocol.CalibrationOptions.ProbabilityFloor);
            var label = protocol.ClassifyValidated(rows[index].ForwardReturn!.Value);
            loss -= Math.Log(Math.Max(protocol.CalibrationOptions.ProbabilityFloor, probabilities[label]));
            brier += probabilities.Select((value, category) => Math.Pow(value - (category == label ? 1 : 0), 2)).Sum();
        }
        return new()
        {
            ["LogLoss"] = loss / rows.Length,
            ["Brier"] = brier / rows.Length
        };
    }
}
